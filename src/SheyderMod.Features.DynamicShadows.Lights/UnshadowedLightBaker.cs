using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.DynamicShadows.Lights;

internal sealed class UnshadowedLightBaker : IDisposable
{
	internal sealed class World(int generation, ClientWorldMap map, IList<Block> blocks, IBlockAccessor accessor, bool allPlacedUnshadowed)
	{
		internal readonly int Generation = generation;

		internal readonly ClientWorldMap Map = map;

		internal readonly IList<Block> Blocks = blocks;

		internal readonly IBlockAccessor Accessor = accessor;

		internal readonly byte[] HueLevels = map.hueLevels;

		internal readonly byte[] SatLevels = map.satLevels;

		internal readonly float[] LightLevels = map.BlockLightLevels;

		internal readonly bool AllPlacedUnshadowed = allPlacedUnshadowed;

		internal readonly int AirAbsorption = ((blocks.Count > 0 && blocks[0] != null) ? blocks[0].LightAbsorption : 0);
	}

	internal sealed class Window(int x0, int y0, int z0)
	{
		internal readonly int X0 = x0;

		internal readonly int Y0 = y0;

		internal readonly int Z0 = z0;

		internal bool Contains(int cx, int cy, int cz)
		{
			if ((uint)(cx - X0) < 6u && (uint)(cy - Y0) < 4u)
			{
				return (uint)(cz - Z0) < 6u;
			}
			return false;
		}

		internal bool Near(int cx, int cy, int cz)
		{
			if ((uint)(cx - X0 + 1) < 8u && (uint)(cy - Y0 + 1) < 6u)
			{
				return (uint)(cz - Z0 + 1) < 8u;
			}
			return false;
		}
	}

	internal sealed class Result
	{
		internal long Key;

		internal int ChunkX;

		internal int ChunkY;

		internal int ChunkZ;

		internal int Generation;

		internal byte[]? Data;

		internal ulong Hash;
	}

	private readonly struct Source(int x, int y, int z, int level, int hue, int sat)
	{
		internal readonly int X = x;

		internal readonly int Y = y;

		internal readonly int Z = z;

		internal readonly int Level = level;

		internal readonly ushort Colour = (ushort)(hue | (sat << 8));
	}

	internal const int ChunkSize = 32;

	internal const int ChunksX = 6;

	internal const int ChunksY = 4;

	internal const int ChunksZ = 6;

	internal const int ChunkTexels = 32768;

	private const int ChunkBytes = 131072;

	private const int Region = 96;

	private const int RegionCells = 884736;

	private const int BoxLo = 32;

	private const int BoxHi = 63;

	private const int MaxLevel = 31;

	private const int MissingAbsorption = 99;

	private const int MaxQueuedBlocks = 8192;

	private const int MaxRetries = 3;

	private volatile World? _world;

	private volatile Window? _window;

	private readonly ConcurrentQueue<(long Key, int Generation)> _requests = new ConcurrentQueue<(long, int)>();

	private readonly ConcurrentQueue<(int X, int Y, int Z)> _blocks = new ConcurrentQueue<(int, int, int)>();

	private readonly ConcurrentQueue<(int X, int Y, int Z)> _chunks = new ConcurrentQueue<(int, int, int)>();

	private int _queuedBlocks;

	private int _blockOverflow;

	internal readonly ConcurrentQueue<Result> Results = new ConcurrentQueue<Result>();

	private readonly ConcurrentBag<byte[]> _buffers = new ConcurrentBag<byte[]>();

	private Thread? _thread;

	private readonly AutoResetEvent _wake = new AutoResetEvent(initialState: false);

	private volatile bool _stop;

	private long _statBakes;

	private long _statFills;

	private long _statSeeds;

	private long _statErrors;

	private long _statTicks;

	private long _statMaxTicks;

	private volatile string? _firstError;

	private readonly Dictionary<long, Source[]> _sources = new Dictionary<long, Source[]>();

