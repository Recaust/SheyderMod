using System;
using SheyderMod.Features.DynamicShadows.Casting;

namespace SheyderMod.Features.DynamicShadows.Scheduling;

internal sealed class TierPlanner
{
	private sealed class Layout
	{
		internal readonly int[] Sizes = new int[3];

		internal readonly int[] Slots = new int[3];

		internal bool EntityLayers;

		internal bool Matches(Layout o)
		{
			if (EntityLayers != o.EntityLayers)
			{
				return false;
			}
			for (int i = 0; i < 3; i++)
			{
				if (Sizes[i] != o.Sizes[i] || Slots[i] != o.Slots[i])
				{
					return false;
				}
			}
			return true;
		}

		internal void CopyFrom(Layout o)
		{
			Array.Copy(o.Sizes, Sizes, 3);
			Array.Copy(o.Slots, Slots, 3);
			EntityLayers = o.EntityLayers;
		}
	}

	private const long SettleMs = 500L;

	private const double DistanceHysteresis = 2.0;

	private const int RankHysteresis = 2;

	internal static readonly int[] NoSlots = new int[3];

	private readonly Layout _wanted = new Layout();

	private readonly Layout _pending = new Layout();

	private readonly Layout _applied = new Layout();

	private long _pendingSinceMs;

	private readonly int[] _actualSlots = new int[3];

	internal bool Apply(DynamicShadowsConfig cfg, int maxLights, bool entityLayers, CubeTextures targets, ShadowSlots slots, out bool rebuilt)
	{
		int num = Math.Clamp(cfg.NearTierLights, 1, maxLights);
		int num2 = Math.Clamp(cfg.MidTierLights, 0, maxLights - num);
		_wanted.Sizes[0] = cfg.Resolution;
		_wanted.Slots[0] = num;
		_wanted.Sizes[1] = cfg.Resolution / 2;
		_wanted.Slots[1] = num2;
		_wanted.Sizes[2] = cfg.Resolution / 4;
		_wanted.Slots[2] = maxLights - num - num2;
		_wanted.EntityLayers = entityLayers;
		long tickCount = Environment.TickCount64;
		if (!_pending.Matches(_wanted))
		{
			_pending.CopyFrom(_wanted);
			_pendingSinceMs = tickCount;
		}
		if (!targets.Allocated || tickCount - _pendingSinceMs >= 500)
		{
			_applied.CopyFrom(_pending);
		}
		if (!targets.EnsureTiers(_applied.Sizes, _applied.Slots, _applied.EntityLayers, out rebuilt))
		{
			return false;
		}
		if (rebuilt)
		{
			for (int i = 0; i < 3; i++)
			{
				_actualSlots[i] = targets.SlotCount(i);
			}
			slots.Reset(_actualSlots);
		}
		return true;
	}

	internal void AssignTiers(ShadowLight[] lights, int count, double px, double py, double pz, int nearDistance, int midDistance, CubeTextures targets, ShadowSlots slots)
	{
		int num = targets.SlotCount(0);
		int num2 = targets.SlotCount(1);
		int num3 = 0;
		for (int i = 0; i < count; i++)
		{
			ref ShadowLight reference = ref lights[i];
			int num4 = slots.CurrentTier(in reference);
			if (!slots.IsVisible(i))
			{
				slots.SetTier(i, num4);
				continue;
			}
			double num5 = reference.WorldX - px;
			double num6 = reference.WorldY - py;
			double num7 = reference.WorldZ - pz;
			double num8 = Math.Sqrt(num5 * num5 + num6 * num6 + num7 * num7);
			int val = ((!(num8 <= Lean(nearDistance, 0, num4, 2.0))) ? ((num8 <= Lean(midDistance, 1, num4, 2.0)) ? 1 : 2) : 0);
			int val2 = ((!((double)num3 < Lean(num, 0, num4, 2.0))) ? (((double)num3 < Lean(num + num2, 1, num4, 2.0)) ? 1 : 2) : 0);
			num3++;
			int num9 = Math.Max(val, val2);
			while (num9 > 0 && targets.SlotCount(num9) == 0)
			{
				num9--;
			}
			slots.SetTier(i, num9);
		}
	}

	private static double Lean(double boundary, int finerTier, int current, double lean)
	{
		if (current >= 0)
		{
			if (current > finerTier)
			{
				return boundary - lean;
			}
			return boundary + lean;
		}
		return boundary;
	}
}
