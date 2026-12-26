using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight.Smooth;

internal static class SmoothLight
{
	private const int ExtSize = 34;

	private static readonly int[] _cornerTaps = BuildCornerTaps();

	private static ReadOnlySpan<int> Reciprocal => new int[5] { 0, 65536, 32768, 21846, 16384 };

	private static int[] BuildCornerTaps()
	{
		int[][] array = new int[4][]
		{
			new int[3] { 0, 2, 4 },
			new int[3] { 0, 3, 5 },
			new int[3] { 1, 2, 6 },
			new int[3] { 1, 3, 7 }
		};
		int[] array2 = new int[72];
		int num = 0;
		for (int i = 0; i < 6; i++)
		{
			Vec3iAndFacingFlags[] array3 = CubeFaceVertices.blockFaceVerticesCentered[i];
			for (int j = 0; j < 4; j++)
			{
				int[] array4 = array[j];
				for (int k = 0; k < 3; k++)
				{
					array2[num++] = array3[array4[k]].extIndexOffset;
				}
			}
		}
		return array2;
	}

	internal static long Face(int[] rgbs, Block[] blocks, int extIndex, int side, int faceLight, int[] corners)
	{
		int num = (faceLight >> 24) & 0xFF;
		int num2 = (faceLight >> 16) & 0xFF;
		int num3 = (faceLight >> 8) & 0xFF;
		int num4 = faceLight & 0xFF;
		long num5 = 0L;
		int i = side * 12;
		for (int j = 0; j < 4; j++)
		{
			int num6 = num;
			int num7 = num2;
			int num8 = num3;
			int num9 = num4;
			int num10 = 1;
			for (int num11 = i + 3; i < num11; i++)
			{
				int num12 = extIndex + _cornerTaps[i];
				Block obj = blocks[num12];
				if (obj == null || !obj.AllSidesOpaque)
				{
					int num13 = rgbs[num12];
					num6 += (num13 >> 24) & 0xFF;
					num7 += (num13 >> 16) & 0xFF;
					num8 += (num13 >> 8) & 0xFF;
					num9 += num13 & 0xFF;
					num10++;
				}
			}
			int num14 = faceLight;
			if (num10 > 1)
			{
				int num15 = Reciprocal[num10];
				num14 = (num6 * num15 >> 16 << 24) | (num7 * num15 >> 16 << 16) | (num8 * num15 >> 16 << 8) | (num9 * num15 >> 16);
			}
			corners[j] = num14;
			num5 += num14;
		}
		return num5;
	}

	internal static bool TryPosition(int[] rgbs, Block[] blocks, int extIndex, float localX, float localY, float localZ, out int light)
	{
		float num = localX - 0.5f;
		float num2 = localY - 0.5f;
		float num3 = localZ - 0.5f;
		int num4 = (int)MathF.Floor(num);
		int num5 = (int)MathF.Floor(num2);
		int num6 = (int)MathF.Floor(num3);
		float num7 = num - (float)num4;
		float num8 = num2 - (float)num5;
		float num9 = num3 - (float)num6;
		float num10 = 1f - num7;
		float num11 = 1f - num8;
		float num12 = 1f - num9;
		int num13 = Math.Clamp(extIndex % 34 + num4, 0, 32);
		int num14 = Math.Clamp(extIndex / 34 % 34 + num6, 0, 32);
		int num15 = Math.Clamp(extIndex / 1156 + num5, 0, 32);
		float num16 = 0f;
		float num17 = 0f;
		float num18 = 0f;
		float num19 = 0f;
		float num20 = 0f;
		for (int i = 0; i < 8; i++)
		{
			int num21 = i & 1;
			int num22 = (i >> 1) & 1;
			int num23 = (i >> 2) & 1;
			float num24 = ((num21 == 0) ? num10 : num7) * ((num22 == 0) ? num11 : num8) * ((num23 == 0) ? num12 : num9);
			if (!(num24 <= 0f))
			{
				int num25 = ((num15 + num22) * 34 + num14 + num23) * 34 + num13 + num21;
				Block obj = blocks[num25];
				if (obj == null || !obj.AllSidesOpaque)
				{
					int num26 = rgbs[num25];
					num16 += (float)((num26 >> 24) & 0xFF) * num24;
					num17 += (float)((num26 >> 16) & 0xFF) * num24;
					num18 += (float)((num26 >> 8) & 0xFF) * num24;
					num19 += (float)(num26 & 0xFF) * num24;
					num20 += num24;
				}
			}
		}
		if (num20 <= 0f)
		{
			light = 0;
			return false;
		}
		float num27 = 1f / num20;
		light = ((int)(num16 * num27 + 0.5f) << 24) | ((int)(num17 * num27 + 0.5f) << 16) | ((int)(num18 * num27 + 0.5f) << 8) | (int)(num19 * num27 + 0.5f);
		return true;
	}
}
