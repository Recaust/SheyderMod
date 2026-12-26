using System;
using System.Runtime.CompilerServices;
using Vintagestory.API.MathTools;

namespace SheyderMod.Features.SunShadows;

internal sealed class ShadowLevel
{
	internal double HalfSize;

	private double _zTop;

	private double _zCullTop;

	private double _zBottom;

	private double _anchorX;

	private double _anchorY;

	private double _anchorZ;

	private bool _anchorValid;

	private double Xx;

	private double Xz;

	private double Yx;

	private double Yy;

	private double Yz;

	private double Zx;

	private double Zy;

	private double Zz;

	private double _aXx;

	private double _aXz;

	private double _aYx;

	private double _aYy;

	private double _aYz;

	private double _aZx;

	private double _aZy;

	private double _aZz;

	private double _left;

	private double _right;

	private double _bottom;

	private double _top;

	internal readonly double[] View = Mat4d.Create();

	internal readonly double[] ViewAbs = Mat4d.Create();

	internal readonly double[] Proj = Mat4d.Create();

	internal readonly double[] ProjCull = Mat4d.Create();

	internal readonly float[] Mvp = new float[16];

	internal readonly float[] ToShadowSpace = new float[16];

	private readonly double[] _hullX = new double[6];

	private readonly double[] _hullY = new double[6];

	private int _hullCount;

	private double _hullX0;

	private double _hullX1;

	private double _hullY0;

	private double _hullY1;

	private double _discX;

	private double _discY;

	private double _discR2;

	private readonly double[] _ptX = new double[5];

	private readonly double[] _ptY = new double[5];

	private readonly double[] _mvp = Mat4d.Create();

	private readonly double[] _shadowSpace = Mat4d.Create();

	private static readonly double[] Offset = CreateOffset();

	private const double FarSideScale = 1.05;

	private const double FarSideMargin = 8.0;

	private readonly double[] _rectProj = Mat4d.Create();

	private readonly double[] _rectMvp = Mat4d.Create();

	internal double DepthSpan => _zTop - _zBottom;

	internal double Left => _left;

	internal double Right => _right;

	internal double Bottom => _bottom;

	internal double Top => _top;

	private static double AnchorRadiusFor(double halfSize)
	{
		return Math.Max(4.0, halfSize / 8.0);
	}

	private static double AnchorCellFor(double halfSize)
	{
		return AnchorRadiusFor(halfSize) / 2.0;
	}

	internal void Build(double lx, double ly, double lz, Vec3d cam, double halfSize, int resolution, double sunwardDepth, double cullReach)
	{
		HalfSize = halfSize;
		SetBasis(lx, ly, lz);
		double num = AnchorRadiusFor(halfSize);
		double num2 = AnchorCellFor(halfSize);
		if (!_anchorValid || Math.Abs(cam.X - _anchorX) > num || Math.Abs(cam.Y - _anchorY) > num || Math.Abs(cam.Z - _anchorZ) > num)
		{
			_anchorX = num2 * Math.Round(cam.X / num2);
			_anchorY = num2 * Math.Round(cam.Y / num2);
			_anchorZ = num2 * Math.Round(cam.Z / num2);
			_anchorValid = true;
		}
		double num3 = 2.0 * halfSize / (double)resolution;
		double num4 = cam.X - _anchorX;
		double num5 = cam.Y - _anchorY;
		double num6 = cam.Z - _anchorZ;
		double num7 = Xx * num4 + Xz * num6;
		double num8 = Yx * num4 + Yy * num5 + Yz * num6;
		double num9 = num7 - num3 * Math.Floor(num7 / num3);
		double num10 = num8 - num3 * Math.Floor(num8 / num3);
		_left = 0.0 - halfSize - num9;
		_right = halfSize - num9;
		_bottom = 0.0 - halfSize - num10;
		_top = halfSize - num10;
		_zTop = halfSize + sunwardDepth;
		_zCullTop = halfSize + Math.Max(cullReach, sunwardDepth);
		_zBottom = 0.0 - (halfSize * 1.05 + 8.0);
		WriteMatrices(cam);
	}

