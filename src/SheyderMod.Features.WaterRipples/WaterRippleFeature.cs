using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace SheyderMod.Features.WaterRipples;

public sealed class WaterRippleFeature(ICoreClientAPI api, Func<ConfigLoader> getConfig) : IModFeature, IDisposable, IUniformSource
{
	private enum RippleSource : byte
	{
		Entity,
		Boat,
		Raft,
		Fish
	}

	private struct Ripple
	{
		public double Wx;

		public double Wy;

		public double Wz;

		public float Birth;

		public float Strength;

		public float BaseRadius;

		public RippleSource Source;
	}

	private struct Track
	{
		public double PrevX;

		public double PrevY;

		public double PrevZ;

		public bool PrevInWater;

		public double DistAccum;

		public int LastSeen;

		public float HalfWidth;

		public float HalfLength;

		public float CenterXLocal;

		public float CenterZLocal;

		public float BowLead;

		public float AmpScale;

		public RippleSource Source;
	}

	private readonly ICoreClientAPI _capi = api;

	private readonly Func<ConfigLoader> _getConfig = getConfig;

	private static readonly EnumShaderProgram[] TargetPrograms = new EnumShaderProgram[1] { EnumShaderProgram.Chunkliquid };

	private const int RpMax = 64;

	private const float ScanHz = 10f;

	private const float ScanInterval = 0.1f;

	private const float ScanHorRange = 40f;

	private const float ScanVertRange = 20f;

	private const float RingSpacing = 0.6f;

	private const float MoveStrength = 0.75f;

	private const float EntryBase = 0.75f;

	private const float SplashBoost = 0.18f;

	private const float EntrySplashMax = 2.5f;

	private const float ExpandSpeed = 1.2f;

	private const float InvTau = 1f;

	private const float FalloffK = 1.2f;

	private const float InvFadeIn = 4f;

	private const float MaxLife = 3f;

	private const double TeleportCut = 5.0;

	private const float InvEntitySharpness = 4f;

	private const int FishSurfaceLayers = 1;

	private const float FishRingScale = 0.45f;

	private readonly Ripple[] _ripples = new Ripple[64];

	private int _count;

	private readonly float[] _rpA = new float[256];

	private readonly float[] _rpB = new float[256];

	private int _uploadCount;

	private readonly float[] _rpASsr = new float[256];

	private readonly float[] _rpBSsr = new float[256];

	private int _uploadCountSsr;

	private float _rpTime;

	private float _scanAccum;

	private int _scanId;

	private bool _surfaceOn;

	private bool _ssrOn;

	private static FieldInfo? _multiBoxField;

	private static bool _multiBoxFieldResolved;

	private readonly Dictionary<long, Track> _tracks = new Dictionary<long, Track>();

	private readonly List<long> _pruneList = new List<long>();

	private readonly BlockPos _fluidPos = new BlockPos(0, 0, 0);

	public string Id => "waterripples";

	public GuiInterface? Page => null;

	public EnumShaderProgram[] Targets => TargetPrograms;

	public int SsrRippleCount => _uploadCountSsr;

	public float[] SsrRippleA => _rpASsr;

	public float[] SsrRippleB => _rpBSsr;

	public bool IsEnabled(ConfigLoader c)
	{
		if (!c.WaterRipples.Enabled)
		{
			return _count > 0;
		}
		return true;
	}

	public void Register(ModContext ctx)
	{
	}

	public void Dispose()
	{
	}

	public void PrepareFrame(float deltaTime, Provider frame, float envelope)
	{
		WaterRippleConfig waterRipples = _getConfig().WaterRipples;
		_surfaceOn = waterRipples.Enabled && waterRipples.Mode != RippleMode.Ssr;
		_ssrOn = waterRipples.Enabled && waterRipples.Mode != RippleMode.Surface;
		_rpTime += deltaTime;
		_scanAccum += deltaTime;
		if (_scanAccum >= 0.1f)
		{
			if (_surfaceOn || _ssrOn)
			{
				EmitTick();
			}
			_scanAccum = 0f;
		}
		BuildUniformData();
	}

