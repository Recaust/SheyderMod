using System;

namespace SheyderMod.Features.DynamicShadows.Scheduling;

internal readonly struct ChangeBox(double minX, double minY, double minZ, double maxX, double maxY, double maxZ)
{
	internal readonly double MinX = minX;

	internal readonly double MinY = minY;

	internal readonly double MinZ = minZ;

	internal readonly double MaxX = maxX;

	internal readonly double MaxY = maxY;

	internal readonly double MaxZ = maxZ;

	internal static readonly ChangeBox Everything = new ChangeBox(double.MinValue, double.MinValue, double.MinValue, double.MaxValue, double.MaxValue, double.MaxValue);

	internal static ChangeBox AroundBlock(int x, int y, int z, int margin)
	{
		return new ChangeBox(x - margin, y - margin, z - margin, x + 1 + margin, y + 1 + margin, z + 1 + margin);
	}

	internal static ChangeBox AroundChunk(int cx, int cy, int cz, int margin)
	{
		return new ChangeBox(cx * 32 - margin, cy * 32 - margin, cz * 32 - margin, (cx + 1) * 32 + margin, (cy + 1) * 32 + margin, (cz + 1) * 32 + margin);
	}

	internal ChangeBox Union(in ChangeBox o)
	{
		return new ChangeBox(Math.Min(MinX, o.MinX), Math.Min(MinY, o.MinY), Math.Min(MinZ, o.MinZ), Math.Max(MaxX, o.MaxX), Math.Max(MaxY, o.MaxY), Math.Max(MaxZ, o.MaxZ));
	}

	internal double DistanceSq(double x, double y, double z)
	{
		double num;
		if (x < MinX)
		{
			num = MinX - x;
		}
		else
		{
			num = ((x > MaxX) ? (x - MaxX) : 0.0);
		}
		double num2;
		if (y < MinY)
		{
			num2 = MinY - y;
		}
		else
		{
			num2 = ((y > MaxY) ? (y - MaxY) : 0.0);
		}
		double num3;
		if (z < MinZ)
		{
			num3 = MinZ - z;
		}
		else
		{
			num3 = ((z > MaxZ) ? (z - MaxZ) : 0.0);
		}
		return num * num + num2 * num2 + num3 * num3;
	}
}
