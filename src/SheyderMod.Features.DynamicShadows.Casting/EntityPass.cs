using System;
using SheyderMod.Features.DynamicShadows.Scheduling;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.DynamicShadows.Casting;

internal sealed class EntityPass(EntityCaster caster)
{
	private const int MaxCastersPerLight = 64;

	private readonly EntityCaster _caster = caster;

	private readonly int[] _sel = new int[384];

	private readonly int[] _selFaces = new int[384];

	internal void Render(ClientMain game, Vec3d camPos, ShadowLight[] lights, int count, DynamicShadowsConfig cfg, bool entityLayers, int interval, ShadowSlots slots, CubeTextures targets, ProjectionMask faceMask)
	{
		int num = Math.Clamp(cfg.EntityLightCount, 0, count);
		if (!entityLayers || num <= 0 || !_caster.Ready || !targets.AnyEntityLayers)
		{
			slots.HideAllEntityLayers();
			return;
		}
		slots.HideStaleEntityLayers(interval - 1);
		int num2 = 0;
		double num3 = double.MaxValue;
		double num4 = double.MaxValue;
		double num5 = double.MaxValue;
		double num6 = double.MinValue;
		double num7 = double.MinValue;
		double num8 = double.MinValue;
		for (int i = 0; i < count; i++)
		{
			if (num2 >= num)
			{
				break;
			}
			if (!slots.IsVisible(i))
			{
				continue;
			}
			int num9 = slots.LightSlot[i];
			if (num9 >= 0 && slots.Ready(num9) && targets.HasEntityLayers(slots.TierOf(num9)))
			{
				ref ShadowLight reference = ref lights[i];
				ref Slot reference2 = ref slots[num9];
				int num10 = faceMask.NeededFaces(reference2.X, reference2.Y, reference2.Z, reference2.Range);
				if (num10 == 0)
				{
					num10 = 63;
				}
				_sel[num2] = i;
				_selFaces[num2] = num10;
				num2++;
				num3 = Math.Min(num3, reference.WorldX - (double)reference.Range);
				num6 = Math.Max(num6, reference.WorldX + (double)reference.Range);
				num4 = Math.Min(num4, reference.WorldY - (double)reference.Range);
				num7 = Math.Max(num7, reference.WorldY + (double)reference.Range);
				num5 = Math.Min(num5, reference.WorldZ - (double)reference.Range);
				num8 = Math.Max(num8, reference.WorldZ + (double)reference.Range);
			}
		}
		if (num2 == 0)
		{
			return;
		}
		_caster.Gather(game, cfg.EntityShadows, cfg.PlayerShadows, cfg.ItemShadows, cfg.PlayerFullRateRadius, num3, num4, num5, num6, num7, num8);
		int bodyCap = Math.Clamp(cfg.EntityShadowCount, 1, 64);
		int dropCap = Math.Clamp(cfg.DroppedItemShadowCount, 0, 64);
		bool flag = false;
		try
		{
			for (int j = 0; j < num2; j++)
			{
				int num11 = _sel[j];
				int num12 = slots.LightSlot[num11];
				int num13 = _selFaces[j];
				ref ShadowLight light = ref lights[num11];
				if (_caster.Select(in light, bodyCap, dropCap, out var signature) == 0)
				{
					slots.EntityLayersDrawn(num12, any: false, num13, isStatic: false, 0uL);
					continue;
				}
				bool flag2 = _caster.SelectedBodies == 0;
				if (flag2 && slots.EntityStaticValid(num12, signature) && !slots.EntityFacesMissing(num12, num13))
				{
					slots.EntityStaticKept(num12);
					_caster.LightsStatic++;
					continue;
				}
				bool flag3 = _caster.AnyPlayerNear(in light);
				if (flag3)
				{
					_caster.LightsAtPlayerRate++;
				}
				if (!flag3 && !slots.EntityRefreshDue(num12, interval) && !slots.EntityFacesMissing(num12, num13))
				{
					_caster.LightsKept++;
					continue;
				}
				if (!flag)
				{
					flag = true;
					_caster.Begin(game, camPos);
				}
				ref Slot reference3 = ref slots[num12];
				bool flag4 = _caster.DrawLight(targets, slots.TierOf(num12), slots.LocalLayer(num12), reference3.X, reference3.Y, reference3.Z, reference3.Range, reference3.Placed, num13, ref reference3.EntityFacesClear);
				bool flag5 = flag2 & flag4;
				slots.EntityLayersDrawn(num12, flag4, num13, flag5, flag5 ? signature : 0);
			}
		}
		finally
		{
			if (flag)
			{
				_caster.End();
			}
		}
	}
}
