using System.Collections.Generic;
using System.Threading;
using SheyderMod.Core;
using SheyderMod.Features.DynamicShadows.Casting;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.DynamicShadows.Scheduling;

internal sealed class GeometryChangeTracker
{
	private enum Kind : byte
	{
		Change,
		Edit
	}

	private struct Queued
	{
		internal Kind Kind;

		internal bool Precise;

		internal long Chunk;

		internal ChangeBox Box;

		internal int X;

		internal int Y;

		internal int Z;

		internal MeshDataPool? Pool;

		internal ModelDataPoolLocation? Loc;

		internal bool Added;
	}

	private sealed class Pending
	{
		internal bool Waiting;

		internal ChangeBox WaitBox;

		internal int Deadline;

		internal Source WaitSource;

		internal readonly List<Settling> Settling = new List<Settling>();

		internal int LastMark;

		internal bool Empty
		{
			get
			{
				if (!Waiting)
				{
					return Settling.Count == 0;
				}
				return false;
			}
		}

		internal void Reset()
		{
			Waiting = false;
			Settling.Clear();
			LastMark = -1;
		}
	}

	private struct Settling
	{
		internal ChangeBox Box;

		internal int Until;

		internal Source Source;
	}

	internal readonly record struct Source(bool Block, int X, int Y, int Z);

	internal struct SourceTally
	{
		internal int Marks;

		internal int Cubes;

		internal int Again;

		internal int TimedOut;
	}

	private const int BlockMargin = 2;

	private const int ChunkMargin = 1;

	private const int WaitFrames = 600;

	private const int SettleFrames = 60;

	private const int MaxQueued = 8192;

	internal static readonly Source Overflow = new Source(Block: false, int.MinValue, int.MinValue, int.MinValue);

	private readonly Dictionary<Source, SourceTally> _sources = new Dictionary<Source, SourceTally>();

	private bool _trackSources;

	private readonly Lock _lock = new Lock();

	private List<Queued> _incoming = new List<Queued>();

	private List<Queued> _processing = new List<Queued>();

	private bool _overflow;

	private readonly Dictionary<long, Pending> _pending = new Dictionary<long, Pending>();

	private readonly Stack<Pending> _pendingPool = new Stack<Pending>();

	private readonly List<long> _expired = new List<long>();

	private int _frame;

	internal int StatBlockChanges;

	internal int StatChunkChanges;

	internal int StatLanded;

	internal int StatAgain;

	internal int StatTimedOut;

	internal int StatEdits;

	internal int StatMarked;

	internal bool TrackSources
	{
		get
		{
			return _trackSources;
		}
		set
		{
			if (value && !_trackSources)
			{
				_sources.Clear();
			}
			_trackSources = value;
		}
	}

	internal Dictionary<Source, SourceTally> Sources => _sources;

	internal int PendingCount => _pending.Count;

	internal void ClearSources()
	{
		_sources.Clear();
	}

	private void Tally(in Source source, int cubes, bool again, bool timedOut)
	{
		if (_trackSources && cubes > 0)
		{
			_sources.TryGetValue(source, out var value);
			value.Marks++;
			value.Cubes += cubes;
			if (again)
			{
				value.Again++;
			}
			if (timedOut)
			{
				value.TimedOut++;
			}
			_sources[source] = value;
		}
	}

	private Pending RentPending()
	{
		Pending pending = ((_pendingPool.Count > 0) ? _pendingPool.Pop() : new Pending());
		pending.Reset();
		return pending;
	}

	private void ClearPending()
	{
		foreach (Pending value in _pending.Values)
		{
			_pendingPool.Push(value);
		}
		_pending.Clear();
	}

	internal void RecordBlock(int x, int y, int z)
	{
		long chunk = CellKey.Pack(x >> 5, y >> 5, z >> 5);
		using (_lock.EnterScope())
		{
			Queued q = new Queued
			{
				Kind = Kind.Change,
				Precise = true,
				Chunk = chunk,
				Box = ChangeBox.AroundBlock(x, y, z, 2),
				X = x,
				Y = y,
				Z = z
			};
			Enqueue(in q);
		}
	}

	internal void RecordChunk(int cx, int cy, int cz)
	{
		long chunk = CellKey.Pack(cx, cy, cz);
		using (_lock.EnterScope())
		{
			Queued q = new Queued
			{
				Kind = Kind.Change,
				Precise = false,
				Chunk = chunk,
				Box = ChangeBox.AroundChunk(cx, cy, cz, 1),
				X = cx,
				Y = cy,
				Z = cz
			};
			Enqueue(in q);
		}
	}

	internal void RecordEdit(MeshDataPool pool, ModelDataPoolLocation loc, bool added, int cx, int cy, int cz)
	{
		using (_lock.EnterScope())
		{
			Queued q = new Queued
			{
				Kind = Kind.Edit,
				Chunk = CellKey.Pack(cx, cy, cz),
				Pool = pool,
				Loc = loc,
				Added = added
			};
			Enqueue(in q);
		}
	}

