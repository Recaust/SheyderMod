using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.DynamicShadows.Lights;

internal sealed class LightCollector
{
	private readonly PlacedBlockScanner _scanner = new PlacedBlockScanner();

	private readonly double[] _invMv = Mat4d.Create();

	private readonly double[] _viewPos = new double[4];

	private readonly Vec4d _worldPos = new Vec4d();

	private ShadowLight _candidate;

	private readonly ShadowLight[] _placed = new ShadowLight[384];

	private readonly double[] _placedKeys = new double[384];

	private readonly ShadowLight[] _handheld = new ShadowLight[384];

	private readonly double[] _handheldKeys = new double[384];

	private double _px;

	private double _py;

	private double _pz;

	private double _radiusSq;

	private const double SelfMatchSq = 0.010000000000000002;

	private const float CarrierSearch = 0.5f;

	private readonly Vec3d _probe = new Vec3d();

	private double _selfX;

	private double _selfY;

	private double _selfZ;

	private bool _selfValid;

	private static readonly ActionConsumable<Entity> IsLitAgent = (Entity e) => e is EntityAgent agent && HandSide(agent) != 0f;

	internal void SnapshotPlayer(ClientMain game)
	{
		EntityPos entityPos = game.EntityPlayer?.Pos;
		_selfValid = entityPos != null;
		if (entityPos != null)
		{
			_selfX = entityPos.X;
			_selfY = entityPos.InternalY;
			_selfZ = entityPos.Z;
		}
	}

	internal void InvalidateChunk(int chunkX, int chunkY, int chunkZ)
	{
		_scanner.InvalidateChunk(chunkX, chunkY, chunkZ);
	}

	internal void RecordBlockChange(int x, int y, int z)
	{
		_scanner.RecordBlockChange(x, y, z);
	}

	internal int Collect(ICoreClientAPI capi, ClientMain game, double[] modelViewAtFill, float heightOffset, float handSideOffset, int placedCap, int handheldCap, int searchRadius, ShadowLight[] outLights)
	{
		placedCap = Math.Clamp(placedCap, 0, _placed.Length);
		handheldCap = Math.Clamp(handheldCap, 0, _handheld.Length);
		double num = Math.Clamp(searchRadius, 32, 384);
		_radiusSq = num * num;
		EntityPos entityPos = game.EntityPlayer?.Pos;
		if (entityPos == null)
		{
			return 0;
		}
		_px = entityPos.X;
		_py = entityPos.InternalY;
		_pz = entityPos.Z;
		int count = 0;
		int num2 = 0;
		if (placedCap > 0)
		{
			_scanner.Refresh(capi, game, _px, _py, _pz, searchRadius);
			ShadowLight[] sources = _scanner.Sources;
			int num3 = Math.Min(_scanner.Count, sources.Length);
			for (int i = 0; i < num3; i++)
			{
				Offer(_placed, _placedKeys, ref count, placedCap, in sources[i]);
			}
		}
		if (handheldCap > 0)
		{
			num2 = CollectHandheld(capi, modelViewAtFill, heightOffset, handheldCap);
			if (handSideOffset > 0f)
			{
				ShiftToHands(capi, game, heightOffset, handSideOffset, num2);
			}
		}
		return Merge(count, num2, outLights);
	}

	private int CollectHandheld(ICoreClientAPI capi, double[] modelViewAtFill, float heightOffset, int handheldCap)
	{
		DefaultShaderUniforms defaultShaderUniforms = capi.Render?.ShaderUniforms;
		if (defaultShaderUniforms?.PointLights3 == null || defaultShaderUniforms.PointLightColors3 == null)
		{
			return 0;
		}
		int num = Math.Min(defaultShaderUniforms.PointLightsCount, Math.Min(defaultShaderUniforms.PointLights3.Length, defaultShaderUniforms.PointLightColors3.Length) / 3);
		if (num <= 0)
		{
			return 0;
		}
		if (Mat4d.Invert(_invMv, modelViewAtFill) == null)
		{
			return 0;
		}
		int count = 0;
		for (int i = 0; i < num; i++)
		{
			float num2 = defaultShaderUniforms.PointLightColors3[3 * i];
			float num3 = defaultShaderUniforms.PointLightColors3[3 * i + 1];
			float num4 = defaultShaderUniforms.PointLightColors3[3 * i + 2];
			if (num2 + num3 + num4 < 0.02f)
			{
				continue;
			}
			float num5 = MathF.Sqrt(num2 * num2 + num3 * num3 + num4 * num4);
			if (!(num5 <= 0.0001f))
			{
				_viewPos[0] = defaultShaderUniforms.PointLights3[3 * i];
				_viewPos[1] = defaultShaderUniforms.PointLights3[3 * i + 1];
				_viewPos[2] = defaultShaderUniforms.PointLights3[3 * i + 2];
				_viewPos[3] = 1.0;
				Mat4d.MulWithVec4(_invMv, _viewPos, _worldPos);
				if (!(Math.Abs(_worldPos.W) < 1E-09))
				{
					_candidate.WorldX = _worldPos.X / _worldPos.W;
					double num6 = _worldPos.Y / _worldPos.W;
					_candidate.WorldY = num6 + (double)heightOffset;
					_candidate.WorldZ = _worldPos.Z / _worldPos.W;
					_candidate.IsOwn = IsSelfLight(_candidate.WorldX, num6, _candidate.WorldZ);
					_candidate.Range = MathF.Min(25f, num5);
					_candidate.Bright = (num2 + num3 + num4) / (3f * num5);
					_candidate.Placed = false;
					Offer(_handheld, _handheldKeys, ref count, handheldCap, in _candidate);
				}
			}
		}
		return count;
	}