	internal static double DepthRange(double halfSize, double sunwardDepth)
	{
		return halfSize + sunwardDepth + halfSize * 1.05 + 8.0;
	}

	private void SetBasis(double lx, double ly, double lz)
	{
		Zx = lx;
		Zy = ly;
		Zz = lz;
		Xx = lz;
		Xz = 0.0 - lx;
		double num = Math.Sqrt(Xx * Xx + Xz * Xz);
		if (num < 1E-06)
		{
			Xx = 1.0;
			Xz = 0.0;
		}
		else
		{
			Xx /= num;
			Xz /= num;
		}
		Yx = ly * Xz;
		Yy = lz * Xx - lx * Xz;
		Yz = (0.0 - ly) * Xx;
		_aXx = Math.Abs(Xx);
		_aXz = Math.Abs(Xz);
		_aYx = Math.Abs(Yx);
		_aYy = Math.Abs(Yy);
		_aYz = Math.Abs(Yz);
		_aZx = Math.Abs(Zx);
		_aZy = Math.Abs(Zy);
		_aZz = Math.Abs(Zz);
	}

	internal void SetViewHull(double[] invView, double tanX, double tanY, double radius)
	{
		_hullCount = 0;
		Corner(invView, 0.0, 0.0, 0.0, 0);
		Corner(invView, (0.0 - tanX) * radius, (0.0 - tanY) * radius, 0.0 - radius, 1);
		Corner(invView, tanX * radius, (0.0 - tanY) * radius, 0.0 - radius, 2);
		Corner(invView, tanX * radius, tanY * radius, 0.0 - radius, 3);
		Corner(invView, (0.0 - tanX) * radius, tanY * radius, 0.0 - radius, 4);
		_discX = _ptX[0];
		_discY = _ptY[0];
		_discR2 = radius * radius;
		ConvexHull();
		if (_hullCount < 3)
		{
			_hullCount = 0;
			return;
		}
		_hullX0 = (_hullX1 = _hullX[0]);
		_hullY0 = (_hullY1 = _hullY[0]);
		for (int i = 1; i < _hullCount; i++)
		{
			_hullX0 = Math.Min(_hullX0, _hullX[i]);
			_hullX1 = Math.Max(_hullX1, _hullX[i]);
			_hullY0 = Math.Min(_hullY0, _hullY[i]);
			_hullY1 = Math.Max(_hullY1, _hullY[i]);
		}
		_hullX0 = Math.Max(_hullX0, _discX - radius);
		_hullX1 = Math.Min(_hullX1, _discX + radius);
		_hullY0 = Math.Max(_hullY0, _discY - radius);
		_hullY1 = Math.Min(_hullY1, _discY + radius);
		double num = Math.Max(_left, _hullX0);
		double num2 = Math.Min(_right, _hullX1);
		double num3 = Math.Max(_bottom, _hullY0);
		double num4 = Math.Min(_top, _hullY1);
		if (num < num2 && num3 < num4)
		{
			Mat4d.Ortho(ProjCull, num, num2, num3, num4, 0.0 - _zCullTop, 0.0 - _zBottom);
		}
	}