	private void EmitTick()
	{
		IClientWorldAccessor world = _capi.World;
		EntityPlayer entityPlayer = world?.Player?.Entity;
		if (world == null || entityPlayer == null)
		{
			_tracks.Clear();
			return;
		}
		_scanId++;
		ProcessEntity(entityPlayer);
		double x = entityPlayer.Pos.X;
		double y = entityPlayer.Pos.Y;
		double z = entityPlayer.Pos.Z;
		long entityId = entityPlayer.EntityId;
		foreach (Entity value in world.LoadedEntities.Values)
		{
			if (value.EntityId != entityId && !(Math.Abs(value.Pos.X - x) > 40.0) && !(Math.Abs(value.Pos.Z - z) > 40.0) && !(Math.Abs(value.Pos.Y - y) > 20.0))
			{
				ProcessEntity(value);
			}
		}
		_pruneList.Clear();
		foreach (KeyValuePair<long, Track> track in _tracks)
		{
			if (track.Value.LastSeen != _scanId)
			{
				_pruneList.Add(track.Key);
			}
		}
		foreach (long prune in _pruneList)
		{
			_tracks.Remove(prune);
		}
	}

	private bool FluidWaterAt(Entity e)
	{
		IBlockAccessor blockAccessor = _capi.World?.BlockAccessor;
		if (blockAccessor == null)
		{
			return false;
		}
		int x = (int)Math.Floor(e.Pos.X);
		int num = (int)Math.Floor(e.Pos.Y);
		int z = (int)Math.Floor(e.Pos.Z);
		for (int num2 = 0; num2 >= -1; num2--)
		{
			_fluidPos.Set(x, num + num2, z);
			Block block = blockAccessor.GetBlock(_fluidPos, 2);
			if (block != null && block.LiquidLevel > 0)
			{
				return block.LiquidCode != "lava";
			}
		}
		return false;
	}

	private bool FishAtSurface(Entity e)
	{
		IBlockAccessor blockAccessor = _capi.World?.BlockAccessor;
		if (blockAccessor == null)
		{
			return false;
		}
		int x = (int)Math.Floor(e.Pos.X);
		int num = (int)Math.Floor(e.Pos.Y);
		int z = (int)Math.Floor(e.Pos.Z);
		_fluidPos.Set(x, num, z);
		Block block = blockAccessor.GetBlock(_fluidPos, 2);
		if (block == null || block.LiquidLevel <= 0 || block.LiquidCode == "lava")
		{
			return false;
		}
		for (int i = 1; i <= 1; i++)
		{
			_fluidPos.Set(x, num + i, z);
			Block block2 = blockAccessor.GetBlock(_fluidPos, 2);
			if (block2 == null || block2.LiquidLevel < 7)
			{
				return true;
			}
		}
		return false;
	}