	private void Enqueue(in Queued q)
	{
		if (!_overflow)
		{
			if (_incoming.Count >= 8192)
			{
				_overflow = true;
				_incoming.Clear();
			}
			else
			{
				_incoming.Add(q);
			}
		}
	}

	internal void Process(ChunkRenderer chunks, ShadowSlots slots, TerrainCaster terrain)
	{
		_frame++;
		StatBlockChanges = (StatChunkChanges = (StatLanded = (StatAgain = (StatTimedOut = (StatEdits = (StatMarked = 0))))));
		bool overflow;
		using (_lock.EnterScope())
		{
			List<Queued> processing = _processing;
			List<Queued> incoming = _incoming;
			_incoming = processing;
			_processing = incoming;
			overflow = _overflow;
			_overflow = false;
		}
		bool flag = EngineCompat.IsAvailable(ModFeature.ShadowPoolEdits);
		terrain.ResolveManagers(chunks);
		if (overflow)
		{
			_processing.Clear();
			ClearPending();
			terrain.InvalidateIndex();
			int num = slots.MarkGeometryChanged(in ChangeBox.Everything, flag ? 1 : 12);
			StatMarked += num;
			Tally(in Overflow, num, again: false, timedOut: false);
			return;
		}
		for (int i = 0; i < _processing.Count; i++)
		{
			Queued queued = _processing[i];
			if (queued.Kind == Kind.Change)
			{
				if (queued.Precise)
				{
					StatBlockChanges++;
				}
				else
				{
					StatChunkChanges++;
				}
				Source source = new Source(queued.Precise, queued.X, queued.Y, queued.Z);
				if (!flag)
				{
					int num2 = slots.MarkGeometryChanged(in queued.Box, 12);
					StatMarked += num2;
					Tally(in source, num2, again: false, timedOut: false);
					continue;
				}
				if (!_pending.TryGetValue(queued.Chunk, out Pending value))
				{
					value = RentPending();
					_pending[queued.Chunk] = value;
				}
				if (value.Waiting)
				{
					value.WaitBox = value.WaitBox.Union(in queued.Box);
					if (queued.Precise || !value.WaitSource.Block)
					{
						value.WaitSource = source;
					}
				}
				else
				{
					value.Waiting = true;
					value.WaitBox = queued.Box;
					value.WaitSource = source;
				}
				value.Deadline = _frame + 600;
			}
			else if (queued.Pool != null && queued.Loc != null && terrain.ApplyIndexEdit(queued.Pool, queued.Loc, queued.Added))
			{
				StatEdits++;
				if (_pending.TryGetValue(queued.Chunk, out Pending value2) && (value2.LastMark != _frame || value2.Waiting))
				{
					Land(value2, slots);
				}
			}
		}
		_processing.Clear();
		ExpirePending(slots);
	}

	private void Land(Pending p, ShadowSlots slots)
	{
		bool flag = false;
		ChangeBox box = default;
		Source source = default;
		if (p.Waiting)
		{
			box = p.WaitBox;
			source = p.WaitSource;
			flag = true;
		}
		for (int i = 0; i < p.Settling.Count; i++)
		{
			Settling settling = p.Settling[i];
			if (_frame < settling.Until)
			{
				box = (flag ? box.Union(in settling.Box) : settling.Box);
				if (!p.Waiting)
				{
					source = settling.Source;
				}
				flag = true;
			}
		}
		if (flag)
		{
			int num = slots.MarkGeometryChanged(in box, 1);
			StatMarked += num;
			Tally(in source, num, !p.Waiting, timedOut: false);
			if (p.Waiting)
			{
				StatLanded++;
				p.Settling.Add(new Settling
				{
					Box = p.WaitBox,
					Until = _frame + 60,
					Source = p.WaitSource
				});
				p.Waiting = false;
			}
			else
			{
				StatAgain++;
			}
			p.LastMark = _frame;
		}
	}

	private void ExpirePending(ShadowSlots slots)
	{
		foreach (KeyValuePair<long, Pending> item in _pending)
		{
			Pending value = item.Value;
			if (value.Waiting && _frame >= value.Deadline)
			{
				int num = slots.MarkGeometryChanged(in value.WaitBox, 1);
				StatMarked += num;
				Tally(in value.WaitSource, num, again: false, timedOut: true);
				StatTimedOut++;
				value.Waiting = false;
			}
			List<Settling> settling = value.Settling;
			for (int num2 = settling.Count - 1; num2 >= 0; num2--)
			{
				if (_frame >= settling[num2].Until)
				{
					settling[num2] = settling[settling.Count - 1];
					settling.RemoveAt(settling.Count - 1);
				}
			}
			if (value.Empty)
			{
				_expired.Add(item.Key);
			}
		}
		for (int i = 0; i < _expired.Count; i++)
		{
			if (_pending.Remove(_expired[i], out Pending value2))
			{
				_pendingPool.Push(value2);
			}
		}
		_expired.Clear();
	}

	internal void Clear()
	{
		using (_lock.EnterScope())
		{
			_incoming.Clear();
			_overflow = false;
		}
		ClearPending();
	}
}
