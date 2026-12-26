using System;
using HarmonyLib;
using SheyderMod.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SheyderMod.Features.BlockLight.Smooth;

[EngineBinding(ModFeature.BlockLightSmoothEntities)]
[HarmonyPatch(typeof(EntityShapeRenderer), "BeforeRender")]
internal static class EntityLightPatch
{
	private static readonly AccessTools.FieldRef<EntityShapeRenderer, Vec4f> _lightRgbs = AccessTools.FieldRefAccess<EntityShapeRenderer, Vec4f>("lightrgbs");

	[ThreadStatic]
	private static BlockPos? _tapPos;

	private static void Postfix(EntityShapeRenderer __instance)
	{
		if (!BlockLightGates.SmoothEntities)
		{
			return;
		}
		try
		{
			Entity entity = __instance.entity;
			Vec4f vec4f = _lightRgbs(__instance);
			if (entity != null && vec4f != null)
			{
				Cuboidf selectionBox = entity.SelectionBox;
				Cuboidf originSelectionBox = entity.OriginSelectionBox;
				if (selectionBox != null && originSelectionBox != null)
				{
					EntityPos pos = entity.Pos;
					double px = pos.X + (double)(selectionBox.X1 - originSelectionBox.X1);
					double pz = pos.Z + (double)(selectionBox.Z1 - originSelectionBox.Z1);
					double py = pos.Y + (double)((selectionBox.Y1 + selectionBox.Y2) * 0.5f);
					Sample(__instance.capi.World.BlockAccessor, px, py, pz, pos.Dimension, vec4f);
				}
			}
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightSmoothEntities, e);
		}
	}

	private static void Sample(IBlockAccessor accessor, double px, double py, double pz, int dimension, Vec4f into)
	{
		double num = px - 0.5;
		double num2 = py - 0.5;
		double num3 = pz - 0.5;
		int num4 = (int)Math.Floor(num);
		int num5 = (int)Math.Floor(num2);
		int num6 = (int)Math.Floor(num3);
		float num7 = (float)(num - (double)num4);
		float num8 = (float)(num2 - (double)num5);
		float num9 = (float)(num3 - (double)num6);
		float num10 = 1f - num7;
		float num11 = 1f - num8;
		float num12 = 1f - num9;
		float num13 = 0f;
		float num14 = 0f;
		float num15 = 0f;
		float num16 = 0f;
		float num17 = 0f;
		BlockPos blockPos = _tapPos ?? (_tapPos = new BlockPos(0));
		blockPos.SetDimension(dimension);
		for (int i = 0; i < 8; i++)
		{
			int num18 = i & 1;
			int num19 = (i >> 1) & 1;
			int num20 = (i >> 2) & 1;
			float num21 = ((num18 == 0) ? num10 : num7) * ((num19 == 0) ? num11 : num8) * ((num20 == 0) ? num12 : num9);
			if (!(num21 <= 0f))
			{
				blockPos.Set(num4 + num18, num5 + num19, num6 + num20);
				Block block = accessor.GetBlock(blockPos);
				if (block != null && !block.AllSidesOpaque)
				{
					Vec4f lightRGBs = accessor.GetLightRGBs(blockPos);
					num13 += lightRGBs.R * num21;
					num14 += lightRGBs.G * num21;
					num15 += lightRGBs.B * num21;
					num16 += lightRGBs.A * num21;
					num17 += num21;
				}
			}
		}
		if (!(num17 <= 0f))
		{
			float num22 = 1f / num17;
			into.R = num13 * num22;
			into.G = num14 * num22;
			into.B = num15 * num22;
			into.A = num16 * num22;
		}
	}
}