	private void ProcessEntity(Entity e)
	{
		if (!_surfaceOn && !_ssrOn)
		{
			return;
		}
		bool flag = IsFish(e);
		bool flag2 = e is EntityAgent entityAgent && entityAgent.MountedOn != null;
		bool flag3 = (flag ? FishAtSurface(e) : (!flag2 && ((e.FeetInLiquid && !e.InLava) || FluidWaterAt(e))));
		ref Track valueRefOrAddDefault = ref CollectionsMarshal.GetValueRefOrAddDefault(_tracks, e.EntityId, out var exists);
		if (!exists)
		{
			ComputeFootprint(e, out valueRefOrAddDefault.HalfWidth, out valueRefOrAddDefault.HalfLength, out valueRefOrAddDefault.CenterXLocal, out valueRefOrAddDefault.CenterZLocal, out valueRefOrAddDefault.Source);
			valueRefOrAddDefault.AmpScale = Math.Clamp(2f * Math.Max(valueRefOrAddDefault.HalfWidth, valueRefOrAddDefault.HalfLength) / 0.6f, 0.5f, 2.5f);
			float num = MathF.Sqrt(valueRefOrAddDefault.CenterXLocal * valueRefOrAddDefault.CenterXLocal + valueRefOrAddDefault.CenterZLocal * valueRefOrAddDefault.CenterZLocal);
			valueRefOrAddDefault.BowLead = Math.Max(0f, valueRefOrAddDefault.HalfLength - num);
			HullCenter(e, in valueRefOrAddDefault, out valueRefOrAddDefault.PrevX, out valueRefOrAddDefault.PrevY, out valueRefOrAddDefault.PrevZ);
			valueRefOrAddDefault.PrevInWater = flag3;
			valueRefOrAddDefault.LastSeen = _scanId;
			return;
		}
		valueRefOrAddDefault.LastSeen = _scanId;
		HullCenter(e, in valueRefOrAddDefault, out var hx, out var hy, out var hz);
		if (!flag3)
		{
			valueRefOrAddDefault.DistAccum = 0.0;
			valueRefOrAddDefault.PrevX = hx;
			valueRefOrAddDefault.PrevY = hy;
			valueRefOrAddDefault.PrevZ = hz;
			valueRefOrAddDefault.PrevInWater = false;
			return;
		}
		double num2 = hx - valueRefOrAddDefault.PrevX;
		double num3 = hz - valueRefOrAddDefault.PrevZ;
		double num4 = Math.Sqrt(num2 * num2 + num3 * num3);
		double num5 = 0.0;
		double num6 = 0.0;
		if (num4 > 0.0001 && valueRefOrAddDefault.HalfLength > 0.35f)
		{
			double num7 = (double)valueRefOrAddDefault.BowLead / num4;
			num5 = num2 * num7;
			num6 = num3 * num7;
		}
		if (!valueRefOrAddDefault.PrevInWater)
		{
			float num8 = (float)Math.Max(0.0, valueRefOrAddDefault.PrevY - hy) / 0.1f;
			float strength = Math.Min(2.5f, 0.75f + num8 * 0.18f) * valueRefOrAddDefault.AmpScale;
			Emit(hx + num5, hy, hz + num6, strength, valueRefOrAddDefault.HalfWidth, _rpTime, valueRefOrAddDefault.Source);
		}
		if (num4 < 5.0)
		{
			valueRefOrAddDefault.DistAccum += num4;
			while (valueRefOrAddDefault.DistAccum >= 0.6000000238418579)
			{
				valueRefOrAddDefault.DistAccum -= 0.6000000238418579;
				double num9 = ((num4 > 1E-09) ? Math.Clamp((num4 - valueRefOrAddDefault.DistAccum) / num4, 0.0, 1.0) : 1.0);
				double wx = valueRefOrAddDefault.PrevX + num2 * num9 + num5;
				double wy = valueRefOrAddDefault.PrevY + (hy - valueRefOrAddDefault.PrevY) * num9;
				double wz = valueRefOrAddDefault.PrevZ + num3 * num9 + num6;
				float birth = _rpTime - (float)((1.0 - num9) * 0.10000000149011612);
				Emit(wx, wy, wz, 0.75f * valueRefOrAddDefault.AmpScale, valueRefOrAddDefault.HalfWidth, birth, valueRefOrAddDefault.Source);
			}
		}
		valueRefOrAddDefault.PrevX = hx;
		valueRefOrAddDefault.PrevY = hy;
		valueRefOrAddDefault.PrevZ = hz;
		valueRefOrAddDefault.PrevInWater = true;
	}

