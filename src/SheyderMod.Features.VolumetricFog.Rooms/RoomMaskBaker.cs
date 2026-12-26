using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using SheyderMod.Features.DynamicShadows;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.VolumetricFog.Rooms;

internal sealed class RoomMaskBaker : IDisposable
{
	internal sealed class World(int generation, ClientWorldMap map, IList<Block> blocks)
	{
		internal readonly int Generation = generation;

		internal readonly ClientWorldMap Map = map;

		internal readonly IList<Block> Blocks = blocks;
	}

	internal sealed class Window(int x0, int y0, int z0)
	{
		internal readonly int X0 = x0;

		internal readonly int Y0 = y0;

		internal readonly int Z0 = z0;

		internal bool Contains(int cx, int cy, int cz)
		{
			if ((uint)(cx - X0) < 4u && (uint)(cy - Y0) < 3u)
			{
				return (uint)(cz - Z0) < 4u;
			}
			return false;
		}

		internal bool Keeps(int cx, int cy, int cz)
		{
			if ((uint)(cx - X0 + 4) < 12u && (uint)(cy - Y0 + 2) < 7u)
			{
				return (uint)(cz - Z0 + 4) < 12u;
			}
			return false;
		}
	}

	internal sealed class Mask(byte[] data, ulong hash, int minX, int minY, int minZ, int maxX, int maxY, int maxZ)
	{
		internal readonly byte[] Data = data;

		internal readonly ulong Hash = hash;

		internal readonly int MinX = minX;

		internal readonly int MinY = minY;

		internal readonly int MinZ = minZ;

		internal readonly int MaxX = maxX;

		internal readonly int MaxY = maxY;

		internal readonly int MaxZ = maxZ;
	}

	internal sealed class Result
	{
		internal long Key;

		internal int ChunkX;

		internal int ChunkY;

		internal int ChunkZ;

		internal int Generation;

		internal Mask? Mask;
	}

	private enum ChangeKind : byte
	{
		Block,
		ChunkMarked,
		ChunkLoaded
	}

	private readonly struct Change(ChangeKind kind, int x, int y, int z, int oldId)
	{
		internal readonly ChangeKind Kind = kind;

		internal readonly int X = x;

		internal readonly int Y = y;

		internal readonly int Z = z;

		internal readonly int OldId = oldId;
	}

	internal const int ChunkSize = 32;

	internal const int ChunksX = 4;

	internal const int ChunksY = 3;

	internal const int ChunksZ = 4;

	internal const int ChunkTexels = 32768;

	internal const int EnclosureReach = 12;

	internal const int RoofReach = 32;

	private static readonly bool GlassIsRoof = true;

	private const int RegionXZ = 56;

	private const int RegionY = 32;

	private const int RegionCells = 100352;

	private const int ReadX = 3;

	private const int ReadY = 2;

	private const int ReadZ = 3;

	private const int CacheMarginXZ = 4;

	private const int CacheMarginY = 2;

	private const int MaxQueuedChanges = 8192;

	private static readonly long PairTicks = Stopwatch.Frequency / 2;

	private const int MaxRetries = 3;

	private const byte Open = 0;

	private const byte Solid = 1;

	private const byte Roof = 2;

	private const byte CellOutdoor = 0;

	private const byte CellCovered = 1;

	private const byte CellSolid = 2;

	private const int NoRoof = 1073741823;

	private static readonly byte[] Ramp = new byte[9] { 0, 0, 0, 0, 0, 0, 128, 255, 255 };

	private static readonly int[] Directions = new int[8] { 1, -1, 1792, -1792, 1793, -1791, 1791, -1793 };

	private volatile World? _world;

	private volatile Window? _window;

	private readonly ConcurrentQueue<(long Key, int Generation)> _requests = new ConcurrentQueue<(long, int)>();

	private readonly ConcurrentQueue<Change> _changes = new ConcurrentQueue<Change>();

	private int _queuedChanges;

	private int _changeOverflow;

	private int _signal;

	internal readonly ConcurrentQueue<Result> Results = new ConcurrentQueue<Result>();

	private Thread? _thread;

	private readonly AutoResetEvent _wake = new AutoResetEvent(initialState: false);

	private volatile bool _stop;

	private long _statBakes;

	private long _statRooms;

	private long _statErrors;