	private void ShiftToHands(ICoreClientAPI capi, ClientMain game, float heightOffset, float sideOffset, int count)
	{
		EntityPlayer entityPlayer = game.EntityPlayer;
		IClientPlayer player = capi.World.Player;
		bool flag = player != null && player.CameraMode == EnumCameraMode.FirstPerson;
		for (int i = 0; i < count; i++)
		{
			ref ShadowLight reference = ref _handheld[i];
			EntityAgent entityAgent = (reference.IsOwn ? entityPlayer : (game.GetNearestEntity(_probe.Set(reference.WorldX, reference.WorldY - (double)heightOffset, reference.WorldZ), 0.5f, 0.5f, IsLitAgent) as EntityAgent));
			if (entityAgent != null)
			{
				float num = HandSide(entityAgent);
				if (num != 0f)
				{
					double num2 = ((reference.IsOwn & flag) ? entityAgent.Pos.Yaw : entityAgent.BodyYaw);
					double num3 = num * sideOffset;
					reference.WorldX -= Math.Cos(num2) * num3;
					reference.WorldZ += Math.Sin(num2) * num3;
				}
			}
		}
	}

	private bool IsSelfLight(double x, double y, double z)
	{
		if (!_selfValid)
		{
			return false;
		}
		double num = _selfX - x;
		double num2 = _selfY - y;
		double num3 = _selfZ - z;
		return num * num + num2 * num2 + num3 * num3 < 0.010000000000000002;
	}

	private static float HandSide(EntityAgent agent)
	{
		IBlockAccessor blockAccessor = agent.World.BlockAccessor;
		int num = LightLevel(agent.RightHandItemSlot, blockAccessor);
		int num2 = LightLevel(agent.LeftHandItemSlot, blockAccessor);
		if (num == num2)
		{
			return 0f;
		}
		if (num <= num2)
		{
			return -1f;
		}
		return 1f;
	}

	private static int LightLevel(ItemSlot? slot, IBlockAccessor blocks)
	{
		ItemStack itemStack = slot?.Itemstack;
		byte[] array = itemStack?.Collectible?.GetLightHsv(blocks, null, itemStack);
		if (array != null)
		{
			return array[2];
		}
		return 0;
	}

	private int Merge(int placedCount, int handheldCount, ShadowLight[] outLights)
	{
		int num = outLights.Length;
		int num2 = 0;
		int num3 = 0;
		int num4 = 0;
		while (num4 < num && (num2 < placedCount || num3 < handheldCount))
		{
			bool flag = num3 >= handheldCount || (num2 < placedCount && _placedKeys[num2] <= _handheldKeys[num3]);
			outLights[num4++] = (flag ? _placed[num2++] : _handheld[num3++]);
		}
		return num4;
	}

	private void Offer(ShadowLight[] target, double[] keys, ref int count, int cap, in ShadowLight light)
	{
		if (!((double)light.Range <= CubeGeometry.MinRangeFor(light.Placed)))
		{
			double num = light.WorldX - _px;
			double num2 = light.WorldY - _py;
			double num3 = light.WorldZ - _pz;
			double num4 = num * num + num2 * num2 + num3 * num3;
			if (!(num4 > _radiusSq))
			{
				NearestFirst.Insert(target, keys, ref count, cap, in light, num4);
			}
		}
	}
}
