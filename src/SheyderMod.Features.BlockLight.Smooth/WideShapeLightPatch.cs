using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SheyderMod.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight.Smooth;

[EngineBinding(ModFeature.BlockLightSmoothWideShapes)]
[HarmonyPatch(typeof(JsonTesselator), "AddJsonModelDataToMesh", new Type[]
{
	typeof(MeshData),
	typeof(int),
	typeof(TCTCache),
	typeof(IMeshPoolSupplier),
	typeof(float[]),
	typeof(IJsonTesselatorHooks),
	typeof(int)
})]
internal static class WideShapeLightPatch
{
	private sealed class Snapshot(int size)
	{
		internal readonly MeshData?[] Pools = new MeshData[size];

		internal readonly int[] Counts = new int[size];

		internal int Length;
	}

	private static readonly AccessTools.FieldRef<ChunkTesselator, int[]> _rgbsExt = AccessTools.FieldRefAccess<ChunkTesselator, int[]>("currentChunkRgbsExt");

	private static readonly AccessTools.FieldRef<ChunkTesselator, Block[]> _blocksExt = AccessTools.FieldRefAccess<ChunkTesselator, Block[]>("currentChunkBlocksExt");

	private static readonly int _renderPassCount = Enum.GetValues<EnumChunkRenderPass>().Length;

	private const float Slack = 0.5f;

	private static readonly ConditionalWeakTable<MeshData, StrongBox<bool>> _wideMeshes = new ConditionalWeakTable<MeshData, StrongBox<bool>>();

	[ThreadStatic]
	private static MeshData? _lastMesh;

	[ThreadStatic]
	private static bool _lastWide;

	private static void Prefix(MeshData sourceMesh, int lodlevel, TCTCache vars, out Snapshot? __state)
	{
		__state = null;
		if (!BlockLightGates.SmoothWideShapes || !vars.aoAndSmoothShadows || sourceMesh == null || sourceMesh.VerticesCount == 0)
		{
			return;
		}
		try
		{
			if (!ReachesBeyondBlock(sourceMesh))
			{
				return;
			}
			ChunkTesselator tct = vars.tct;
			MeshData[] poolForPass = tct.GetPoolForPass(EnumChunkRenderPass.Opaque, lodlevel);
			if (poolForPass.Length == 0)
			{
				return;
			}
			Snapshot snapshot = new Snapshot(_renderPassCount * poolForPass.Length);
			int num = 0;
			for (int i = 0; i < _renderPassCount; i++)
			{
				MeshData[] array = ((i == 0) ? poolForPass : tct.GetPoolForPass((EnumChunkRenderPass)i, lodlevel));
				for (int j = 0; j < array.Length; j++)
				{
					if (num >= snapshot.Pools.Length)
					{
						break;
					}
					MeshData meshData = array[j];
					snapshot.Pools[num] = meshData;
					snapshot.Counts[num] = meshData?.VerticesCount ?? 0;
					num++;
				}
			}
			snapshot.Length = num;
			__state = snapshot;
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightSmoothWideShapes, e);
		}
	}

	private static void Postfix(TCTCache vars, Snapshot? __state)
	{
		if (__state == null)
		{
			return;
		}
		try
		{
			ChunkTesselator tct = vars.tct;
			int[] rgbs = _rgbsExt(tct);
			Block[] blocks = _blocksExt(tct);
			for (int i = 0; i < __state.Length; i++)
			{
				MeshData meshData = __state.Pools[i];
				int num = __state.Counts[i];
				if (meshData != null && meshData.VerticesCount > num)
				{
					Relight(meshData, num, vars, rgbs, blocks);
				}
			}
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightSmoothWideShapes, e);
		}
	}

	private static void Relight(MeshData mesh, int fromVertex, TCTCache vars, int[] rgbs, Block[] blocks)
	{
		float[] xyz = mesh.xyz;
		byte[] rgba = mesh.Rgba;
		int verticesCount = mesh.VerticesCount;
		int extIndex3d = vars.extIndex3d;
		float finalX = vars.finalX;
		float finalY = vars.finalY;
		float finalZ = vars.finalZ;
		for (int i = fromVertex; i < verticesCount; i++)
		{
			int num = i * 3;
			float num2 = xyz[num] - finalX;
			float num3 = xyz[num + 1] - finalY;
			float num4 = xyz[num + 2] - finalZ;
			if (!(num2 >= 0f) || !(num2 <= 1f) || !(num3 >= 0f) || !(num3 <= 1f) || !(num4 >= 0f) || !(num4 <= 1f))
			{
				float localX = Math.Clamp(num2, 0f, 1f);
				float localY = Math.Clamp(num3, 0f, 1f);
				float localZ = Math.Clamp(num4, 0f, 1f);
				if (SmoothLight.TryPosition(rgbs, blocks, extIndex3d, num2, num3, num4, out var light) && SmoothLight.TryPosition(rgbs, blocks, extIndex3d, localX, localY, localZ, out var light2))
				{
					Shift(rgba, i * 4, light, light2);
				}
			}
		}
	}

	private static void Shift(byte[] rgba, int rgbaIndex, int here, int atEdge)
	{
		for (int i = 0; i < 4; i++)
		{
			int num = i * 8;
			int num2 = ((here >> num) & 0xFF) - ((atEdge >> num) & 0xFF);
			if (num2 != 0)
			{
				rgba[rgbaIndex + i] = (byte)Math.Clamp(rgba[rgbaIndex + i] + num2, 0, 255);
			}
		}
	}

	private static bool ReachesBeyondBlock(MeshData sourceMesh)
	{
		if (_lastMesh == sourceMesh)
		{
			return _lastWide;
		}
		bool value = _wideMeshes.GetValue(sourceMesh, Measure).Value;
		_lastMesh = sourceMesh;
		_lastWide = value;
		return value;
	}

	private static StrongBox<bool> Measure(MeshData mesh)
	{
		float[] xyz = mesh.xyz;
		int num = mesh.VerticesCount * 3;
		if (xyz == null || num > xyz.Length)
		{
			return new StrongBox<bool>(value: false);
		}
		for (int i = 0; i < num; i++)
		{
			float num2 = xyz[i];
			if (num2 < -0.5f || num2 > 1.5f)
			{
				return new StrongBox<bool>(value: true);
			}
		}
		return new StrongBox<bool>(value: false);
	}
}