	private long _statTicks;

	private long _statMaxTicks;

	private volatile string? _firstError;

	private readonly Dictionary<long, Mask?> _cache = new Dictionary<long, Mask>();

	private readonly HashSet<long> _dirty = new HashSet<long>();

	private readonly Dictionary<long, int> _failures = new Dictionary<long, int>();

	private readonly Dictionary<long, (int Count, long Time)> _pairs = new Dictionary<long, (int, long)>();

	private readonly List<long> _scratchKeys = new List<long>();

	private World? _classWorld;

	private byte[] _classes = Array.Empty<byte>();

	private byte[] _cell = Array.Empty<byte>();

	private readonly IChunkBlocks?[] _read = new IChunkBlocks[18];

	private int _readX0;

	private int _readY0;

	private int _readZ0;

	private int _bx;

	private int _by;

	private int _bz;

	private int _minX;

	private int _minY;

	private int _minZ;

	private int _maxX;

	private int _maxY;

	private int _maxZ;

	private int _gen = int.MinValue;

	private int _drains;

	internal void Publish(World? world)
	{
		_world = world;
		if (world != null && _thread == null)
		{
			_thread = new Thread(Run)
			{
				IsBackground = true,
				Priority = ThreadPriority.BelowNormal,
				Name = "SheyderMod room mask"
			};
			_thread.Start();
		}
		_wake.Set();
	}

	internal void MoveWindow(Window window)
	{
		_window = window;
		Interlocked.Exchange(ref _signal, 1);
	}

	internal void Request(long key, int generation)
	{
		_requests.Enqueue((key, generation));
		Interlocked.Exchange(ref _signal, 1);
	}

	internal void RecordBlock(int x, int y, int z, int oldId)
	{
		Record(new Change(ChangeKind.Block, x, y, z, oldId));
	}

	internal void RecordChunk(int cx, int cy, int cz, bool loaded)
	{
		Record(new Change((!loaded) ? ChangeKind.ChunkMarked : ChangeKind.ChunkLoaded, cx, cy, cz, -1));
	}

	private void Record(Change change)
	{
		if (_world != null)
		{
			if (Interlocked.Increment(ref _queuedChanges) > 8192)
			{
				Interlocked.Decrement(ref _queuedChanges);
				Interlocked.Exchange(ref _changeOverflow, 1);
			}
			else
			{
				_changes.Enqueue(change);
			}
			Interlocked.Exchange(ref _signal, 1);
		}
	}

	internal void Wake()
	{
		if (Interlocked.Exchange(ref _signal, 0) != 0)
		{
			_wake.Set();
		}
	}

	internal (long Bakes, long Rooms, long Errors, double Ms, double MaxMs) TakeStats()
	{
		long item = Interlocked.Exchange(ref _statBakes, 0L);
		long item2 = Interlocked.Exchange(ref _statRooms, 0L);
		long item3 = Interlocked.Exchange(ref _statErrors, 0L);
		long num = Interlocked.Exchange(ref _statTicks, 0L);
		long num2 = Interlocked.Exchange(ref _statMaxTicks, 0L);
		double num3 = 1000.0 / (double)Stopwatch.Frequency;
		return (Bakes: item, Rooms: item2, Errors: item3, Ms: (double)num * num3, MaxMs: (double)num2 * num3);
	}

	internal string? TakeFirstError()
	{
		string firstError = _firstError;
		if (string.IsNullOrEmpty(firstError))
		{
			return null;
		}
		_firstError = "";
		return firstError;
	}

	public void Dispose()
	{
		_stop = true;
		_world = null;
		_wake.Set();
		if (_thread == null || _thread.Join(2000))
		{
			_wake.Dispose();
		}
		_thread = null;
	}

	private void Run()
	{
		while (!_stop)
		{
			try
			{
				_wake.WaitOne();
				if (_stop)
				{
					break;
				}
				World world = _world;
				if (world == null)
				{
					Forget();
					continue;
				}
				if (world.Generation != _gen)
				{
					Forget();
					_gen = world.Generation;
				}
				EnsureScratch();
				EnsureClasses(world);
				Drain(world);
				long key;
				while (!_stop && _world == world && TakeNearest(out key))
				{
					Bake(world, key);
					Drain(world);
				}
			}
			catch (Exception e)
			{
				if (_stop)
				{
					break;
				}
				NoteError(e);
			}
		}
	}

