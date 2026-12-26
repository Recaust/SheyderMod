using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SheyderMod.Features.BlockLight.Rays;

internal static class RayGeometry
{
	private const double TinyRayNudge = 1E-07;

	internal const int FullyBlockingLightAbsorption = 32;

	internal const double FaceRayNear = 0.2;

	internal const double FaceRayFar = 0.8;

	internal static double FirstVoxelCrossing(double start, double delta, int step)
	{
		if (step == 0)
		{
			return double.PositiveInfinity;
		}
		return (((step > 0) ? (Math.Floor(start) + 1.0) : Math.Floor(start)) - start) / delta;
	}

	internal static bool SegmentHitsCollisionBoxes(IBlockAccessor blockAccess, Block block, BlockPos pos, double startX, double startY, double startZ, double endX, double endY, double endZ)
	{
		Cuboidf[] collisionBoxes = block.GetCollisionBoxes(blockAccess, pos);
		if (collisionBoxes == null)
		{
			return false;
		}
		return SegmentHitsBoxes(collisionBoxes, pos, startX, startY, startZ, endX, endY, endZ);
	}

	internal static bool SegmentHitsBoxes(Cuboidf[] boxes, BlockPos pos, double startX, double startY, double startZ, double endX, double endY, double endZ)
	{
		double dx = endX - startX;
		double dy = endY - startY;
		double dz = endZ - startZ;
		for (int i = 0; i < boxes.Length; i++)
		{
			if (SegmentHitsBox(boxes[i], pos, startX, startY, startZ, dx, dy, dz))
			{
				return true;
			}
		}
		return false;
	}

	private static bool SegmentHitsBox(Cuboidf box, BlockPos pos, double startX, double startY, double startZ, double dx, double dy, double dz)
	{
		double tMin = 0.0;
		double tMax = 1.0;
		if (ClipAxis(startX, dx, (float)pos.X + box.MinX, (float)pos.X + box.MaxX, ref tMin, ref tMax) && ClipAxis(startY, dy, (float)pos.InternalY + box.MinY, (float)pos.InternalY + box.MaxY, ref tMin, ref tMax))
		{
			return ClipAxis(startZ, dz, (float)pos.Z + box.MinZ, (float)pos.Z + box.MaxZ, ref tMin, ref tMax);
		}
		return false;
	}

	private static bool ClipAxis(double start, double delta, double min, double max, ref double tMin, ref double tMax)
	{
		if (Math.Abs(delta) < 1E-07)
		{
			if (start >= min)
			{
				return start <= max;
			}
			return false;
		}
		double num = (min - start) / delta;
		double num2 = (max - start) / delta;
		if (num > num2)
		{
			double num3 = num2;
			num2 = num;
			num = num3;
		}
		if (num > tMin)
		{
			tMin = num;
		}
		if (num2 < tMax)
		{
			tMax = num2;
		}
		if (tMin <= tMax && tMax >= 0.0)
		{
			return tMin <= 1.0;
		}
		return false;
	}
}
