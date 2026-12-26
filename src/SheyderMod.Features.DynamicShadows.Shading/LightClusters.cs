using System;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.DynamicShadows.Shading;

internal sealed class LightClusters : IDisposable
{
	private const int Dim = 24;

	private const int Cells = 13824;

	private const int GridCount = 2;

	private const int TotalCells = 27648;

	private const int MaxLights = 384;

	private const int Stride = 8;

	private const int MaxEntries = 1048576;

	private const float MinHalfExtent = 16f;

	private const float MaxHalfExtent = 128f;

	private const float MaxFarHalfExtent = 512f;

	private const double SamePositionEps = 0.001;

	private const string CellIndexSampler = "dl_cellIndex";

	private const string LightListSampler = "dl_lightList";

	private readonly uint[][] _cellData = new uint[2][]
	{
		new uint[27648],
		new uint[27648]
	};

	private readonly int[] _counts = new int[27648];

	private readonly int[] _fill = new int[27648];

	private uint[] _list = new uint[4096];

	private int _listLen;

	private bool _listChanged;

	private int _cellTex;

	private int _listTex;

	private int _listBuf;

	private int _listCap;

	private readonly Vec3f _origin = new Vec3f();

	private float _invCellSize;

	private int _dim;

	private readonly Vec3f _farOrigin = new Vec3f();

	private float _farInvCellSize;

	private int _farDim;

	private int _lastCount = -1;

	private float _lastNearHalf;

	private float _lastFarHalf;

	private double _lastNX;

	private double _lastNY;

	private double _lastNZ;

	private double _lastFX;

	private double _lastFY;

	private double _lastFZ;

	private readonly double[] _lastWorld = new double[1152];

	private readonly float[] _lastReach = new float[384];

	internal void Clear()
	{
		_dim = 0;
		_farDim = 0;
	}

	internal void Build(float[] table, int count, double playerX, double playerY, double playerZ, Vec3d camPos)
	{
		_dim = 0;
		_farDim = 0;
		if (count <= 0)
		{
			return;
		}
		count = Math.Min(count, 384);
		double num = playerX - camPos.X;
		double num2 = playerY - camPos.Y;
		double num3 = playerZ - camPos.Z;
		float num4 = 0f;
		for (int i = 0; i < count; i++)
		{
			int num5 = 8 * i;
			double num6 = (double)table[num5] - num;
			double num7 = (double)table[num5 + 1] - num2;
			double num8 = (double)table[num5 + 2] - num3;
			float num9 = (float)Math.Sqrt(num6 * num6 + num7 * num7 + num8 * num8) + table[num5 + 4];
			if (num9 > num4)
			{
				num4 = num9;
			}
		}
		float num10 = NeededHalf(num4);
		float num11 = PowerOfTwoHalf(num10, 16f, 128f);
		bool flag = num10 > num11;
		float num12 = (flag ? PowerOfTwoHalf(num10, 256f, 512f) : 0f);
		double num13 = 2.0 * (double)num11 / 24.0;
		double num14 = (flag ? (2.0 * (double)num12 / 24.0) : 1.0);
		double num15 = Snap(playerX - (double)num11, num13);
		double num16 = Snap(playerY - (double)num11, num13);
		double num17 = Snap(playerZ - (double)num11, num13);
		double num18 = 0.0;
		double num19 = 0.0;
		double num20 = 0.0;
		if (flag)
		{
			num18 = Snap(playerX - (double)num12, num14);
			num19 = Snap(playerY - (double)num12, num14);
			num20 = Snap(playerZ - (double)num12, num14);
		}
		double num21 = num15 - camPos.X;
		double num22 = num16 - camPos.Y;
		double num23 = num17 - camPos.Z;
		double num24 = num18 - camPos.X;
		double num25 = num19 - camPos.Y;
		double num26 = num20 - camPos.Z;
		_origin.Set((float)num21, (float)num22, (float)num23);
		_invCellSize = (float)(1.0 / num13);
		_farOrigin.Set((float)num24, (float)num25, (float)num26);
		_farInvCellSize = (float)(1.0 / num14);
		if (_cellTex != 0 && Unchanged(table, count, camPos, num11, num12, num15, num16, num17, num18, num19, num20))
		{
			_dim = 24;
			_farDim = (flag ? 24 : 0);
			return;
		}
		_lastCount = -1;
		Array.Clear(_counts);
		long num27 = 0L;
		for (int j = 0; j < count; j++)
		{
			num27 += MarkLight(table, j, num21, num22, num23, num13, 0, countOnly: true);
			if (flag)
			{
				num27 += MarkLight(table, j, num24, num25, num26, num14, 13824, countOnly: true);
			}
		}
		if (num27 <= 0 || num27 > 1048576)
		{
			return;
		}
		bool nearChanged = false;
		bool farChanged = false;
		uint num28 = 0u;
		for (int k = 0; k < 27648; k++)
		{
			int num29 = ((k >= 13824) ? 1 : 0);
			uint[] array = _cellData[num29];
			int num30 = 2 * (k - num29 * 13824);
			uint num31 = (uint)_counts[k];
			if (array[num30] != num28 || array[num30 + 1] != num31)
			{
				array[num30] = num28;
				array[num30 + 1] = num31;
				if (num29 == 0)
				{
					nearChanged = true;
				}
				else
				{
					farChanged = true;
				}
			}
			_fill[k] = (int)num28;
			num28 += num31;
		}
		_listChanged = num28 != (uint)_listLen;
		_listLen = (int)num28;
		if (_list.Length < _listLen)
		{
			_list = new uint[Math.Max(_listLen, _list.Length * 2)];
			_listChanged = true;
		}
		for (int l = 0; l < count; l++)
		{
			MarkLight(table, l, num21, num22, num23, num13, 0, countOnly: false);
			if (flag)
			{
				MarkLight(table, l, num24, num25, num26, num14, 13824, countOnly: false);
			}
		}
		Upload(nearChanged, farChanged);
		_dim = 24;
		_farDim = (flag ? 24 : 0);
		Remember(table, count, camPos, num11, num12, num15, num16, num17, num18, num19, num20);
	}