	private static void ComputeFootprint(Entity e, out float halfWidth, out float halfLength, out float centerX, out float centerZ, out RippleSource source)
	{
		EntityBehaviorPassivePhysicsMultiBox behavior = e.GetBehavior<EntityBehaviorPassivePhysicsMultiBox>();
		if (behavior != null)
		{
			source = ((!IsRaft(e)) ? RippleSource.Boat : RippleSource.Raft);
			if (!TryHullFootprint(behavior, out halfWidth, out halfLength, out centerX, out centerZ))
			{
				halfWidth = 1f;
				halfLength = 1.5f;
				centerX = 0f;
				centerZ = 0f;
			}
			return;
		}
		source = (IsFish(e) ? RippleSource.Fish : RippleSource.Entity);
		centerX = 0f;
		centerZ = 0f;
		float num = 0.4f;
		Cuboidf collisionBox = e.CollisionBox;
		if (collisionBox != null)
		{
			num = Math.Max(num, Math.Max(collisionBox.XSize, collisionBox.ZSize));
		}
		Cuboidf selectionBox = e.SelectionBox;
		if (selectionBox != null)
		{
			num = Math.Max(num, Math.Max(selectionBox.XSize, selectionBox.ZSize));
		}
		halfWidth = (halfLength = num * 0.5f);
	}

	private static void HullCenter(Entity e, in Track t, out double hx, out double hy, out double hz)
	{
		hx = e.Pos.X;
		hy = e.Pos.Y;
		hz = e.Pos.Z;
		if (t.CenterXLocal != 0f || t.CenterZLocal != 0f)
		{
			float yaw = e.Pos.Yaw;
			float num = MathF.Cos(yaw);
			float num2 = MathF.Sin(yaw);
			hx += (0f - num) * t.CenterXLocal - num2 * t.CenterZLocal;
			hz += num2 * t.CenterXLocal - num * t.CenterZLocal;
		}
	}

	private static bool IsRaft(Entity e)
	{
		return (e.Code?.Path)?.Contains("raft", StringComparison.OrdinalIgnoreCase) ?? false;
	}

	private static bool IsFish(Entity e)
	{
		return (e.Code?.Path)?.StartsWith("fish", StringComparison.OrdinalIgnoreCase) ?? false;
	}

	private static bool TryHullFootprint(EntityBehaviorPassivePhysicsMultiBox beh, out float halfWidth, out float halfLength, out float centerX, out float centerZ)
	{
		halfWidth = 0f;
		halfLength = 0f;
		centerX = 0f;
		centerZ = 0f;
		try
		{
			if (!_multiBoxFieldResolved)
			{
				_multiBoxField = typeof(EntityBehaviorPassivePhysicsMultiBox).GetField("OrigCollisionBoxes", BindingFlags.Instance | BindingFlags.NonPublic);
				_multiBoxFieldResolved = true;
			}
			if (!(_multiBoxField?.GetValue(beh) is Cuboidf[] array) || array.Length == 0)
			{
				return false;
			}
			float num = float.MaxValue;
			float num2 = float.MinValue;
			float num3 = float.MaxValue;
			float num4 = float.MinValue;
			Cuboidf[] array2 = array;
			foreach (Cuboidf cuboidf in array2)
			{
				num = Math.Min(num, cuboidf.X1);
				num2 = Math.Max(num2, cuboidf.X2);
				num3 = Math.Min(num3, cuboidf.Z1);
				num4 = Math.Max(num4, cuboidf.Z2);
			}
			halfWidth = (num2 - num) * 0.5f;
			halfLength = (num4 - num3) * 0.5f;
			centerX = (num + num2) * 0.5f;
			centerZ = (num3 + num4) * 0.5f;
			return halfWidth > 0f && halfLength > 0f;
		}
		catch
		{
			return false;
		}
	}

