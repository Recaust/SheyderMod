using System;
using System.Collections.Generic;
using SheyderMod.Features.DynamicShadows.Diagnostics;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.DynamicShadows.Lights;

internal sealed class PlacedBlockScanner
{
	private readonly struct Emitter(float range, float bright)
	{
		internal readonly float Range = range;

		internal readonly float Bright = bright;

		internal bool Lit => Range > 0f;
	}

	private const int ChunkSize = 32;

	private const int RescanMoveDist = 4;

	private const double RescanMoveDistSq = 16.0;

	private const int MaxSources = 512;

	private const int MaxQueuedChanges = 4096;

	private readonly Dictionary<long, Dictionary<long, Emitter>> _known = new Dictionary<long, Dictionary<long, Emitter>>();

	private int _knownCount;

	private readonly object _knownLock = new object();

	private readonly Stack<Dictionary<long, Emitter>> _freeBuckets = new Stack<Dictionary<long, Emitter>>();

	private ShadowLight[] _sources = new ShadowLight[512];

	private int _count;

	private ShadowLight[] _scanSources = new ShadowLight[512];

	private readonly double[] _scanKeys = new double[512];

	private bool _valid;

	private double _scanX;

	private double _scanY;

	private double _scanZ;

	private int _scanRadius;

	private List<(int X, int Y, int Z)> _changes = new List<(int, int, int)>();

	private List<(int X, int Y, int Z)> _changesProcessing = new List<(int, int, int)>();

	private bool _changesOverflowed;

	private BlockPos? _pos;

	private Vec3f _rgb = new Vec3f();

	private ILogger? _logger;

	private readonly HashSet<string> _debugSeen = new HashSet<string>();

	private const int MaxReach = 25;

	internal ShadowLight[] Sources => _sources;

	internal int Count => _count;

	private static int ScanReach(int radius)
	{
		return radius + 4;
	}

	private static int KnownCapacity(int radius)
	{
		return Math.Clamp(radius * radius / 4, 512, 8192);
	}

	internal void RecordBlockChange(int x, int y, int z)
	{
		lock (_knownLock)
		{
			if (!_changesOverflowed)
			{
				if (_changes.Count >= 4096)
				{
					_changesOverflowed = true;
					_changes.Clear();
				}
				else
				{
					_changes.Add((x, y, z));
				}
			}
		}
	}

	internal void InvalidateChunk(int chunkX, int chunkY, int chunkZ)
	{
		DropChunk(chunkX, chunkY, chunkZ);
		if (_valid)
		{
			double num = (double)ScanReach(_scanRadius) + 16.0;
			double num2 = (double)(chunkX * 32) + 16.0;
			double num3 = (double)(chunkY * 32) + 16.0;
			double num4 = (double)(chunkZ * 32) + 16.0;
			if (!(Math.Abs(num2 - _scanX) > num) && !(Math.Abs(num3 - _scanY) > num) && !(Math.Abs(num4 - _scanZ) > num))
			{
				_valid = false;
			}
		}
	}

	private void DropChunk(int chunkX, int chunkY, int chunkZ)
	{
		lock (_knownLock)
		{
			if (_known.Remove(CellKey.Pack(chunkX, chunkY, chunkZ), out Dictionary<long, Emitter> value))
			{
				_knownCount -= value.Count;
				ReturnBucket(value);
			}
		}
	}

	private void ClearKnown()
	{
		foreach (Dictionary<long, Emitter> value in _known.Values)
		{
			ReturnBucket(value);
		}
		_known.Clear();
		_knownCount = 0;
	}

	private void ReturnBucket(Dictionary<long, Emitter> bucket)
	{
		bucket.Clear();
		_freeBuckets.Push(bucket);
	}

	private static long Key(int x, int y, int z)
	{
		return (x & 0x1FFFFF) | ((long)(z & 0x1FFFFF) << 21) | ((long)(y & 0x3FFFFF) << 42);
	}

