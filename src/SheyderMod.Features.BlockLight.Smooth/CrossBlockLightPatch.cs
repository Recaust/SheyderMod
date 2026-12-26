using System;
using HarmonyLib;
using SheyderMod.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight.Smooth;

[EngineBinding(ModFeature.BlockLightSmoothCross)]
[HarmonyPatch(typeof(CrossTesselator), "DrawCross")]
internal static class CrossBlockLightPatch
{
	private static readonly AccessTools.FieldRef<ChunkTesselator, int[]> _rgbsExt = AccessTools.FieldRefAccess<ChunkTesselator, int[]>("currentChunkRgbsExt");

	private static readonly AccessTools.FieldRef<ChunkTesselator, Block[]> _blocksExt = AccessTools.FieldRefAccess<ChunkTesselator, Block[]>("currentChunkBlocksExt");

	[ThreadStatic]
	private static int[]? _poolCounts;

	private static void Prefix(TCTCache vars, out MeshData[]? __state)
	{
		__state = null;
		if (!BlockLightGates.SmoothCross || !vars.aoAndSmoothShadows)
		{
			return;
		}
		try
		{
			MeshData[] poolForPass = vars.tct.GetPoolForPass(vars.block.RenderPass, (!vars.block.DoNotRenderAtLod2) ? 1 : 2);
			int[] array = _poolCounts ?? (_poolCounts = new int[poolForPass.Length]);
			if (array.Length < poolForPass.Length)
			{
				array = (_poolCounts = new int[poolForPass.Length]);
			}
			for (int i = 0; i < poolForPass.Length; i++)
			{
				array[i] = poolForPass[i]?.VerticesCount ?? 0;
			}
			__state = poolForPass;
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightSmoothCross, e);
		}
	}

	private static void Postfix(TCTCache vars, MeshData[]? __state)
	{
		if (__state == null)
		{
			return;
		}
		try
		{
			int[] poolCounts = _poolCounts;
			ChunkTesselator tct = vars.tct;
			int[] rgbs = _rgbsExt(tct);
			Block[] blocks = _blocksExt(tct);
			for (int i = 0; i < __state.Length; i++)
			{
				MeshData meshData = __state[i];
				if (meshData != null && meshData.VerticesCount > poolCounts[i])
				{
					Relight(meshData, poolCounts[i], vars, rgbs, blocks);
				}
			}
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightSmoothCross, e);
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
			float num2 = xyz[num + 1] - finalY;
			if (num2 > 1.5f)
			{
				num2 = 1.5f;
			}
			if (SmoothLight.TryPosition(rgbs, blocks, extIndex3d, xyz[num] - finalX, num2, xyz[num + 2] - finalZ, out var light))
			{
				int num3 = i * 4;
				rgba[num3] = (byte)light;
				rgba[num3 + 1] = (byte)(light >> 8);
				rgba[num3 + 2] = (byte)(light >> 16);
				rgba[num3 + 3] = (byte)(light >> 24);
			}
		}
	}
}