	private static float NeededHalf(float span)
	{
		return (span + 1f) * 24f / 22f;
	}

	private static float PowerOfTwoHalf(float need, float min, float max)
	{
		float num = min;
		while (num < need && num < max)
		{
			num *= 2f;
		}
		return Math.Min(num, max);
	}

	private static double Snap(double v, double cell)
	{
		return Math.Floor(v / cell) * cell;
	}

	private bool Unchanged(float[] table, int count, Vec3d camPos, float nearHalf, float farHalf, double nX, double nY, double nZ, double fX, double fY, double fZ)
	{
		if (count != _lastCount || nearHalf != _lastNearHalf || farHalf != _lastFarHalf)
		{
			return false;
		}
		if (nX != _lastNX || nY != _lastNY || nZ != _lastNZ)
		{
			return false;
		}
		if (fX != _lastFX || fY != _lastFY || fZ != _lastFZ)
		{
			return false;
		}
		for (int i = 0; i < count; i++)
		{
			int num = 8 * i;
			if (table[num + 4] != _lastReach[i])
			{
				return false;
			}
			if (Math.Abs((double)table[num] + camPos.X - _lastWorld[3 * i]) > 0.001)
			{
				return false;
			}
			if (Math.Abs((double)table[num + 1] + camPos.Y - _lastWorld[3 * i + 1]) > 0.001)
			{
				return false;
			}
			if (Math.Abs((double)table[num + 2] + camPos.Z - _lastWorld[3 * i + 2]) > 0.001)
			{
				return false;
			}
		}
		return true;
	}

	private void Remember(float[] table, int count, Vec3d camPos, float nearHalf, float farHalf, double nX, double nY, double nZ, double fX, double fY, double fZ)
	{
		for (int i = 0; i < count; i++)
		{
			int num = 8 * i;
			_lastReach[i] = table[num + 4];
			_lastWorld[3 * i] = (double)table[num] + camPos.X;
			_lastWorld[3 * i + 1] = (double)table[num + 1] + camPos.Y;
			_lastWorld[3 * i + 2] = (double)table[num + 2] + camPos.Z;
		}
		_lastNearHalf = nearHalf;
		_lastFarHalf = farHalf;
		_lastNX = nX;
		_lastNY = nY;
		_lastNZ = nZ;
		_lastFX = fX;
		_lastFY = fY;
		_lastFZ = fZ;
		_lastCount = count;
	}

	private int MarkLight(float[] table, int i, double oX, double oY, double oZ, double cellSizeD, int cellBase, bool countOnly)
	{
		float num = (float)cellSizeD;
		float num2 = 1f / num;
		int num3 = 8 * i;
		float num4 = (float)((double)table[num3] - oX);
		float num5 = (float)((double)table[num3 + 1] - oY);
		float num6 = (float)((double)table[num3 + 2] - oZ);
		float num7 = table[num3 + 4];
		float num8 = num7 * num7;
		int num9 = Clamp((int)MathF.Floor((num4 - num7) * num2));
		int num10 = Clamp((int)MathF.Floor((num4 + num7) * num2));
		int num11 = Clamp((int)MathF.Floor((num5 - num7) * num2));
		int num12 = Clamp((int)MathF.Floor((num5 + num7) * num2));
		int num13 = Clamp((int)MathF.Floor((num6 - num7) * num2));
		int num14 = Clamp((int)MathF.Floor((num6 + num7) * num2));
		int num15 = 0;
		for (int j = num13; j <= num14; j++)
		{
			float num16 = (float)j * num;
			float max = num16 + num;
			float num17 = num6 - Math.Clamp(num6, num16, max);
			float num18 = num17 * num17;
			for (int k = num11; k <= num12; k++)
			{
				float num19 = (float)k * num;
				float max2 = num19 + num;
				float num20 = num5 - Math.Clamp(num5, num19, max2);
				float num21 = num18 + num20 * num20;
				if (num21 > num8)
				{
					continue;
				}
				int num22 = cellBase + (j * 24 + k) * 24;
				for (int l = num9; l <= num10; l++)
				{
					float num23 = (float)l * num;
					float max3 = num23 + num;
					float num24 = num4 - Math.Clamp(num4, num23, max3);
					if (num21 + num24 * num24 > num8)
					{
						continue;
					}
					int num25 = num22 + l;
					if (countOnly)
					{
						_counts[num25]++;
					}
					else
					{
						ref uint reference = ref _list[_fill[num25]++];
						if (reference != (uint)i)
						{
							reference = (uint)i;
							_listChanged = true;
						}
					}
					num15++;
				}
			}
		}
		return num15;
	}

