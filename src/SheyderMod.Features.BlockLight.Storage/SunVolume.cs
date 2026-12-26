using System.Collections.Concurrent;
using System.Collections.Generic;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight.Storage;

internal sealed class SunVolume
{
	internal const byte Vanilla = byte.MaxValue;

	private readonly ConcurrentDictionary<long, byte[]> _volumes = new ConcurrentDictionary<long, byte[]>();

	internal bool IsEmpty => _volumes.IsEmpty;

	internal IEnumerable<long> LiveIndices
	{
		get
		{
			foreach (KeyValuePair<long, byte[]> volume in _volumes)
			{
				yield return volume.Key;
			}
		}
	}

	internal byte[]? Get(long chunkIndex)
	{
		if (!_volumes.TryGetValue(chunkIndex, out byte[] value))
		{
			return null;
		}
		return value;
	}

	internal void Publish(long chunkIndex, byte[] values)
	{
		_volumes[chunkIndex] = values;
	}

	internal bool Remove(long chunkIndex)
	{
		byte[] value;
		return _volumes.TryRemove(chunkIndex, out value);
	}

	internal void Clear()
	{
		_volumes.Clear();
	}

	internal long[] Snapshot()
	{
		ICollection<long> keys = _volumes.Keys;
		long[] array = new long[keys.Count];
		keys.CopyTo(array, 0);
		return array;
	}

	internal void PruneUnloaded(ClientWorldMap worldMap)
	{
		foreach (long liveIndex in LiveIndices)
		{
			if (worldMap.GetChunk(liveIndex) == null)
			{
				_volumes.TryRemove(liveIndex, out byte[] _);
			}
		}
	}
}
