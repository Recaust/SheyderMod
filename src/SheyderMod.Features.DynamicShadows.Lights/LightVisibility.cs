using System;
using SheyderMod.Features.DynamicShadows.Casting;
using SheyderMod.Features.DynamicShadows.Scheduling;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.DynamicShadows.Lights;

internal sealed class LightVisibility
{
	private const float LampViewRadius = 2f;

	private readonly BlockPos _occPos = new BlockPos(0);

	internal void MarkOnScreen(ClientMain game, ShadowLight[] lights, int count, ShadowSlots slots)
	{
		for (int i = 0; i < count; i++)
		{
			ref ShadowLight reference = ref lights[i];
			slots.SetVisible(i, InFrustum(game, reference.WorldX, reference.WorldY, reference.WorldZ, reference.Range));
		}
	}

	internal void MarkFluid(ClientMain game, ShadowLight[] lights, int count, Vec3d camPos, DynamicShadowsConfig cfg, ShadowSlots slots, CubeTextures targets)
	{
		EntityPos pos = game.EntityPlayer.Pos;
		double x = pos.X;
		double y = pos.Y;
		double z = pos.Z;
		Vec3d localEyePos = game.EntityPlayer.LocalEyePos;
		double num = camPos.X + (localEyePos?.X ?? 0.0);
		double num2 = camPos.Y + (localEyePos?.Y ?? 0.0);
		double num3 = camPos.Z + (localEyePos?.Z ?? 0.0);
		double num4 = (double)cfg.FluidRadius * (double)cfg.FluidRadius;
		double num5 = cfg.FluidViewDistance;
		double num6 = num5 * num5;
		bool flag = cfg.GrassShadows && cfg.AnimatedShadows;
		IBlockAccessor blockAccessor = game.BlockAccessor;
		for (int i = 0; i < count; i++)
		{
			ref ShadowLight reference = ref lights[i];
			double worldX = reference.WorldX;
			double worldY = reference.WorldY;
			double worldZ = reference.WorldZ;
			bool fluid = false;
			int num7 = slots.RenderSlot(i);
			if (flag && num7 >= 0 && targets.HasFoliageLayers(slots.TierOf(num7)))
			{
				double num8 = worldX - x;
				double num9 = worldY - y;
				double num10 = worldZ - z;
				if (num8 * num8 + num9 * num9 + num10 * num10 <= num4)
				{
					fluid = true;
				}
				else if (num5 > 0.0)
				{
					double num11 = worldX - num;
					double num12 = worldY - num2;
					double num13 = worldZ - num3;
					fluid = num11 * num11 + num12 * num12 + num13 * num13 <= num6 && InFrustum(game, worldX, worldY, worldZ, 2f) && !Occluded(blockAccessor, num, num2, num3, worldX, worldY, worldZ);
				}
			}
			slots.SetFluid(i, fluid);
		}
	}

	private bool Occluded(IBlockAccessor blocks, double ex, double ey, double ez, double lx, double ly, double lz)
	{
		double num = lx - ex;
		double num2 = ly - ey;
		double num3 = lz - ez;
		if (!(num * num + num2 * num2 + num3 * num3 >= 4.0))
		{
			return false;
		}
		int num4 = (int)Math.Floor(ex);
		int num5 = (int)Math.Floor(ey);
		int num6 = (int)Math.Floor(ez);
		int num7 = (int)Math.Floor(lx);
		int num8 = (int)Math.Floor(ly);
		int num9 = (int)Math.Floor(lz);
		int num10 = Math.Sign(num);
		int num11 = Math.Sign(num2);
		int num12 = Math.Sign(num3);
		double num13 = ((num10 != 0) ? (1.0 / Math.Abs(num)) : double.PositiveInfinity);
		double num14 = ((num11 != 0) ? (1.0 / Math.Abs(num2)) : double.PositiveInfinity);
		double num15 = ((num12 != 0) ? (1.0 / Math.Abs(num3)) : double.PositiveInfinity);
		double num16;
		if (num10 > 0)
		{
			num16 = ((double)(num4 + 1) - ex) / num;
		}
		else
		{
			num16 = ((num10 < 0) ? (((double)num4 - ex) / num) : double.PositiveInfinity);
		}
		double num17;
		if (num11 > 0)
		{
			num17 = ((double)(num5 + 1) - ey) / num2;
		}
		else
		{
			num17 = ((num11 < 0) ? (((double)num5 - ey) / num2) : double.PositiveInfinity);
		}
		double num18;
		if (num12 > 0)
		{
			num18 = ((double)(num6 + 1) - ez) / num3;
		}
		else
		{
			num18 = ((num12 < 0) ? (((double)num6 - ez) / num3) : double.PositiveInfinity);
		}
		Block block;
		do
		{
			if (num16 <= num17 && num16 <= num18)
			{
				if (num16 > 1.0)
				{
					return false;
				}
				num4 += num10;
				num16 += num13;
			}
			else if (num17 <= num18)
			{
				if (num17 > 1.0)
				{
					return false;
				}
				num5 += num11;
				num17 += num14;
			}
			else
			{
				if (num18 > 1.0)
				{
					return false;
				}
				num6 += num12;
				num18 += num15;
			}
			if (num4 == num7 && num5 == num8 && num6 == num9)
			{
				return false;
			}
			_occPos.Set(num4, num5, num6);
			block = blocks.GetBlock(_occPos);
		}
		while (block == null || !block.AllSidesOpaque);
		return true;
	}

	private static bool InFrustum(ClientMain game, double x, double y, double z, float radius)
	{
		try
		{
			return game.frustumCuller.SphereInFrustum(x, y, z, radius);
		}
		catch (NullReferenceException)
		{
			return true;
		}
	}
}