	internal bool Casts(in Sphere s, double camX, double camY, double camZ, out double towardLight)
	{
		double num = (double)s.x - camX;
		double num2 = (double)s.y - camY;
		double num3 = (double)s.z - camZ;
		double num4 = Xx * num + Xz * num3;
		double num5 = Yx * num + Yy * num2 + Yz * num3;
		double num6 = (towardLight = Zx * num + Zy * num2 + Zz * num3);
		double num7 = _aXx * (double)s.radius + _aXz * (double)s.radiusZ;
		double num8 = _aYx * (double)s.radius + _aYy * (double)s.radiusY + _aYz * (double)s.radiusZ;
		double num9 = _aZx * (double)s.radius + _aZy * (double)s.radiusY + _aZz * (double)s.radiusZ;
		if (num4 + num7 < _left || num4 - num7 > _right || num5 + num8 < _bottom || num5 - num8 > _top || num6 - num9 > _zCullTop || num6 + num9 < _zBottom)
		{
			return false;
		}
		if (_hullCount != 0)
		{
			return InViewHull(num4, num5, num7, num8);
		}
		return true;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal void Project(double rx, double ry, double rz, double radius, double radiusY, double radiusZ, out double qx, out double qy, out double qz, out double ex, out double ey, out double ez)
	{
		qx = Xx * rx + Xz * rz;
		qy = Yx * rx + Yy * ry + Yz * rz;
		qz = Zx * rx + Zy * ry + Zz * rz;
		ex = _aXx * radius + _aXz * radiusZ;
		ey = _aYx * radius + _aYy * radiusY + _aYz * radiusZ;
		ez = _aZx * radius + _aZy * radiusY + _aZz * radiusZ;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal bool Casts(double qx, double qy, double qz, double ex, double ey, double ez)
	{
		if (qx + ex < _left || qx - ex > _right || qy + ey < _bottom || qy - ey > _top || qz - ez > _zCullTop || qz + ez < _zBottom)
		{
			return false;
		}
		if (_hullCount != 0)
		{
			return InViewHull(qx, qy, ex, ey);
		}
		return true;
	}

	internal void ClipToReceivers(ref double x0, ref double x1, ref double y0, ref double y1)
	{
		x0 = Math.Max(x0, _left);
		x1 = Math.Min(x1, _right);
		y0 = Math.Max(y0, _bottom);
		y1 = Math.Min(y1, _top);
		if (_hullCount != 0)
		{
			x0 = Math.Max(x0, _hullX0);
			x1 = Math.Min(x1, _hullX1);
			y0 = Math.Max(y0, _hullY0);
			y1 = Math.Min(y1, _hullY1);
		}
	}

	internal void AnchorLight(Vec3d cam, out double ax, out double ay)
	{
		double num = _anchorX - cam.X;
		double num2 = _anchorY - cam.Y;
		double num3 = _anchorZ - cam.Z;
		ax = Xx * num + Xz * num3;
		ay = Yx * num + Yy * num2 + Yz * num3;
	}

	internal void RectMvp(double x0, double x1, double y0, double y1, float[] mvp)
	{
		Mat4d.Ortho(_rectProj, x0, x1, y0, y1, 0.0 - _zTop, 0.0 - _zBottom);
		Mat4d.Mul(_rectMvp, _rectProj, View);
		for (int i = 0; i < 16; i++)
		{
			mvp[i] = (float)_rectMvp[i];
		}
	}

	internal void ToMapUv(double qx, double qy, out double u, out double v)
	{
		u = (qx - _left) / (_right - _left);
		v = (qy - _bottom) / (_top - _bottom);
	}

	internal double ToMapDepth(double qz)
	{
		return (_zTop - qz) / (_zTop - _zBottom);
	}

	private bool InViewHull(double qx, double qy, double ex, double ey)
	{
		if (qx + ex < _hullX0 || qx - ex > _hullX1 || qy + ey < _hullY0 || qy - ey > _hullY1)
		{
			return false;
		}
		double num = Math.Max(Math.Abs(qx - _discX) - ex, 0.0);
		double num2 = Math.Max(Math.Abs(qy - _discY) - ey, 0.0);
		if (num * num + num2 * num2 > _discR2)
		{
			return false;
		}
		for (int i = 0; i < _hullCount; i++)
		{
			int num3 = ((i + 1 != _hullCount) ? (i + 1) : 0);
			double num4 = _hullY[num3] - _hullY[i];
			double num5 = _hullX[i] - _hullX[num3];
			if (num4 * qx + num5 * qy - Math.Abs(num4) * ex - Math.Abs(num5) * ey > num4 * _hullX[i] + num5 * _hullY[i])
			{
				return false;
			}
		}
		return true;
	}

	private void Corner(double[] inv, double vx, double vy, double vz, int k)
	{
		double num = inv[0] * vx + inv[4] * vy + inv[8] * vz + inv[12];
		double num2 = inv[1] * vx + inv[5] * vy + inv[9] * vz + inv[13];
		double num3 = inv[2] * vx + inv[6] * vy + inv[10] * vz + inv[14];
		_ptX[k] = Xx * num + Xz * num3;
		_ptY[k] = Yx * num + Yy * num2 + Yz * num3;
	}

	private void ConvexHull()
	{
		for (int i = 1; i < 5; i++)
		{
			double num = _ptX[i];
			double num2 = _ptY[i];
			int num3 = i - 1;
			while (num3 >= 0 && (_ptX[num3] > num || (_ptX[num3] == num && _ptY[num3] > num2)))
			{
				_ptX[num3 + 1] = _ptX[num3];
				_ptY[num3 + 1] = _ptY[num3];
				num3--;
			}
			_ptX[num3 + 1] = num;
			_ptY[num3 + 1] = num2;
		}
		Span<double> span = stackalloc double[10];
		Span<double> span2 = stackalloc double[10];
		int num4 = 0;
		for (int j = 0; j < 5; j++)
		{
			while (num4 >= 2 && Cross(span[num4 - 2], span2[num4 - 2], span[num4 - 1], span2[num4 - 1], _ptX[j], _ptY[j]) <= 0.0)
			{
				num4--;
			}
			span[num4] = _ptX[j];
			span2[num4] = _ptY[j];
			num4++;
		}
		int num5 = 3;
		int num6 = num4 + 1;
		while (num5 >= 0)
		{
			while (num4 >= num6 && Cross(span[num4 - 2], span2[num4 - 2], span[num4 - 1], span2[num4 - 1], _ptX[num5], _ptY[num5]) <= 0.0)
			{
				num4--;
			}
			span[num4] = _ptX[num5];
			span2[num4] = _ptY[num5];
			num4++;
			num5--;
		}
		num4--;
		_hullCount = Math.Min(num4, _hullX.Length);
		for (int k = 0; k < _hullCount; k++)
		{
			_hullX[k] = span[k];
			_hullY[k] = span2[k];
		}
	}

	private static double Cross(double ox, double oy, double ax, double ay, double bx, double by)
	{
		return (ax - ox) * (by - oy) - (ay - oy) * (bx - ox);
	}

	private void WriteMatrices(Vec3d cam)
	{
		_hullCount = 0;
		double num = Xx * cam.X + Xz * cam.Z;
		double num2 = Yx * cam.X + Yy * cam.Y + Yz * cam.Z;
		double num3 = Zx * cam.X + Zy * cam.Y + Zz * cam.Z;
		WriteView(View, 0.0, 0.0, 0.0);
		WriteView(ViewAbs, 0.0 - num, 0.0 - num2, 0.0 - num3);
		Mat4d.Ortho(Proj, _left, _right, _bottom, _top, 0.0 - _zTop, 0.0 - _zBottom);
		Mat4d.Ortho(ProjCull, _left, _right, _bottom, _top, 0.0 - _zCullTop, 0.0 - _zBottom);
		Mat4d.Mul(_mvp, Proj, View);
		Mat4d.Mul(_shadowSpace, Offset, _mvp);
		for (int i = 0; i < 16; i++)
		{
			Mvp[i] = (float)_mvp[i];
			ToShadowSpace[i] = (float)_shadowSpace[i];
		}
	}

	internal void ResetAnchor()
	{
		_anchorValid = false;
	}

	private void WriteView(double[] m, double tx, double ty, double tz)
	{
		m[0] = Xx;
		m[1] = Yx;
		m[2] = Zx;
		m[3] = 0.0;
		m[4] = 0.0;
		m[5] = Yy;
		m[6] = Zy;
		m[7] = 0.0;
		m[8] = Xz;
		m[9] = Yz;
		m[10] = Zz;
		m[11] = 0.0;
		m[12] = tx;
		m[13] = ty;
		m[14] = tz;
		m[15] = 1.0;
	}

	private static double[] CreateOffset()
	{
		double[] array = Mat4d.Create();
		Mat4d.Translate(array, array, new double[3] { 0.5, 0.5, 0.5 });
		Mat4d.Scale(array, array, new double[3] { 0.5, 0.5, 0.5 });
		return array;
	}
}
