using System;
using SheyderMod.Features.BlockLight.Storage;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight.Mesh;

internal static class MeshLightOverride
{
	private const int ChunkSize = 32;

	private const int ExtSize = 34;

	private const int ExtVolume = 39304;

	[ThreadStatic]
	private static byte[]?[]? _sunNeighbourhood;

	internal static void Apply(BlockLightRuntime runtime, int[] rgbsExt, int chunkX, int chunkY, int chunkZ)
	{
		ClientWorldMap map = runtime.Map;
		LightTables tables = runtime.Tables;
		if (map == null || tables == null || rgbsExt.Length < 39304)
		{
			return;
		}
		byte[][] array = Resolve(runtime.Sun, map, chunkX, chunkY, chunkZ);
		if (array == null)
		{
			return;
		}
		for (int i = 0; i < 34; i++)
		{
			int num = i - 1;
			int num2 = ((num >> 5) + 1) * 9;
			int num3 = num & 0x1F;
			for (int j = 0; j < 34; j++)
			{
				int num4 = j - 1;
				int num5 = num2 + ((num4 >> 5) + 1) * 3;
				int num6 = num4 & 0x1F;
				int num7 = (i * 34 + j) * 34;
				int num8 = (num3 * 32 + num6) * 32;
				ApplyRun(tables, rgbsExt, array[num5], num7, num8 + 32 - 1, 1);
				ApplyRun(tables, rgbsExt, array[num5 + 1], num7 + 1, num8, 32);
				ApplyRun(tables, rgbsExt, array[num5 + 2], num7 + 32 + 1, num8, 1);
			}
		}
	}

	private static void ApplyRun(LightTables tables, int[] rgbsExt, byte[]? sunValues, int extIndex, int localIndex, int count)
	{
		if (sunValues == null)
		{
			return;
		}
		for (int i = 0; i < count; i++)
		{
			byte b = sunValues[localIndex + i];
			if (b != byte.MaxValue)
			{
				rgbsExt[extIndex + i] = (rgbsExt[extIndex + i] & 0xFFFFFF) | (tables.SunByte(b) << 24);
			}
		}
	}

	private static byte[]?[]? Resolve(SunVolume volume, ClientWorldMap worldMap, int chunkX, int chunkY, int chunkZ)
	{
		byte[][] array = _sunNeighbourhood ?? (_sunNeighbourhood = new byte[27][]);
		bool flag = false;
		for (int i = 0; i < 27; i++)
		{
			byte[] array2 = null;
			int chunkX2 = chunkX + i % 3 - 1;
			int chunkY2 = chunkY + i / 9 - 1;
			int chunkZ2 = chunkZ + i / 3 % 3 - 1;
			if (worldMap.IsValidChunkPos(chunkX2, chunkY2, chunkZ2))
			{
				array2 = volume.Get(worldMap.ChunkIndex3D(chunkX2, chunkY2, chunkZ2));
				flag |= array2 != null;
			}
			array[i] = array2;
		}
		if (!flag)
		{
			return null;
		}
		return array;
	}
}
