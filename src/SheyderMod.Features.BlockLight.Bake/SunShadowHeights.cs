using System;
using System.Collections.Generic;
using SheyderMod.Features.BlockLight.Rays;
using Vintagestory.API.MathTools;

namespace SheyderMod.Features.BlockLight.Bake;

internal static class SunShadowHeights
{
	private readonly record struct ShadowRayStep(int OffsetX, int OffsetZ, int Distance, double HeightDrop);

	private const int ChunkSize = 32;

	private const int MaxShadowDistance = 384;

	[ThreadStatic]
	private static List<ShadowRayStep>? raySteps;

	internal static bool TryCompute(in LightContext ctx, SunBlockerHeights blockers, int originX, int originZ, int size, double phaseDays, int[] heights)
	{
		Vec3f sunDirection = SunSchedule.GetSunDirection(in ctx, originX, ctx.MapSizeY - 1, originZ, phaseDays);
		if (sunDirection == null || sunDirection.Y <= 0f)
		{
			return false;
		}
		double num = Math.Sqrt(sunDirection.X * sunDirection.X + sunDirection.Z * sunDirection.Z);
		if (num < 0.001)
		{
			return false;
		}
		List<ShadowRayStep> steps = raySteps ?? (raySteps = new List<ShadowRayStep>(384));
		BuildRaySteps(steps, (double)sunDirection.X / num, (double)sunDirection.Z / num, (double)sunDirection.Y / num, out var minOffsetX, out var maxOffsetX, out var minOffsetZ, out var maxOffsetZ);
		int num2 = HighestBlocker(in ctx, blockers, originX + minOffsetX, originX + size - 1 + maxOffsetX, originZ + minOffsetZ, originZ + size - 1 + maxOffsetZ);
		for (int i = 0; i < size; i++)
		{
			for (int j = 0; j < size; j++)
			{
				heights[i * size + j] = ((num2 < 0) ? (-1) : GetShadowHeight(in ctx, blockers, originX + j, originZ + i, steps, num2));
			}
		}
		return true;
	}

	private static void BuildRaySteps(List<ShadowRayStep> steps, double stepX, double stepZ, double risePerBlock, out int minOffsetX, out int maxOffsetX, out int minOffsetZ, out int maxOffsetZ)
	{
		steps.Clear();
		minOffsetX = (maxOffsetX = (minOffsetZ = (maxOffsetZ = 0)));
		double num = 0.5;
		double num2 = 0.5;
		int num3 = 0;
		int num4 = 0;
		for (int i = 1; i <= 384; i++)
		{
			num += stepX;
			num2 += stepZ;
			int num5 = (int)Math.Floor(num);
			int num6 = (int)Math.Floor(num2);
			if (num5 != num3 || num6 != num4)
			{
				num3 = num5;
				num4 = num6;
				steps.Add(new ShadowRayStep(num5, num6, i, (double)i * risePerBlock));
				minOffsetX = Math.Min(minOffsetX, num5);
				maxOffsetX = Math.Max(maxOffsetX, num5);
				minOffsetZ = Math.Min(minOffsetZ, num6);
				maxOffsetZ = Math.Max(maxOffsetZ, num6);
			}
		}
	}

	private static int HighestBlocker(in LightContext ctx, SunBlockerHeights blockers, int minX, int maxX, int minZ, int maxZ)
	{
		int num = Math.Max(minX, 0) / 32;
		int num2 = Math.Min(maxX, ctx.MapSizeX - 1) / 32;
		int num3 = Math.Max(minZ, 0) / 32;
		int num4 = Math.Min(maxZ, ctx.MapSizeZ - 1) / 32;
		int num5 = -1;
		for (int i = num3; i <= num4; i++)
		{
			for (int j = num; j <= num2; j++)
			{
				SunBlockerHeights.Entry entry = blockers.Get(in ctx, j, i);
				if (entry != null && entry.Max > num5)
				{
					num5 = entry.Max;
				}
			}
		}
		return num5;
	}

	private static int GetShadowHeight(in LightContext ctx, SunBlockerHeights blockers, int x, int z, List<ShadowRayStep> steps, int ceiling)
	{
		int num = -1;
		int num2 = int.MinValue;
		int num3 = int.MinValue;
		SunBlockerHeights.Entry entry = null;
		for (int i = 0; i < steps.Count; i++)
		{
			ShadowRayStep shadowRayStep = steps[i];
			if ((double)ceiling - shadowRayStep.HeightDrop <= (double)num)
			{
				break;
			}
			int num4 = x + shadowRayStep.OffsetX;
			int num5 = z + shadowRayStep.OffsetZ;
			if (num4 < 0 || num5 < 0 || num4 >= ctx.MapSizeX || num5 >= ctx.MapSizeZ)
			{
				break;
			}
			int num6 = num4 / 32;
			int num7 = num5 / 32;
			if (num6 != num2 || num7 != num3)
			{
				num2 = num6;
				num3 = num7;
				entry = blockers.Get(in ctx, num2, num3);
				if (entry == null)
				{
					break;
				}
			}
			int num8 = (int)Math.Floor((double)entry.Heights[num5 % 32 * 32 + num4 % 32] - shadowRayStep.HeightDrop);
			if (num8 > num)
			{
				num = num8;
			}
			if (num8 < 0 && shadowRayStep.Distance > 32)
			{
				break;
			}
		}
		return num;
	}
}