	private void EnsureScratch()
	{
		if (_cell.Length != 100352)
		{
			_cell = new byte[100352];
		}
	}

	private void Forget()
	{
		_cache.Clear();
		_dirty.Clear();
		_failures.Clear();
		_pairs.Clear();
		_changes.Clear();
		Interlocked.Exchange(ref _queuedChanges, 0);
		Interlocked.Exchange(ref _changeOverflow, 0);
		_classWorld = null;
	}

	private void NoteError(Exception e)
	{
		Interlocked.Increment(ref _statErrors);
		if (_firstError == null)
		{
			_firstError = e.GetType().Name + ": " + e.Message;
		}
	}

	private void Drain(World world)
	{
		(long, int) result;
		while (_requests.TryDequeue(out result))
		{
			if (result.Item2 == world.Generation)
			{
				if (_cache.TryGetValue(result.Item1, out Mask value))
				{
					Emit(world, result.Item1, value);
				}
				else
				{
					_dirty.Add(result.Item1);
				}
			}
		}
		Window window = _window;
		if (Interlocked.Exchange(ref _changeOverflow, 0) != 0)
		{
			_changes.Clear();
			Interlocked.Exchange(ref _queuedChanges, 0);
			_cache.Clear();
			_pairs.Clear();
			if (window != null)
			{
				MarkWindow(window);
			}
		}
		long timestamp = Stopwatch.GetTimestamp();
		Change result2;
		while (_changes.TryDequeue(out result2))
		{
			Interlocked.Decrement(ref _queuedChanges);
			switch (result2.Kind)
			{
			case ChangeKind.Block:
			{
				long key2 = CellKey.Pack(result2.X >> 5, result2.Y >> 5, result2.Z >> 5);
				_pairs.TryGetValue(key2, out (int, long) value3);
				_pairs[key2] = (value3.Item1 + 1, timestamp);
				if (ClassChanged(world, in result2))
				{
					Invalidate(window, result2.X, result2.Y, result2.Z, result2.X, result2.Y, result2.Z);
				}
				break;
			}
			case ChangeKind.ChunkMarked:
			{
				long key = CellKey.Pack(result2.X, result2.Y, result2.Z);
				if (_pairs.TryGetValue(key, out (int, long) value2) && timestamp - value2.Item2 < PairTicks)
				{
					if (value2.Item1 > 1)
					{
						_pairs[key] = (value2.Item1 - 1, value2.Item2);
					}
					else
					{
						_pairs.Remove(key);
					}
				}
				else
				{
					InvalidateChunk(window, result2.X, result2.Y, result2.Z);
				}
				break;
			}
			default:
				InvalidateChunk(window, result2.X, result2.Y, result2.Z);
				break;
			}
		}
		if (_pairs.Count > 0)
		{
			_scratchKeys.Clear();
			foreach (KeyValuePair<long, (int, long)> pair in _pairs)
			{
				if (timestamp - pair.Value.Item2 >= PairTicks)
				{
					_scratchKeys.Add(pair.Key);
				}
			}
			foreach (long scratchKey in _scratchKeys)
			{
				_pairs.Remove(scratchKey);
			}
		}
		if (window != null && ++_drains % 64 == 0)
		{
			Evict(window);
		}
	}

	private bool ClassChanged(World world, in Change c)
	{
		if (c.OldId < 0)
		{
			return true;
		}
		try
		{
			int chunkX = c.X >> 5;
			int chunkY = c.Y >> 5;
			int chunkZ = c.Z >> 5;
			IWorldChunk worldChunk = (world.Map.IsValidChunkPos(chunkX, chunkY, chunkZ) ? world.Map.GetChunk(chunkX, chunkY, chunkZ) : null);
			if (worldChunk == null || worldChunk.Disposed)
			{
				return true;
			}
			int id = 0;
			if (!worldChunk.Empty)
			{
				worldChunk.Unpack_ReadOnly();
				id = worldChunk.Data.GetBlockId(((c.Y & 0x1F) * 32 + (c.Z & 0x1F)) * 32 + (c.X & 0x1F), 0);
			}
			return ClassOf(c.OldId) != ClassOf(id);
		}
		catch (Exception)
		{
			return true;
		}
	}

