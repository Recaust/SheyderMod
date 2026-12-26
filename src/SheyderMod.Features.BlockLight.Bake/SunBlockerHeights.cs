using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using SheyderMod.Features.BlockLight.Rays;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SheyderMod.Features.BlockLight.Bake;

internal sealed class SunBlockerHeights
{
	internal sealed class Entry
	{
		internal readonly short[] Heights = new short[1024];

		internal int Max = -1;
	}

	private const int ChunkSize = 32;

	private readonly ConcurrentDictionary<long, Entry> _entries = new ConcurrentDictionary<long, Entry>();

	private int _invalidations;

	[ThreadStatic]
	private static BlockPos? tmpPos;

	[ThreadStatic]
	private static List<long>? pruneBuffer;

	internal Entry? Get(in LightContext ctx, int mapChunkX, int mapChunkZ)
	{
		long key = Key(mapChunkX, mapChunkZ);
		if (_entries.TryGetValue(key, out Entry value))
		{
			return value;
		}
		IMapChunk mapChunk = ctx.BlockAccess.GetMapChunk(mapChunkX, mapChunkZ);
		if (mapChunk == null)
		{
			return null;
		}
		int num = Volatile.Read(in _invalidations);
		value = Build(in ctx, mapChunk, mapChunkX, mapChunkZ);
		if (Volatile.Read(in _invalidations) == num)
		{
			_entries[key] = value;
		}
		return value;
	}

	internal void InvalidateAt(int posX, int posZ)
	{
		Invalidate(posX / 32, posZ / 32);
	}

	internal void Invalidate(int mapChunkX, int mapChunkZ)
	{
		Interlocked.Increment(ref _invalidations);
		_entries.TryRemove(Key(mapChunkX, mapChunkZ), out Entry _);
	}

	internal void Clear()
	{
		Interlocked.Increment(ref _invalidations);
		_entries.Clear();
	}

	internal void PruneUnloaded(IBlockAccessor blockAccess)
	{
		if (_entries.IsEmpty)
		{
			return;
		}
		List<long> list = pruneBuffer ?? (pruneBuffer = new List<long>());
		list.Clear();
		foreach (long key in _entries.Keys)
		{
			if (blockAccess.GetMapChunk((int)key, (int)(key >> 32)) == null)
			{
				list.Add(key);
			}
		}
		for (int i = 0; i < list.Count; i++)
		{
			_entries.TryRemove(list[i], out Entry _);
		}
	}

	private static Entry Build(in LightContext ctx, IMapChunk mapChunk, int mapChunkX, int mapChunkZ)
	{
		Entry entry = new Entry();
		ushort[] rainHeightMap = mapChunk.RainHeightMap;
		LightBlockerKind[] blockerKinds = ctx.Profiles.BlockerKinds;
		BlockPos blockPos = tmpPos ?? (tmpPos = new BlockPos(0));
		int val = ctx.MapSizeY - 1;
		int num = -1;
		for (int i = 0; i < 32; i++)
		{
			int z = mapChunkZ * 32 + i;
			for (int j = 0; j < 32; j++)
			{
				int x = mapChunkX * 32 + j;
				int num2 = i * 32 + j;
				int num3 = -1;
				for (int num4 = Math.Min(rainHeightMap[num2], val); num4 >= 0; num4--)
				{
					IWorldChunk worldChunk = ChunkCursor.Get(in ctx, mapChunkX, num4 / 32, mapChunkZ);
					if (worldChunk == null)
					{
						num3 = num4;
						break;
					}
					int index3d = (num4 % 32 * 32 + i) * 32 + j;
					int num5 = worldChunk.Data[index3d];
					if (num5 != 0 && (worldChunk.GetLightAbsorptionAt(index3d, blockPos.Set(x, num4, z), ctx.BlockTypes) > 32 || ((uint)num5 < (uint)blockerKinds.Length && blockerKinds[num5] != LightBlockerKind.None)))
					{
						num3 = num4;
						break;
					}
				}
				entry.Heights[num2] = (short)num3;
				if (num3 > num)
				{
					num = num3;
				}
			}
		}
		entry.Max = num;
		return entry;
	}

	private static long Key(int mapChunkX, int mapChunkZ)
	{
		return ((long)mapChunkZ << 32) | (uint)mapChunkX;
	}
}