	internal void Push(ShaderProgram s, int firstUnit)
	{
		LightTable.BindSampler(s, "dl_cellIndex", firstUnit, TextureTarget.Texture3D, _cellTex);
		LightTable.BindSampler(s, "dl_lightList", firstUnit + 1, TextureTarget.TextureBuffer, _listTex);
		s.Uniform("dl_gridOrigin", _origin);
		s.Uniform("dl_invCellSize", _invCellSize);
		s.Uniform("dl_gridDim", _dim);
		s.Uniform("dl_farGridOrigin", _farOrigin);
		s.Uniform("dl_farInvCellSize", _farInvCellSize);
		s.Uniform("dl_farGridDim", _farDim);
	}

	private void Upload(bool nearChanged, bool farChanged)
	{
		if (_cellTex == 0)
		{
			_cellTex = GL.GenTexture();
			GL.BindTexture(TextureTarget.Texture3D, _cellTex);
			GL.TexImage3D(TextureTarget.Texture3D, 0, PixelInternalFormat.Rg32ui, 24, 24, 48, 0, PixelFormat.RgInteger, PixelType.UnsignedInt, IntPtr.Zero);
			GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureMinFilter, 9728);
			GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureMagFilter, 9728);
			GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapS, 33071);
			GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapT, 33071);
			GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapR, 33071);
			nearChanged = (farChanged = true);
		}
		if (nearChanged | farChanged)
		{
			GL.BindTexture(TextureTarget.Texture3D, _cellTex);
			if (nearChanged)
			{
				GL.TexSubImage3D(TextureTarget.Texture3D, 0, 0, 0, 0, 24, 24, 24, PixelFormat.RgInteger, PixelType.UnsignedInt, _cellData[0]);
			}
			if (farChanged)
			{
				GL.TexSubImage3D(TextureTarget.Texture3D, 0, 0, 0, 24, 24, 24, 24, PixelFormat.RgInteger, PixelType.UnsignedInt, _cellData[1]);
			}
			GL.BindTexture(TextureTarget.Texture3D, 0);
		}
		if (_listBuf == 0)
		{
			_listBuf = GL.GenBuffer();
			_listTex = GL.GenTexture();
		}
		bool flag = _listChanged;
		if (_listLen > _listCap)
		{
			_listCap = Math.Max(_listLen, (_listCap == 0) ? 16384 : (_listCap * 2));
			GL.BindBuffer(BufferTarget.TextureBuffer, _listBuf);
			GL.BufferData(BufferTarget.TextureBuffer, _listCap * 4, IntPtr.Zero, BufferUsageHint.StreamDraw);
			GL.BindTexture(TextureTarget.TextureBuffer, _listTex);
			GL.TexBuffer(TextureBufferTarget.TextureBuffer, SizedInternalFormat.R32ui, _listBuf);
			GL.BindTexture(TextureTarget.TextureBuffer, 0);
			flag = true;
		}
		if (flag)
		{
			GL.BindBuffer(BufferTarget.TextureBuffer, _listBuf);
			GL.BufferSubData(BufferTarget.TextureBuffer, IntPtr.Zero, _listLen * 4, _list);
			GL.BindBuffer(BufferTarget.TextureBuffer, 0);
		}
	}

	private static int Clamp(int c)
	{
		if (c >= 0)
		{
			if (c < 24)
			{
				return c;
			}
			return 23;
		}
		return 0;
	}

	public void Dispose()
	{
		if (_cellTex != 0)
		{
			GL.DeleteTexture(_cellTex);
			_cellTex = 0;
		}
		if (_listTex != 0)
		{
			GL.DeleteTexture(_listTex);
			_listTex = 0;
		}
		if (_listBuf != 0)
		{
			GL.DeleteBuffer(_listBuf);
			_listBuf = 0;
		}
		_listCap = 0;
		_lastCount = -1;
		Clear();
	}
}