	private byte ClassOf(int id)
	{
		if ((uint)id >= (uint)_classes.Length)
		{
			return 0;
		}
		return _classes[id];
	}

	private void Invalidate(Window? window, int x0, int y0, int z0, int x1, int y1, int z1)
	{
		int num = x0 - 12 >> 5;
		int num2 = x1 + 12 >> 5;
		int num3 = y0 - 32 >> 5;
		int num4 = y1 >> 5;
		int num5 = z0 - 12 >> 5;
		int num6 = z1 + 12 >> 5;
		for (int i = num5; i <= num6; i++)
		{
			for (int j = num3; j <= num4; j++)
			{
				for (int k = num; k <= num2; k++)
				{
					long num7 = CellKey.Pack(k, j, i);
					_cache.Remove(num7);
					if (window != null && window.Contains(k, j, i))
					{
						_dirty.Add(num7);
					}
				}
			}
		}
	}

	private void InvalidateChunk(Window? window, int cx, int cy, int cz)
	{
		int num = cx * 32;
		int num2 = cy * 32;
		int num3 = cz * 32;
		Invalidate(window, num, num2, num3, num + 32 - 1, num2 + 32 - 1, num3 + 32 - 1);
	}

	private void MarkWindow(Window window)
	{
		for (int i = 0; i < 4; i++)
		{
			for (int j = 0; j < 3; j++)
			{
				for (int k = 0; k < 4; k++)
				{
					_dirty.Add(CellKey.Pack(window.X0 + k, window.Y0 + j, window.Z0 + i));
				}
			}
		}
	}

	private void Evict(Window window)
	{
		_scratchKeys.Clear();
		foreach (long key in _cache.Keys)
		{
			CellKey.Unpack(key, out var x, out var y, out var z);
			if (!window.Keeps(x, y, z))
			{
				_scratchKeys.Add(key);
			}
		}
		foreach (long scratchKey in _scratchKeys)
		{
			_cache.Remove(scratchKey);
		}
		_scratchKeys.Clear();
		foreach (long key2 in _failures.Keys)
		{
			CellKey.Unpack(key2, out var x2, out var y2, out var z2);
			if (!window.Contains(x2, y2, z2))
			{
				_scratchKeys.Add(key2);
			}
		}
		foreach (long scratchKey2 in _scratchKeys)
		{
			_failures.Remove(scratchKey2);
		}
	}

	private bool TakeNearest(out long key)
	{
		key = 0L;
		Window window = _window;
		if (window == null || _dirty.Count == 0)
		{
			return false;
		}
		int num = 2 * window.X0 + 4;
		int num2 = 2 * window.Y0 + 3;
		int num3 = 2 * window.Z0 + 4;
		long num4 = 0L;
		int num5 = int.MaxValue;
		_scratchKeys.Clear();
		foreach (long item in _dirty)
		{
			CellKey.Unpack(item, out var x, out var y, out var z);
			if (!window.Contains(x, y, z))
			{
				_scratchKeys.Add(item);
				continue;
			}
			int num6 = Math.Abs(2 * x + 1 - num) + Math.Abs(2 * y + 1 - num2) + Math.Abs(2 * z + 1 - num3);
			if (num6 < num5)
			{
				num5 = num6;
				num4 = item;
			}
		}
		foreach (long scratchKey in _scratchKeys)
		{
			_dirty.Remove(scratchKey);
		}
		if (num5 == int.MaxValue)
		{
			return false;
		}
		_dirty.Remove(num4);
		key = num4;
		return true;
	}

	private void Emit(World world, long key, Mask? mask)
	{
		CellKey.Unpack(key, out var x, out var y, out var z);
		Results.Enqueue(new Result
		{
			Key = key,
			ChunkX = x,
			ChunkY = y,
			ChunkZ = z,
			Generation = world.Generation,
			Mask = mask
		});
	}

	private void EnsureClasses(World world)
	{
		IList<Block> blocks = world.Blocks;
		if (_classWorld != world || _classes.Length != blocks.Count)
		{
			byte[] array = new byte[blocks.Count];
			for (int i = 1; i < array.Length; i++)
			{
				array[i] = ClassOf(blocks[i]);
			}
			_classes = array;
			_classWorld = world;
			_cache.Clear();
		}
	}

