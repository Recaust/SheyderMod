using Vintagestory.API.MathTools;

namespace SheyderMod.Features.DynamicShadows.Casting;

internal sealed class ProjectionMask
{
	private readonly double[] _mvp = Mat4d.Create();

	private readonly double[] _plane = new double[24];

	private bool _valid;

	private readonly double[] _px = new double[5];

	private readonly double[] _py = new double[5];

	private readonly double[] _pz = new double[5];

	internal void BeginFrame(double[] projection, double[] view)
	{
		if (projection == null || view == null)
		{
			_valid = false;
			return;
		}
		Mat4d.Multiply(_mvp, projection, view);
		double[] mvp = _mvp;
		SetPlane(0, mvp[3] + mvp[0], mvp[7] + mvp[4], mvp[11] + mvp[8], mvp[15] + mvp[12]);
		SetPlane(1, mvp[3] - mvp[0], mvp[7] - mvp[4], mvp[11] - mvp[8], mvp[15] - mvp[12]);
		SetPlane(2, mvp[3] + mvp[1], mvp[7] + mvp[5], mvp[11] + mvp[9], mvp[15] + mvp[13]);
		SetPlane(3, mvp[3] - mvp[1], mvp[7] - mvp[5], mvp[11] - mvp[9], mvp[15] - mvp[13]);
		SetPlane(4, mvp[3] + mvp[2], mvp[7] + mvp[6], mvp[11] + mvp[10], mvp[15] + mvp[14]);
		SetPlane(5, mvp[3] - mvp[2], mvp[7] - mvp[6], mvp[11] - mvp[10], mvp[15] - mvp[14]);
		_valid = true;
	}

	private void SetPlane(int i, double a, double b, double c, double d)
	{
		int num = i * 4;
		_plane[num] = a;
		_plane[num + 1] = b;
		_plane[num + 2] = c;
		_plane[num + 3] = d;
	}

	internal int NeededFaces(double lx, double ly, double lz, double reach)
	{
		if (!_valid)
		{
			return 63;
		}
		_px[0] = lx;
		_py[0] = ly;
		_pz[0] = lz;
		int num = 0;
		for (int i = 0; i < 6; i++)
		{
			int num2 = i >> 1;
			double v = (((i & 1) == 0) ? reach : (0.0 - reach));
			int axis = ((num2 == 0) ? 1 : 0);
			int axis2 = ((num2 == 2) ? 1 : 2);
			for (int j = 0; j < 4; j++)
			{
				double x = 0.0;
				double y = 0.0;
				double z = 0.0;
				SetAxis(ref x, ref y, ref z, num2, v);
				SetAxis(ref x, ref y, ref z, axis, ((j & 1) == 0) ? reach : (0.0 - reach));
				SetAxis(ref x, ref y, ref z, axis2, ((j & 2) == 0) ? reach : (0.0 - reach));
				_px[1 + j] = lx + x;
				_py[1 + j] = ly + y;
				_pz[1 + j] = lz + z;
			}
			bool flag = true;
			for (int k = 0; k < 6; k++)
			{
				int num3 = k * 4;
				double num4 = _plane[num3];
				double num5 = _plane[num3 + 1];
				double num6 = _plane[num3 + 2];
				double num7 = _plane[num3 + 3];
				bool flag2 = true;
				for (int l = 0; l < 5; l++)
				{
					if (num4 * _px[l] + num5 * _py[l] + num6 * _pz[l] + num7 >= 0.0)
					{
						flag2 = false;
						break;
					}
				}
				if (flag2)
				{
					flag = false;
					break;
				}
			}
			if (flag)
			{
				num |= 1 << i;
			}
		}
		return num;
	}

	private static void SetAxis(ref double x, ref double y, ref double z, int axis, double v)
	{
		switch (axis)
		{
		case 0:
			x = v;
			break;
		case 1:
			y = v;
			break;
		default:
			z = v;
			break;
		}
	}
}