	private void Emit(double wx, double wy, double wz, float strength, float baseRadius, float birth, RippleSource source)
	{
		int num;
		if (_count < 64)
		{
			num = _count++;
		}
		else
		{
			num = 0;
			for (int i = 1; i < _count; i++)
			{
				if (_ripples[i].Birth < _ripples[num].Birth)
				{
					num = i;
				}
			}
		}
		_ripples[num] = new Ripple
		{
			Wx = wx,
			Wy = wy,
			Wz = wz,
			Birth = birth,
			Strength = strength,
			BaseRadius = baseRadius,
			Source = source
		};
	}

	private void BuildUniformData()
	{
		Vec3f vec3f = _capi.Render?.ShaderUniforms?.PlayerPosForFoam;
		Vec3d vec3d = _capi.World?.Player?.Entity?.CameraPos;
		if (vec3f == null || vec3d == null)
		{
			_uploadCount = 0;
			_uploadCountSsr = 0;
			return;
		}
		WaterRippleConfig waterRipples = _getConfig().WaterRipples;
		float num = Math.Max(0f, waterRipples.Intensity);
		float num2 = Math.Max(0f, waterRipples.BoatIntensity);
		float num3 = Math.Max(0f, waterRipples.RaftIntensity);
		float num4 = Math.Max(0f, waterRipples.FishIntensity);
		double num5 = vec3d.X - (double)vec3f.X;
		double num6 = vec3d.Y - (double)vec3f.Y;
		double num7 = vec3d.Z - (double)vec3f.Z;
		int count = 0;
		int num8 = 0;
		int num9 = 0;
		for (int i = 0; i < _count; i++)
		{
			Ripple ripple = _ripples[i];
			float num10 = _rpTime - ripple.Birth;
			if (!(num10 >= 3f))
			{
				float num11 = ripple.BaseRadius + 1.2f * num10;
				float num12 = Math.Clamp(num10 * 4f, 0f, 1f);
				num12 = num12 * num12 * (3f - 2f * num12);
				float num13 = ripple.Strength * num12 * MathF.Exp((0f - num10) * 1f) / (1f + 1.2f * num11);
				float num14 = num13;
				num13 = num14 * ripple.Source switch
				{
					RippleSource.Boat => num2, 
					RippleSource.Raft => num3, 
					RippleSource.Fish => num4, 
					_ => num, 
				};
				bool flag = ripple.Source == RippleSource.Fish;
				float num15 = (((ripple.Source == RippleSource.Entity) | flag) ? 4f : 1f);
				float num16 = (flag ? (num11 * 0.45f) : num11);
				float num17 = (float)(ripple.Wx - num5);
				float num18 = (float)(ripple.Wy - num6);
				float num19 = (float)(ripple.Wz - num7);
				if (_ssrOn)
				{
					int num20 = num9 * 4;
					_rpASsr[num20] = num17;
					_rpASsr[num20 + 1] = num18;
					_rpASsr[num20 + 2] = num19;
					_rpASsr[num20 + 3] = num16;
					_rpBSsr[num20] = num13;
					_rpBSsr[num20 + 1] = num15;
					num9++;
				}
				if (_surfaceOn)
				{
					int num21 = num8 * 4;
					_rpA[num21] = num17;
					_rpA[num21 + 1] = num18;
					_rpA[num21 + 2] = num19;
					_rpA[num21 + 3] = num16;
					_rpB[num21] = num13;
					_rpB[num21 + 1] = num15;
					num8++;
				}
				_ripples[count++] = ripple;
			}
		}
		_count = count;
		_uploadCount = num8;
		_uploadCountSsr = num9;
	}

	public void WritePerFrame(IShaderProgram prog, EnumShaderProgram which, Provider frame, float envelope)
	{
		if (prog.HasUniform("rp_count"))
		{
			prog.Uniform("rp_count", _uploadCount);
			if (_uploadCount > 0)
			{
				prog.Uniforms4("rp_a", _uploadCount, _rpA);
				prog.Uniforms4("rp_b", _uploadCount, _rpB);
			}
		}
	}

	public void WriteStatic(IShaderProgram prog, EnumShaderProgram which, Provider frame)
	{
	}
}
