using System;
using Vintagestory.API.Common;

namespace SheyderMod.Features.BlockLight.Rays;

internal static class ChunkCursor
{
	[ThreadStatic]
	private static int lastX;

	[ThreadStatic]
	private static int lastY;

	[ThreadStatic]
	private static int lastZ;

	[ThreadStatic]
	private static IWorldChunk? lastChunk;

	[ThreadStatic]
	private static bool valid;

	[ThreadStatic]
	private static int lastMapX;

	[ThreadStatic]
	private static int lastMapZ;

	[ThreadStatic]
	private static IMapChunk? lastMapChunk;

	[ThreadStatic]
	private static bool mapValid;

	internal static IWorldChunk? Get(in LightContext ctx, int chunkX, int chunkY, int chunkZ)
	{
		if (valid && chunkX == lastX && chunkY == lastY && chunkZ == lastZ)
		{
			return lastChunk;
		}
		IWorldChunk unpackedChunkFast = ctx.Provider.GetUnpackedChunkFast(chunkX, chunkY, chunkZ, notRecentlyAccessed: true);
		lastX = chunkX;
		lastY = chunkY;
		lastZ = chunkZ;
		lastChunk = unpackedChunkFast;
		valid = true;
		return unpackedChunkFast;
	}

	internal static IMapChunk? GetMap(in LightContext ctx, int mapChunkX, int mapChunkZ)
	{
		if (mapValid && mapChunkX == lastMapX && mapChunkZ == lastMapZ)
		{
			return lastMapChunk;
		}
		IMapChunk mapChunk = ctx.BlockAccess.GetMapChunk(mapChunkX, mapChunkZ);
		lastMapX = mapChunkX;
		lastMapZ = mapChunkZ;
		lastMapChunk = mapChunk;
		mapValid = true;
		return mapChunk;
	}

	internal static void Reset()
	{
		valid = false;
		lastChunk = null;
		mapValid = false;
		lastMapChunk = null;
	}
}
