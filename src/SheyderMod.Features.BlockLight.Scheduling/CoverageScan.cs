using System.Collections.Generic;
using SheyderMod.Core.Utils;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight.Scheduling;

internal static class CoverageScan
{
	internal readonly struct ColumnDecoder
	{
		private readonly int _mulX;

		private readonly int _mulZ;

		private ColumnDecoder(int mulX, int mulZ)
		{
			_mulX = mulX;
			_mulZ = mulZ;
		}

		internal static bool TryCreate(ClientWorldMap worldMap, out ColumnDecoder decoder)
		{
			decoder = new ColumnDecoder(worldMap.index3dMulX, worldMap.index3dMulZ);
			if (worldMap.index3dMulX > 0)
			{
				return worldMap.index3dMulZ > 0;
			}
			return false;
		}

		internal bool IsOutside(long chunkIndex, int playerChunkX, int playerChunkZ, long releaseSq)
		{
			long num = chunkIndex % _mulX - playerChunkX;
			long num2 = chunkIndex / _mulX % _mulZ - playerChunkZ;
			return num * num + num2 * num2 > releaseSq;
		}
	}

	internal static int RangeInChunks(int rangeBlocks)
	{
		int num = 32;
		return (rangeBlocks + num - 1) / num;
	}

	internal static long ReleaseRadiusSquared(int rangeBlocks, int marginChunks)
	{
		long num = RangeInChunks(rangeBlocks) + marginChunks;
		return num * num;
	}

	internal static bool TryGetPlayerColumn(IWorldAccessor world, out int chunkX, out int chunkZ)
	{
		if (world is IClientWorldAccessor { Player: var player })
		{
			EntityPlayer entityPlayer = player?.Entity;
			if (entityPlayer != null)
			{
				int num = 32;
				chunkX = (int)entityPlayer.Pos.X / num;
				chunkZ = (int)entityPlayer.Pos.Z / num;
				return true;
			}
		}
		chunkX = 0;
		chunkZ = 0;
		return false;
	}

	internal static long DistanceSquared(int chunkX, int chunkZ, int playerChunkX, int playerChunkZ)
	{
		long num = chunkX - playerChunkX;
		long num2 = chunkZ - playerChunkZ;
		return num * num + num2 * num2;
	}

	internal static void Gather(IWorldAccessor world, int playerChunkX, int playerChunkZ, int rangeChunks, List<ColumnInRange> into)
	{
		into.Clear();
		long num = (long)rangeChunks * (long)rangeChunks;
		int num2 = world.BlockAccessor.MapSizeX / 32;
		if (num2 <= 0)
		{
			return;
		}
		long[] array = LoadedColumns.Read(world);
		foreach (long num3 in array)
		{
			int chunkX = (int)(num3 % num2);
			int chunkZ = (int)(num3 / num2);
			long num4 = DistanceSquared(chunkX, chunkZ, playerChunkX, playerChunkZ);
			if (num4 <= num)
			{
				into.Add(new ColumnInRange(num4, chunkX, chunkZ));
			}
		}
		into.Sort((ColumnInRange a, ColumnInRange b) => a.DistanceSq.CompareTo(b.DistanceSq));
	}
}