	internal void Refresh(ICoreClientAPI capi, ClientMain game, double playerX, double playerY, double playerZ, int radiusBlocks)
	{
		_logger = capi.Logger;
		int num = Math.Clamp(radiusBlocks, 32, 384);
		ClientWorldMap worldMap = game.WorldMap;
		IBlockAccessor blockAccessor = capi.World?.BlockAccessor;
		if (blockAccessor == null || worldMap?.hueLevels == null || worldMap.satLevels == null || worldMap.BlockLightLevels == null)
		{
			return;
		}
		if ((object)_pos == null)
		{
			_pos = new BlockPos(0);
		}
		ApplyBlockChanges(worldMap, blockAccessor);
		if (_valid && num == _scanRadius)
		{
			double num2 = playerX - _scanX;
			double num3 = playerY - _scanY;
			double num4 = playerZ - _scanZ;
			if (num2 * num2 + num3 * num3 + num4 * num4 < 16.0)
			{
				return;
			}
		}
		int num5 = ScanReach(num);
		int num6 = FloorDiv((int)Math.Floor(playerX) - num5, 32);
		int num7 = FloorDiv((int)Math.Floor(playerX) + num5, 32);
		int num8 = FloorDiv((int)Math.Floor(playerY) - num5, 32);
		int num9 = FloorDiv((int)Math.Floor(playerY) + num5, 32);
		int num10 = FloorDiv((int)Math.Floor(playerZ) - num5, 32);
		int num11 = FloorDiv((int)Math.Floor(playerZ) + num5, 32);
		double num12 = (double)num5 * (double)num5;
		int num13 = KnownCapacity(num);
		int count = 0;
		ShadowLight[] scanSources = _scanSources;
		double[] scanKeys = _scanKeys;
		try
		{
			for (int i = num8; i <= num9; i++)
			{
				for (int j = num10; j <= num11; j++)
				{
					for (int k = num6; k <= num7; k++)
					{
						if (!worldMap.IsValidChunkPos(k, i, j))
						{
							continue;
						}
						IWorldChunk chunk = worldMap.GetChunk(k, i, j);
						if (chunk == null)
						{
							continue;
						}
						HashSet<int> lightPositions = chunk.LightPositions;
						if (lightPositions == null || lightPositions.Count <= 0)
						{
							continue;
						}
						long key = CellKey.Pack(k, i, j);
						foreach (int lightPosition in chunk.LightPositions)
						{
							int num14 = k * 32 + lightPosition % 32;
							int num15 = i * 32 + lightPosition / 1024;
							int num16 = j * 32 + lightPosition / 32 % 32;
							double num17 = (double)num14 + 0.5;
							double num18 = (double)num15 + 0.5;
							double num19 = (double)num16 + 0.5;
							double num20 = num17 - playerX;
							double num21 = num18 - playerY;
							double num22 = num19 - playerZ;
							double num23 = num20 * num20 + num21 * num21 + num22 * num22;
							if (num23 > num12 || (count == 512 && num23 >= scanKeys[count - 1]))
							{
								continue;
							}
							long key2 = Key(num14, num15, num16);
							Emitter value = default;
							bool flag;
							lock (_knownLock)
							{
								flag = _known.TryGetValue(key, out Dictionary<long, Emitter> value2) && value2.TryGetValue(key2, out value);
							}
							if (!flag)
							{
								Block block = blockAccessor.GetBlock(_pos.SetAndCorrectDimension(num14, num15, num16));
								value = (Describe(block, worldMap, blockAccessor, out var range, out var bright) ? new Emitter(range, bright) : default(Emitter));
								lock (_knownLock)
								{
									if (_knownCount >= num13)
									{
										ClearKnown();
									}
									if (!_known.TryGetValue(key, out Dictionary<long, Emitter> value3))
									{
										value3 = ((_freeBuckets.Count > 0) ? _freeBuckets.Pop() : new Dictionary<long, Emitter>());
										_known[key] = value3;
									}
									int count2 = value3.Count;
									value3[key2] = value;
									_knownCount += value3.Count - count2;
								}
							}
							if (value.Lit)
							{
								ShadowLight light = new ShadowLight
								{
									WorldX = num17,
									WorldY = num18,
									WorldZ = num19,
									Range = value.Range,
									Bright = value.Bright,
									Placed = true
								};
								NearestFirst.Insert(scanSources, scanKeys, ref count, 512, in light, num23);
							}
						}
					}
				}
			}
		}
		catch (InvalidOperationException)
		{
			return;
		}
		ShadowLight[] sources = scanSources;
		ShadowLight[] sources2 = _sources;
		_sources = sources;
		_scanSources = sources2;
		_count = count;
		_valid = true;
		_scanX = playerX;
		_scanY = playerY;
		_scanZ = playerZ;
		_scanRadius = num;
	}