	private static byte ClassOf(Block? block)
	{
		if (block == null || block.Id == 0 || block.IsLiquid())
		{
			return 0;
		}
		EnumBlockMaterial blockMaterial = block.BlockMaterial;
		if (blockMaterial == EnumBlockMaterial.Air || blockMaterial == EnumBlockMaterial.Leaves || blockMaterial == EnumBlockMaterial.Fire)
		{
			return 0;
		}
		Cuboidf[] collisionBoxes = block.CollisionBoxes;
		if (collisionBoxes == null || collisionBoxes.Length == 0)
		{
			return 0;
		}
		if (block.BlockMaterial == EnumBlockMaterial.Glass && !GlassIsRoof)
		{
			return 1;
		}
		AssetLocation code = block.Code;
		if ((object)code != null && code.Path.Contains("-grown", StringComparison.Ordinal))
		{
			return 1;
		}
		return 3;
	}

	private void Bake(World world, long key)
	{
		long timestamp = Stopwatch.GetTimestamp();
		try
		{
			CellKey.Unpack(key, out var x, out var y, out var z);
			Mask mask = null;
			if (world.Map.IsValidChunkPos(x, y, z))
			{
				PrepareRegion(world, x, y, z);
				mask = BakeMask(x, y, z);
			}
			_cache[key] = mask;
			_failures.Remove(key);
			if (mask != null)
			{
				Interlocked.Increment(ref _statRooms);
			}
			Emit(world, key, mask);
		}
		catch (Exception e)
		{
			NoteError(e);
			Retry(key);
		}
		finally
		{
			Array.Clear(_read);
			long num = Stopwatch.GetTimestamp() - timestamp;
			Interlocked.Increment(ref _statBakes);
			Interlocked.Add(ref _statTicks, num);
			long num2;
			while (num > (num2 = Interlocked.Read(in _statMaxTicks)) && Interlocked.CompareExchange(ref _statMaxTicks, num, num2) != num2)
			{
			}
		}
	}

	private void Retry(long key)
	{
		_failures.TryGetValue(key, out var value);
		if (value + 1 >= 3)
		{
			_failures.Remove(key);
			return;
		}
		_failures[key] = value + 1;
		_dirty.Add(key);
	}

	private void PrepareRegion(World world, int cx, int cy, int cz)
	{
		_readX0 = cx - 1;
		_readY0 = cy;
		_readZ0 = cz - 1;
		for (int i = 0; i < 3; i++)
		{
			for (int j = 0; j < 2; j++)
			{
				for (int k = 0; k < 3; k++)
				{
					int chunkX = _readX0 + k;
					int chunkY = _readY0 + j;
					int chunkZ = _readZ0 + i;
					IWorldChunk worldChunk = (world.Map.IsValidChunkPos(chunkX, chunkY, chunkZ) ? world.Map.GetChunk(chunkX, chunkY, chunkZ) : null);
					IChunkBlocks chunkBlocks = null;
					if (worldChunk != null && !worldChunk.Disposed && !worldChunk.Empty)
					{
						worldChunk.Unpack_ReadOnly();
						chunkBlocks = worldChunk.Data;
					}
					_read[ReadIndex(k, j, i)] = chunkBlocks;
				}
			}
		}
	}

	private static int ReadIndex(int dx, int dy, int dz)
	{
		return dx + 3 * (dy + 2 * dz);
	}

	private Mask? BakeMask(int cx, int cy, int cz)
	{
		if (_read[ReadIndex(1, 0, 1)] == null && _read[ReadIndex(1, 1, 1)] == null)
		{
			return null;
		}
		_bx = cx * 32 - 12;
		_by = cy * 32;
		_bz = cz * 32 - 12;
		_minX = (_minY = (_minZ = int.MaxValue));
		_maxX = (_maxY = (_maxZ = -1));
		for (int i = 12; i < 44; i++)
		{
			for (int j = 12; j < 44; j++)
			{
				ClassifyColumn(j, i, 0, track: true);
			}
		}
		if (_maxX < 0)
		{
			return null;
		}
		for (int k = _minZ - 12; k <= _maxZ + 12; k++)
		{
			for (int l = _minX - 12; l <= _maxX + 12; l++)
			{
				if (l < 12 || l >= 44 || k < 12 || k >= 44)
				{
					ClassifyColumn(l, k, _minY, track: false);
				}
			}
		}
		return Write();
	}

