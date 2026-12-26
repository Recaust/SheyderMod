using System.Collections.Generic;

namespace SheyderMod.Features.DynamicShadows.Scheduling;

internal sealed class ChangePairing
{
	private readonly object _lock = new object();

	private readonly HashSet<long> _exactChunks = new HashSet<long>();

	internal void BlockChanged(int cx, int cy, int cz)
	{
		lock (_lock)
		{
			_exactChunks.Add(CellKey.Pack(cx, cy, cz));
		}
	}

	internal bool TakeChunk(int cx, int cy, int cz)
	{
		lock (_lock)
		{
			return _exactChunks.Remove(CellKey.Pack(cx, cy, cz));
		}
	}

	internal void Clear()
	{
		lock (_lock)
		{
			_exactChunks.Clear();
		}
	}
}
