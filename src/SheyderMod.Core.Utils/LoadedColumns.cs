using System;
using Vintagestory.API.Common;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Core.Utils;

internal static class LoadedColumns
{
	private const int Attempts = 3;

	internal static long[] Read(IWorldAccessor world)
	{
		if (!TryRead(world, out long[] columns))
		{
			return Array.Empty<long>();
		}
		return columns;
	}

	internal static bool TryRead(IWorldAccessor world, out long[] columns)
	{
		for (int i = 0; i < 3; i++)
		{
			try
			{
				columns = world.LoadedMapChunkIndices;
				return true;
			}
			catch (ArgumentException)
			{
			}
			catch (IndexOutOfRangeException)
			{
			}
		}
		columns = Array.Empty<long>();
		return false;
	}

	internal static bool RedrawAll(ClientMain game)
	{
		if (!TryRead(game, out long[] columns))
		{
			return false;
		}
		ClientWorldMap worldMap = game.WorldMap;
		int chunkMapSizeX = worldMap.ChunkMapSizeX;
		int chunkMapSizeY = worldMap.ChunkMapSizeY;
		long[] array = columns;
		foreach (long num in array)
		{
			int chunkX = (int)(num % chunkMapSizeX);
			int chunkZ = (int)(num / chunkMapSizeX);
			for (int j = 0; j < chunkMapSizeY; j++)
			{
				if (worldMap.GetChunk(chunkX, j, chunkZ) != null)
				{
					worldMap.SetChunkDirty(worldMap.ChunkIndex3D(chunkX, j, chunkZ));
				}
			}
		}
		return true;
	}
}
