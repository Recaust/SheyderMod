namespace SheyderMod.Features.DynamicShadows;

internal static class CellKey
{
	internal static long Pack(int x, int y, int z)
	{
		return ((long)(x & 0x1FFFFF) << 42) | ((long)(z & 0x1FFFFF) << 21) | (y & 0x1FFFFF);
	}

	internal static void Unpack(long key, out int x, out int y, out int z)
	{
		x = (int)(key << 1 >> 43);
		z = (int)(key << 22 >> 43);
		y = (int)(key << 43 >> 43);
	}
}