	private readonly HashSet<long> _dirty = new HashSet<long>();

	private readonly Dictionary<long, int> _failures = new Dictionary<long, int>();

	private readonly HashSet<long> _lit = new HashSet<long>();

	private readonly List<Source> _scratchSources = new List<Source>();

	private int[] _positions = new int[64];

	private int[] _stamp = Array.Empty<int>();

	private byte[] _level = Array.Empty<byte>();

	private ushort[] _colour = Array.Empty<ushort>();

	private readonly int[][] _bucket = new int[32][];

	private readonly int[] _bucketCount = new int[32];

	private int _job;

	private readonly IWorldChunk?[] _regionChunks = new IWorldChunk[27];

	private readonly bool[] _regionEmpty = new bool[27];

	private int _rx0;

	private int _ry0;

	private int _rz0;

	private int _gen = int.MinValue;

	private World? _lutWorld;

	private int[] _lut = Array.Empty<int>();

	private byte[] _unshadowedById = Array.Empty<byte>();

	private readonly BlockPos _pos = new BlockPos(0);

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
				Name = "SheyderMod unshadowed light"
			};
			_thread.Start();
		}
		_wake.Set();
	}

	internal void MoveWindow(Window window)
	{
		_window = window;
		_wake.Set();
	}

	internal void Request(long key, int generation)
	{
		_requests.Enqueue((key, generation));
		_wake.Set();
	}

	internal void RecordBlock(int x, int y, int z)
	{
		if (_world != null)
		{
			if (Interlocked.Increment(ref _queuedBlocks) > 8192)
			{
				Interlocked.Decrement(ref _queuedBlocks);
				Interlocked.Exchange(ref _blockOverflow, 1);
			}
			else
			{
				_blocks.Enqueue((x, y, z));
			}
			_wake.Set();
		}
	}

	internal void RecordChunk(int cx, int cy, int cz)
	{
		if (_world != null)
		{
			_chunks.Enqueue((cx, cy, cz));
			_wake.Set();
		}
	}

	internal void Return(Result result)
	{
		if (result.Data != null)
		{
			_buffers.Add(result.Data);
		}
		result.Data = null;
	}

	internal (long Bakes, long Fills, long Seeds, long Errors, double Ms, double MaxMs) TakeStats()
	{
		long item = Interlocked.Exchange(ref _statBakes, 0L);
		long item2 = Interlocked.Exchange(ref _statFills, 0L);
		long item3 = Interlocked.Exchange(ref _statSeeds, 0L);
		long item4 = Interlocked.Exchange(ref _statErrors, 0L);
		long num = Interlocked.Exchange(ref _statTicks, 0L);
		long num2 = Interlocked.Exchange(ref _statMaxTicks, 0L);
		double num3 = 1000.0 / (double)Stopwatch.Frequency;
		return (Bakes: item, Fills: item2, Seeds: item3, Errors: item4, Ms: (double)num * num3, MaxMs: (double)num2 * num3);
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
		if (_stamp.Length != 884736)
		{
			_stamp = new int[884736];
			_level = new byte[884736];
			_colour = new ushort[884736];
			for (int i = 0; i <= 31; i++)
			{
				_bucket[i] = new int[256];
			}
		}
	}

	private void Forget()
	{
		_sources.Clear();
		_dirty.Clear();
		_failures.Clear();
		_lit.Clear();
		_blocks.Clear();
		_chunks.Clear();
		Interlocked.Exchange(ref _queuedBlocks, 0);
		Interlocked.Exchange(ref _blockOverflow, 0);
		_lutWorld = null;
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
				_dirty.Add(result.Item1);
			}
		}
		Window window = _window;
		if (Interlocked.Exchange(ref _blockOverflow, 0) != 0)
		{
			_blocks.Clear();
			Interlocked.Exchange(ref _queuedBlocks, 0);
			_sources.Clear();
			if (window != null)
			{
				MarkWindow(window);
			}
		}
		(int, int, int) result2;
		while (_chunks.TryDequeue(out result2))
		{
			int num = result2.Item1 * 32;
			int num2 = result2.Item2 * 32;
			int num3 = result2.Item3 * 32;
			Changed(world, window, result2.Item1, result2.Item2, result2.Item3, num, num2, num3, num + 32 - 1, num2 + 32 - 1, num3 + 32 - 1, exactBlock: false);
		}
		(int, int, int) result3;
		while (_blocks.TryDequeue(out result3))
		{
			Interlocked.Decrement(ref _queuedBlocks);
			Changed(world, window, result3.Item1 >> 5, result3.Item2 >> 5, result3.Item3 >> 5, result3.Item1, result3.Item2, result3.Item3, result3.Item1, result3.Item2, result3.Item3, exactBlock: true);
		}
		if (window != null && ++_drains % 64 == 0)
		{
			Evict(window);
		}
	}

	private void Changed(World world, Window? window, int cx, int cy, int cz, int x0, int y0, int z0, int x1, int y1, int z1, bool exactBlock)
	{
		long key = CellKey.Pack(cx, cy, cz);
		_sources.Remove(key, out Source[] value);
		if (window == null || !window.Near(cx, cy, cz))
		{
			return;
		}
		try
		{
			int num = 0;
			if (value != null)
			{
				num = Math.Max(num, Reach(value, x0, y0, z0, x1, y1, z1));
			}
			if (exactBlock)
			{
				Source source = EmitterAt(world, x0, y0, z0);
				Source[] array = SourcesOf(world, cx, cy, cz);
				if (source.Level > 0 && array != null && !HasSourceAt(array, x0, y0, z0))
				{
					Dictionary<long, Source[]> sources = _sources;
					Source[] array2 = array;
					int num2 = 0;
					Source[] array3 = new Source[1 + array2.Length];
					ReadOnlySpan<Source> readOnlySpan = new ReadOnlySpan<Source>(array2);
					readOnlySpan.CopyTo(new Span<Source>(array3).Slice(num2, readOnlySpan.Length));
					num2 += readOnlySpan.Length;
					array3[num2] = source;
					sources[key] = array3;
				}
			}
			for (int i = -1; i <= 1; i++)
			{
				if (num >= 31)
				{
					break;
				}
				for (int j = -1; j <= 1; j++)
				{
					if (num >= 31)
					{
						break;
					}
					for (int k = -1; k <= 1; k++)
					{
						if (num >= 31)
						{
							break;
						}
						Source[] array4 = SourcesOf(world, cx + k, cy + j, cz + i);
						num = ((array4 == null) ? 31 : Math.Max(num, Reach(array4, x0, y0, z0, x1, y1, z1)));
					}
				}
			}
			if (num > 0)
			{
				MarkWithin(window, cx, cy, cz, x0, y0, z0, x1, y1, z1, num);
			}
		}
		catch (Exception e)
		{
			NoteError(e);
			MarkWithin(window, cx, cy, cz, x0, y0, z0, x1, y1, z1, 31);
		}
	}

	private static bool HasSourceAt(Source[] sources, int x, int y, int z)
	{
		for (int i = 0; i < sources.Length; i++)
		{
			Source source = sources[i];
			if (source.X == x && source.Y == y && source.Z == z)
			{
				return true;
			}
		}
		return false;
	}

	private static int Reach(Source[] sources, int x0, int y0, int z0, int x1, int y1, int z1)
	{
		int num = 0;
		for (int i = 0; i < sources.Length; i++)
		{
			Source source = sources[i];
			int num2 = source.Level - (Gap(source.X, x0, x1) + Gap(source.Y, y0, y1) + Gap(source.Z, z0, z1));
			if (num2 > num)
			{
				num = num2;
			}
		}
		return num;
	}

	private void MarkWithin(Window window, int cx, int cy, int cz, int x0, int y0, int z0, int x1, int y1, int z1, int reach)
	{
		for (int i = -1; i <= 1; i++)
		{
			for (int j = -1; j <= 1; j++)
			{
				for (int k = -1; k <= 1; k++)
				{
					int num = cx + k;
					int num2 = cy + j;
					int num3 = cz + i;
					if (window.Contains(num, num2, num3) && Apart(num * 32, x0, x1) + Apart(num2 * 32, y0, y1) + Apart(num3 * 32, z0, z1) < reach)
					{
						_dirty.Add(CellKey.Pack(num, num2, num3));
					}
				}
			}
		}
	}

	private static int Gap(int v, int lo, int hi)
	{
		if (v >= lo)
		{
			if (v <= hi)
			{
				return 0;
			}
			return v - hi;
		}
		return lo - v;
	}

	private static int Apart(int chunkLo, int lo, int hi)
	{
		return Math.Max(0, Math.Max(chunkLo - hi, lo - (chunkLo + 32 - 1)));
	}

	private void MarkWindow(Window window)
	{
		for (int i = 0; i < 6; i++)
		{
			for (int j = 0; j < 4; j++)
			{
				for (int k = 0; k < 6; k++)
				{
					_dirty.Add(CellKey.Pack(window.X0 + k, window.Y0 + j, window.Z0 + i));
				}
			}
		}
	}

	private void Evict(Window window)
	{
		List<long> list = null;
		foreach (long key in _sources.Keys)
		{
			CellKey.Unpack(key, out var x, out var y, out var z);
			if (!window.Near(x, y, z))
			{
				(list ?? (list = new List<long>())).Add(key);
			}
		}
		if (list != null)
		{
			foreach (long item in list)
			{
				_sources.Remove(item);
			}
		}
		_lit.RemoveWhere((long key) =>
		{
			CellKey.Unpack(key, out var x2, out var y2, out var z2);
			return !window.Contains(x2, y2, z2);
		});
	}

	private bool TakeNearest(out long key)
	{
		key = 0L;
		Window window = _window;
		if (window == null || _dirty.Count == 0)
		{
			return false;
		}
		int num = 2 * window.X0 + 6;
		int num2 = 2 * window.Y0 + 4;
		int num3 = 2 * window.Z0 + 6;
		long num4 = 0L;
		int num5 = int.MaxValue;
		List<long> list = null;
		foreach (long item in _dirty)
		{
			CellKey.Unpack(item, out var x, out var y, out var z);
			if (!window.Contains(x, y, z))
			{
				(list ?? (list = new List<long>())).Add(item);
				continue;
			}
			int num6 = Math.Abs(2 * x + 1 - num) + Math.Abs(2 * y + 1 - num2) + Math.Abs(2 * z + 1 - num3);
			if (num6 < num5)
			{
				num5 = num6;
				num4 = item;
			}
		}
		if (list != null)
		{
			foreach (long item2 in list)
			{
				_dirty.Remove(item2);
			}
		}
		if (num5 == int.MaxValue)
		{
			return false;
		}
		_dirty.Remove(num4);
		key = num4;
		return true;
	}

	private Source[]? SourcesOf(World world, int cx, int cy, int cz)
	{
		if (!world.Map.IsValidChunkPos(cx, cy, cz))
		{
			return Array.Empty<Source>();
		}
		long key = CellKey.Pack(cx, cy, cz);
		if (_sources.TryGetValue(key, out Source[] value))
		{
			return value;
		}
		IWorldChunk chunk = world.Map.GetChunk(cx, cy, cz);
		if (chunk == null)
		{
			return Array.Empty<Source>();
		}
		HashSet<int> lightPositions = chunk.LightPositions;
		int num = 0;
		if (lightPositions != null && lightPositions.Count > 0 && !chunk.Empty)
		{
			bool flag = false;
			for (int i = 0; i < 3; i++)
			{
				if (flag)
				{
					break;
				}
				try
				{
					num = 0;
					foreach (int item in lightPositions)
					{
						if (num == _positions.Length)
						{
							Array.Resize(ref _positions, num * 2);
						}
						_positions[num++] = item;
					}
					flag = true;
				}
				catch (InvalidOperationException)
				{
				}
			}
			if (!flag)
			{
				return null;
			}
		}
		Source[] array = Array.Empty<Source>();
		if (num > 0)
		{
			chunk.Unpack_ReadOnly();
			IChunkBlocks data = chunk.Data;
			_scratchSources.Clear();
			for (int j = 0; j < num; j++)
			{
				int num2 = _positions[j];
				if ((uint)num2 < 32768u)
				{
					int x = cx * 32 + num2 % 32;
					int y = cy * 32 + num2 / 1024;
					int z = cz * 32 + num2 / 32 % 32;
					int num3 = EmitterLevel(world, data.GetBlockId(num2, 0), x, y, z, out var hue, out var sat);
					if (num3 > 0)
					{
						_scratchSources.Add(new Source(x, y, z, num3, hue, sat));
					}
				}
			}
			if (_scratchSources.Count > 0)
			{
				array = _scratchSources.ToArray();
			}
		}
		_sources[key] = array;
		return array;
	}

	private Source EmitterAt(World world, int x, int y, int z)
	{
		IWorldChunk chunk = world.Map.GetChunk(x >> 5, y >> 5, z >> 5);
		if (chunk == null || chunk.Empty)
		{
			return default;
		}
		chunk.Unpack_ReadOnly();
		int index3d = ((y & 0x1F) * 32 + (z & 0x1F)) * 32 + (x & 0x1F);
		int num = EmitterLevel(world, chunk.Data.GetBlockId(index3d, 0), x, y, z, out var hue, out var sat);
		if (num <= 0)
		{
			return default;
		}
		return new Source(x, y, z, num, hue, sat);
	}

	private int EmitterLevel(World world, int blockId, int x, int y, int z, out int hue, out int sat)
	{
		hue = (sat = 0);
		if ((uint)blockId >= (uint)world.Blocks.Count)
		{
			return 0;
		}
		Block block = world.Blocks[blockId];
		if (block == null || !IsUnshadowedType(world, blockId, block))
		{
			return 0;
		}
		byte[] lightHsv = block.GetLightHsv(world.Accessor, _pos.Set(x, y, z));
		if (lightHsv == null || lightHsv.Length < 3)
		{
			return 0;
		}
		int num = Math.Min((int)lightHsv[2], 31);
		if (num <= 0 || num >= world.LightLevels.Length)
		{
			return 0;
		}
		if (lightHsv[0] >= world.HueLevels.Length || lightHsv[1] >= world.SatLevels.Length)
		{
			return 0;
		}
		hue = lightHsv[0];
		sat = lightHsv[1];
		return num;
	}

	private bool IsUnshadowedType(World world, int blockId, Block block)
	{
		if (world.AllPlacedUnshadowed)
		{
			return true;
		}
		EnsureWorldTables(world);
		if (blockId >= _unshadowedById.Length)
		{
			return PlacedBlockScanner.IsExcluded(block);
		}
		byte b = _unshadowedById[blockId];
		if (b == 0)
		{
			b = (_unshadowedById[blockId] = (byte)(PlacedBlockScanner.IsExcluded(block) ? 1 : 2));
		}
		return b == 1;
	}

	private void EnsureWorldTables(World world)
	{
		if (_lutWorld != world)
		{
			_lut = new int[world.HueLevels.Length * world.SatLevels.Length * 32];
			Array.Fill(_lut, -1);
			_unshadowedById = new byte[world.Blocks.Count];
			_lutWorld = world;
		}
	}

	private void Bake(World world, long key)
	{
		long timestamp = Stopwatch.GetTimestamp();
		byte[] array = null;
		try
		{
			if (++_job == int.MaxValue)
			{
				Array.Clear(_stamp);
				_job = 1;
			}
			Array.Clear(_bucketCount);
			CellKey.Unpack(key, out var x, out var y, out var z);
			_rx0 = (x - 1) * 32;
			_ry0 = (y - 1) * 32;
			_rz0 = (z - 1) * 32;
			int num = 0;
			for (int i = -1; i <= 1; i++)
			{
				for (int j = -1; j <= 1; j++)
				{
					for (int k = -1; k <= 1; k++)
					{
						Source[] array2 = SourcesOf(world, x + k, y + j, z + i);
						if (array2 == null)
						{
							Retry(key);
							return;
						}
						Source[] array3 = array2;
						for (int l = 0; l < array3.Length; l++)
						{
							Source source = array3[l];
							int lx = source.X - _rx0;
							int ly = source.Y - _ry0;
							int lz = source.Z - _rz0;
							if (BoxDistance(lx, ly, lz) < source.Level)
							{
								Light(lx, ly, lz, source.Level, source.Colour);
								num++;
							}
						}
					}
				}
			}
			ulong hash = 0uL;
			if (num > 0)
			{
				PrepareRegion(world, x, y, z);
				Fill(world);
				array = Write(world, out hash);
				Interlocked.Increment(ref _statFills);
				Interlocked.Add(ref _statSeeds, num);
			}
			_failures.Remove(key);
			bool flag = array != null;
			if (flag || _lit.Remove(key))
			{
				if (flag)
				{
					_lit.Add(key);
				}
				Results.Enqueue(new Result
				{
					Key = key,
					ChunkX = x,
					ChunkY = y,
					ChunkZ = z,
					Generation = world.Generation,
					Data = array,
					Hash = hash
				});
				array = null;
			}
		}
		catch (Exception e)
		{
			NoteError(e);
			Retry(key);
		}
		finally
		{
			if (array != null)
			{
				_buffers.Add(array);
			}
			long num2 = Stopwatch.GetTimestamp() - timestamp;
			Interlocked.Increment(ref _statBakes);
			Interlocked.Add(ref _statTicks, num2);
			long num3;
			while (num2 > (num3 = Interlocked.Read(in _statMaxTicks)) && Interlocked.CompareExchange(ref _statMaxTicks, num2, num3) != num3)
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
		for (int i = -1; i <= 1; i++)
		{
			for (int j = -1; j <= 1; j++)
			{
				for (int k = -1; k <= 1; k++)
				{
					IWorldChunk worldChunk = (world.Map.IsValidChunkPos(cx + k, cy + j, cz + i) ? world.Map.GetChunk(cx + k, cy + j, cz + i) : null);
					int num = RegionIndex(k + 1, j + 1, i + 1);
					bool flag = worldChunk?.Empty ?? true;
					_regionChunks[num] = worldChunk;
					_regionEmpty[num] = flag;
					if (!flag)
					{
						worldChunk.Unpack_ReadOnly();
					}
				}
			}
		}
	}

	private static int RegionIndex(int x, int y, int z)
	{
		return x + 3 * (y + 3 * z);
	}

	private static int BoxDistance(int lx, int ly, int lz)
	{
		return Gap(lx, 32, 63) + Gap(ly, 32, 63) + Gap(lz, 32, 63);
	}

	private static int Cell(int lx, int ly, int lz)
	{
		return lx + 96 * (ly + 96 * lz);
	}

	private void Light(int lx, int ly, int lz, int level, ushort colour)
	{
		int num = Cell(lx, ly, lz);
		if (_stamp[num] != _job || _level[num] < level)
		{
			_stamp[num] = _job;
			_level[num] = (byte)level;
			_colour[num] = colour;
			ref int reference = ref _bucketCount[level];
			int[] array = _bucket[level];
			if (reference == array.Length)
			{
				Array.Resize(ref _bucket[level], reference * 2);
			}
			_bucket[level][reference++] = lx | (ly << 8) | (lz << 16);
		}
	}

	private void Fill(World world)
	{
		for (int num = 31; num >= 1; num--)
		{
			int[] array = _bucket[num];
			for (int i = 0; i < _bucketCount[num]; i++)
			{
				int num2 = array[i];
				int num3 = num2 & 0xFF;
				int num4 = (num2 >> 8) & 0xFF;
				int num5 = num2 >> 16;
				int num6 = Cell(num3, num4, num5);
				if (_stamp[num6] == _job && _level[num6] == num)
				{
					int num7 = num - Absorption(world, num3, num4, num5) - 1;
					if (num7 > 0)
					{
						ushort colour = _colour[num6];
						Spread(num3 + 1, num4, num5, num7, colour);
						Spread(num3 - 1, num4, num5, num7, colour);
						Spread(num3, num4 + 1, num5, num7, colour);
						Spread(num3, num4 - 1, num5, num7, colour);
						Spread(num3, num4, num5 + 1, num7, colour);
						Spread(num3, num4, num5 - 1, num7, colour);
					}
				}
			}
			_bucketCount[num] = 0;
		}
	}

	private void Spread(int lx, int ly, int lz, int level, ushort colour)
	{
		if ((uint)lx < 96u && (uint)ly < 96u && (uint)lz < 96u && BoxDistance(lx, ly, lz) < level)
		{
			Light(lx, ly, lz, level, colour);
		}
	}

	private int Absorption(World world, int lx, int ly, int lz)
	{
		int num = RegionIndex(lx >> 5, ly >> 5, lz >> 5);
		IWorldChunk worldChunk = _regionChunks[num];
		if (worldChunk == null)
		{
			return 99;
		}
		if (_regionEmpty[num])
		{
			return world.AirAbsorption;
		}
		int index3d = ((ly & 0x1F) * 32 + (lz & 0x1F)) * 32 + (lx & 0x1F);
		return worldChunk.GetLightAbsorptionAt(index3d, _pos.Set(_rx0 + lx, _ry0 + ly, _rz0 + lz), world.Blocks);
	}

	private byte[]? Write(World world, out ulong hash)
	{
		hash = 0uL;
		byte[] array = null;
		for (int i = 32; i <= 63; i++)
		{
			for (int j = 32; j <= 63; j++)
			{
				for (int k = 32; k <= 63; k++)
				{
					int num = Cell(k, j, i);
					if (_stamp[num] != _job)
					{
						continue;
					}
					int num2 = _level[num];
					if (num2 > 0)
					{
						if (array == null)
						{
							array = (_buffers.TryTake(out byte[] result) ? result : new byte[131072]);
							Array.Clear(array);
						}
						int num3 = Rgb(world, _colour[num], num2);
						int num4 = 4 * (k - 32 + 32 * (j - 32 + 32 * (i - 32)));
						array[num4] = (byte)(num3 >> 16);
						array[num4 + 1] = (byte)(num3 >> 8);
						array[num4 + 2] = (byte)num3;
						array[num4 + 3] = byte.MaxValue;
					}
				}
			}
		}
		if (array != null)
		{
			hash = Hash(array);
		}
		return array;
	}

	private int Rgb(World world, ushort colour, int level)
	{
		EnsureWorldTables(world);
		int num = colour & 0xFF;
		int num2 = colour >> 8;
		int num3 = (num * world.SatLevels.Length + num2) * 32 + level;
		int num4 = _lut[num3];
		if (num4 < 0)
		{
			int v = (int)(world.LightLevels[level] * 255f);
			num4 = (_lut[num3] = ColorUtil.HsvToRgb(world.HueLevels[num], world.SatLevels[num2], v) & 0xFFFFFF);
		}
		return num4;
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
