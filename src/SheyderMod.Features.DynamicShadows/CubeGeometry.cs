using System;
using Vintagestory.API.MathTools;

namespace SheyderMod.Features.DynamicShadows;

internal sealed class CubeGeometry
{
	internal const int Count = 6;

	internal const int AllFaces = 63;

	private static readonly double[][] Dir = new double[6][]
	{
		new double[3] { 1.0, 0.0, 0.0 },
		new double[3] { -1.0, 0.0, 0.0 },
		new double[3] { 0.0, 1.0, 0.0 },
		new double[3] { 0.0, -1.0, 0.0 },
		new double[3] { 0.0, 0.0, 1.0 },
		new double[3] { 0.0, 0.0, -1.0 }
	};

	private static readonly double[][] Up = new double[6][]
	{
		new double[3] { 0.0, -1.0, 0.0 },
		new double[3] { 0.0, -1.0, 0.0 },
		new double[3] { 0.0, 0.0, 1.0 },
		new double[3] { 0.0, 0.0, -1.0 },
		new double[3] { 0.0, -1.0, 0.0 },
		new double[3] { 0.0, -1.0, 0.0 }
	};

	private const double NearPlaneCarried = 0.08;

	private const double NearPlaneBlock = 0.45;

	private const double MinRangePlaced = 1.1;

	private readonly double[] _eye = new double[3];

	private readonly double[] _center = new double[3];

	internal static double NearPlaneFor(bool placed)
	{
		if (!placed)
		{
			return 0.08;
		}
		return 0.45;
	}

	internal static double MinRangeFor(bool placed)
	{
		if (!placed)
		{
			return 0.16;
		}
		return 1.1;
	}

	internal void BuildView(int face, double eyeX, double eyeY, double eyeZ, double[] view)
	{
		double[] array = Dir[face];
		_eye[0] = eyeX;
		_eye[1] = eyeY;
		_eye[2] = eyeZ;
		_center[0] = eyeX + array[0];
		_center[1] = eyeY + array[1];
		_center[2] = eyeZ + array[2];
		Mat4d.LookAt(view, _eye, _center, Up[face]);
	}

	internal static int FacesTouchedBySphere(double dx, double dy, double dz, double radius)
	{
		double num = (0.0 - radius) * 1.4142135623730951;
		double num2 = Math.Abs(dx);
		double num3 = Math.Abs(dy);
		double num4 = Math.Abs(dz);
		int num5 = 0;
		if (dx - num3 >= num && dx - num4 >= num)
		{
			num5 |= 1;
		}
		if (0.0 - dx - num3 >= num && 0.0 - dx - num4 >= num)
		{
			num5 |= 2;
		}
		if (dy - num2 >= num && dy - num4 >= num)
		{
			num5 |= 4;
		}
		if (0.0 - dy - num2 >= num && 0.0 - dy - num4 >= num)
		{
			num5 |= 8;
		}
		if (dz - num2 >= num && dz - num3 >= num)
		{
			num5 |= 0x10;
		}
		if (0.0 - dz - num2 >= num && 0.0 - dz - num3 >= num)
		{
			num5 |= 0x20;
		}
		return num5;
	}

	internal static int FacesTouchedByBox(double x0, double x1, double y0, double y1, double z0, double z1)
	{
		double num = MinAbs(x0, x1);
		double num2 = MinAbs(y0, y1);
		double num3 = MinAbs(z0, z1);
		int num4 = 0;
		if (x1 >= num2 && x1 >= num3)
		{
			num4 |= 1;
		}
		if (0.0 - x0 >= num2 && 0.0 - x0 >= num3)
		{
			num4 |= 2;
		}
		if (y1 >= num && y1 >= num3)
		{
			num4 |= 4;
		}
		if (0.0 - y0 >= num && 0.0 - y0 >= num3)
		{
			num4 |= 8;
		}
		if (z1 >= num && z1 >= num2)
		{
			num4 |= 0x10;
		}
		if (0.0 - z0 >= num && 0.0 - z0 >= num2)
		{
			num4 |= 0x20;
		}
		return num4;
	}

	private static double MinAbs(double lo, double hi)
	{
		if (!(lo > 0.0))
		{
			if (!(hi < 0.0))
			{
				return 0.0;
			}
			return 0.0 - hi;
		}
		return lo;
	}
}