	private void ApplyBlockChanges(ClientWorldMap worldMap, IBlockAccessor blocks)
	{
		bool changesOverflowed;
		lock (_knownLock)
		{
			List<(int, int, int)> changesProcessing = _changesProcessing;
			List<(int, int, int)> changes = _changes;
			_changes = changesProcessing;
			_changesProcessing = changes;
			changesOverflowed = _changesOverflowed;
			_changesOverflowed = false;
			if (changesOverflowed)
			{
				ClearKnown();
			}
		}
		if (changesOverflowed)
		{
			_changesProcessing.Clear();
			_valid = false;
			return;
		}
		int num = ScanReach(_scanRadius);
		double num2 = (double)num * (double)num;
		for (int i = 0; i < _changesProcessing.Count; i++)
		{
			(int X, int Y, int Z) tuple = _changesProcessing[i];
			int item = tuple.X;
			int item2 = tuple.Y;
			int item3 = tuple.Z;
			Block block = blocks.GetBlock(_pos.SetAndCorrectDimension(item, item2, item3));
			Emitter value = (Describe(block, worldMap, blocks, out var range, out var bright) ? new Emitter(range, bright) : default(Emitter));
			long key = CellKey.Pack(FloorDiv(item, 32), FloorDiv(item2, 32), FloorDiv(item3, 32));
			lock (_knownLock)
			{
				if (_known.TryGetValue(key, out Dictionary<long, Emitter> value2))
				{
					int count = value2.Count;
					value2[Key(item, item2, item3)] = value;
					_knownCount += value2.Count - count;
				}
			}
			if (!_valid)
			{
				continue;
			}
			int num3 = IndexOfSource(item, item2, item3);
			if (num3 >= 0)
			{
				if (!value.Lit || _sources[num3].Range != value.Range || _sources[num3].Bright != value.Bright)
				{
					_valid = false;
				}
			}
			else if (value.Lit)
			{
				double num4 = (double)item + 0.5 - _scanX;
				double num5 = (double)item2 + 0.5 - _scanY;
				double num6 = (double)item3 + 0.5 - _scanZ;
				if (num4 * num4 + num5 * num5 + num6 * num6 <= num2)
				{
					_valid = false;
				}
			}
		}
		_changesProcessing.Clear();
	}

	private int IndexOfSource(int x, int y, int z)
	{
		double num = (double)x + 0.5;
		double num2 = (double)y + 0.5;
		double num3 = (double)z + 0.5;
		for (int i = 0; i < _count; i++)
		{
			if (_sources[i].WorldX == num && _sources[i].WorldY == num2 && _sources[i].WorldZ == num3)
			{
				return i;
			}
		}
		return -1;
	}

	private bool Describe(Block? block, ClientWorldMap worldMap, IBlockAccessor blocks, out float range, out float bright)
	{
		range = 0f;
		bright = 0f;
		if (block == null)
		{
			return false;
		}
		byte[] array = (IsExcluded(block) ? null : block.GetLightHsv(blocks, _pos));
		int num = ((array != null && array.Length >= 3) ? array[2] : 0);
		if (ShadowProfile.LogEnabled && _logger != null && block.Code != null && _debugSeen.Add(block.Code.ToString()))
		{
			_logger.Notification("[SheyderMod] placed-light scan sees '{0}' -> reach {1}", block.Code, Math.Min(num, 25));
		}
		if (array == null || num == 0)
		{
			return false;
		}
		if (num >= worldMap.BlockLightLevels.Length)
		{
			return false;
		}
		if (array[0] >= worldMap.hueLevels.Length || array[1] >= worldMap.satLevels.Length)
		{
			return false;
		}
		byte h = worldMap.hueLevels[array[0]];
		int s = worldMap.satLevels[array[1]];
		int v = (int)(worldMap.BlockLightLevels[num] * 255f);
		ColorUtil.ToRGBVec3f(ColorUtil.HsvToRgba(h, s, v), ref _rgb);
		float num2 = _rgb.X * (float)num;
		float num3 = _rgb.Y * (float)num;
		float num4 = _rgb.Z * (float)num;
		float num5 = MathF.Sqrt(num2 * num2 + num3 * num3 + num4 * num4);
		if (num5 <= 0.0001f)
		{
			return false;
		}
		range = Math.Min(num, 25);
		bright = (num2 + num3 + num4) / (3f * num5);
		return true;
	}

	internal static bool IsExcluded(Block block)
	{
		if (block.IsLiquid())
		{
			return true;
		}
		switch (block.FirstCodePart())
		{
		case "fire":
		case "lava":
		case "creativelight":
		case "creativeglow":
		case "glowworms":
		case "ember":
		case "coalpile":
			return true;
		case "firepit":
			return block.LastCodePart() != "lit";
		default:
			return false;
		}
	}

	private static int FloorDiv(int value, int divisor)
	{
		if (value < 0)
		{
			return (value - divisor + 1) / divisor;
		}
		return value / divisor;
	}
}