	private void ClassifyColumn(int lx, int lz, int bottom, bool track)
	{
		byte[] classes = _classes;
		byte[] cell = _cell;
		int num = _bx + lx;
		int num2 = _bz + lz;
		int num3 = ReadIndex((num >> 5) - _readX0, 0, (num2 >> 5) - _readZ0);
		int num4 = (num2 & 0x1F) * 32 + (num & 0x1F);
		int num5 = lx + 1792 * lz;
		int num6 = 1073741823;
		int num7 = -1;
		int val = -1;
		int num8 = _by + 32 - 1 + 32;
		int num9 = _by + bottom;
		while (num8 >= num9)
		{
			IChunkBlocks chunkBlocks = _read[num3 + 3 * ((num8 >> 5) - _readY0)];
			byte b = 0;
			if (chunkBlocks != null)
			{
				int blockId = chunkBlocks.GetBlockId((num8 & 0x1F) * 32 * 32 + num4, 0);
				if ((uint)blockId < (uint)classes.Length)
				{
					b = classes[blockId];
				}
			}
			int num10 = num8 - _by;
			if (num10 < 32)
			{
				byte b2 = (((b & 1) != 0) ? ((byte)2) : ((num6 - num8 <= 32) ? ((byte)1) : ((byte)0)));
				cell[num5 + 56 * num10] = b2;
				if (b2 == 1)
				{
					if (num7 < 0)
					{
						num7 = num10;
					}
					val = num10;
				}
			}
			if ((b & 2) != 0)
			{
				num6 = num8;
			}
			num8--;
		}
		if (track && num7 >= 0)
		{
			_minX = Math.Min(_minX, lx);
			_maxX = Math.Max(_maxX, lx);
			_minZ = Math.Min(_minZ, lz);
			_maxZ = Math.Max(_maxZ, lz);
			_minY = Math.Min(_minY, val);
			_maxY = Math.Max(_maxY, num7);
		}
	}

	private Mask? Write()
	{
		byte[] array = null;
		byte[] cell = _cell;
		int num = int.MaxValue;
		int num2 = int.MaxValue;
		int num3 = int.MaxValue;
		int num4 = -1;
		int num5 = -1;
		int num6 = -1;
		for (int i = _minZ; i <= _maxZ; i++)
		{
			for (int j = _minY; j <= _maxY; j++)
			{
				int num7 = 56 * (j + 32 * i);
				int num8 = 32 * (j + 32 * (i - 12)) - 12;
				for (int k = _minX; k <= _maxX; k++)
				{
					int num9 = num7 + k;
					if (cell[num9] != 1)
					{
						continue;
					}
					byte b = Ramp[ClosedDirections(cell, num9)];
					if (b != 0)
					{
						if (array == null)
						{
							array = new byte[32768];
						}
						array[num8 + k] = b;
						num = Math.Min(num, k);
						num4 = Math.Max(num4, k);
						num2 = Math.Min(num2, j);
						num5 = Math.Max(num5, j);
						num3 = Math.Min(num3, i);
						num6 = Math.Max(num6, i);
					}
				}
			}
		}
		if (array == null)
		{
			return null;
		}
		return new Mask(array, Hash(array), num - 12, num2, num3 - 12, num4 - 12, num5, num6 - 12);
	}

	private static int ClosedDirections(byte[] cell, int c)
	{
		int num = 0;
		int num2 = 0;
		int[] directions = Directions;
		foreach (int num3 in directions)
		{
			int num4 = c;
			int j;
			for (j = 0; j < 12; j++)
			{
				num4 += num3;
				switch (cell[num4])
				{
				case 2:
					num++;
					break;
				default:
					if (++num2 == 3)
					{
						return num;
					}
					break;
				case 1:
					continue;
				}
				break;
			}
			if (j == 12)
			{
				num++;
			}
		}
		return num;
	}

	private static ulong Hash(byte[] data)
	{
		ulong num = 14695981039346656037uL;
		ReadOnlySpan<ulong> readOnlySpan = MemoryMarshal.Cast<byte, ulong>(data);
		for (int i = 0; i < readOnlySpan.Length; i++)
		{
			ulong num2 = readOnlySpan[i];
			num = (num ^ num2) * 1099511628211L;
		}
		return num;
	}
}
