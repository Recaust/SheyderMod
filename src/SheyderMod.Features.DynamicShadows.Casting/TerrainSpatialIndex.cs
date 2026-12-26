using System;
using System.Collections.Generic;
using SheyderMod.Features.DynamicShadows.Engine;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace SheyderMod.Features.DynamicShadows.Casting;

internal sealed class TerrainSpatialIndex
{
	internal sealed class PoolEntry(MeshDataPool pool, int atlas, CasterKind kind, bool caster)
	{
		internal readonly MeshDataPool Pool = pool;

		internal readonly int Atlas = atlas;

		internal readonly CasterKind Kind = kind;

		internal readonly bool Caster = caster;

		internal int Stamp;

		internal int[] Starts = Array.Empty<int>();

		internal int[] Sizes = Array.Empty<int>();

		internal int Count;

		internal void Add(ModelDataPoolLocation loc)
		{
			int count = Count;
			if (count >= Sizes.Length)
			{
				int num = Math.Max(16, Sizes.Length * 2);
				Array.Resize(ref Sizes, num);
				Array.Resize(ref Starts, num * 2);
			}
			Starts[count * 2] = loc.IndicesStart * 4;
			Sizes[count] = loc.IndicesEnd - loc.IndicesStart;
			Count = count + 1;
		}
	}

	private readonly struct Item(PoolEntry pool, ModelDataPoolLocation loc)
	{
		internal readonly PoolEntry Pool = pool;

		internal readonly ModelDataPoolLocation Loc = loc;
	}

	private sealed class Cell
	{
		internal readonly List<Item> Solid = new List<Item>();

		internal readonly List<Item> Foliage = new List<Item>();

		internal List<Item> For(CasterKind kind)
		{
			if (kind != CasterKind.Foliage)
			{
				return Solid;
			}
			return Foliage;
		}

		internal void Clear()
		{
			Solid.Clear();
			Foliage.Clear();
		}
	}

	private const int CellSize = 32;

	private readonly Dictionary<long, Cell> _cells = new Dictionary<long, Cell>();

	private readonly Stack<Cell> _freeCells = new Stack<Cell>();

	private readonly Dictionary<MeshDataPool, PoolEntry> _pools = new Dictionary<MeshDataPool, PoolEntry>();

	private float _maxRadius;

	private bool _valid;

	private long _signature;

	private int _queryGen;

	private int _itemCount;

	internal int LocationCount => _itemCount;

	internal bool BeginFrame(MeshDataPoolManager[]?[] managers, CasterKind[] kinds, int atlasCount, bool incremental)
	{
		if (_valid)
		{
			if (incremental)
			{
				if (CountCasterLocations(managers, atlasCount) == _itemCount)
				{
					return false;
				}
			}
			else if (ComputeSignature(managers, atlasCount) == _signature)
			{
				return false;
			}
		}
		Rebuild(managers, kinds, atlasCount);
		_signature = ComputeSignature(managers, atlasCount);
		_valid = true;
		return true;
	}

	internal void Invalidate()
	{
		_valid = false;
	}

	internal bool ApplyEdit(MeshDataPool pool, ModelDataPoolLocation loc, bool added, MeshDataPoolManager[]?[] managers, CasterKind[] kinds, int atlasCount)
	{
		PoolEntry poolEntry = Classify(pool, managers, kinds, atlasCount);
		if (!poolEntry.Caster)
		{
			return false;
		}
		if (!_valid)
		{
			return true;
		}
		Sphere frustumCullSphere = loc.FrustumCullSphere;
		long key = CellKey.Pack(CellOf(frustumCullSphere.x), CellOf(frustumCullSphere.y), CellOf(frustumCullSphere.z));
		if (added)
		{
			float num = Math.Max(frustumCullSphere.radius, Math.Max(frustumCullSphere.radiusY, frustumCullSphere.radiusZ));
			if (num > _maxRadius)
			{
				_maxRadius = num;
			}
			CellAt(key).For(poolEntry.Kind).Add(new Item(poolEntry, loc));
			_itemCount++;
			return true;
		}
		if (!_cells.TryGetValue(key, out Cell value))
		{
			return true;
		}
		List<Item> list = value.For(poolEntry.Kind);
		for (int i = 0; i < list.Count; i++)
		{
			if (list[i].Loc == loc)
			{
				list[i] = list[list.Count - 1];
				list.RemoveAt(list.Count - 1);
				_itemCount--;
				return true;
			}
		}
		return true;
	}

	private PoolEntry Classify(MeshDataPool pool, MeshDataPoolManager[]?[] managers, CasterKind[] kinds, int atlasCount)
	{
		if (_pools.TryGetValue(pool, out PoolEntry value))
		{
			return value;
		}
		ListPools(managers, kinds, atlasCount);
		if (_pools.TryGetValue(pool, out value))
		{
			return value;
		}
		value = new PoolEntry(pool, 0, CasterKind.Solid, caster: false);
		_pools[pool] = value;
		return value;
	}

	private void ListPools(MeshDataPoolManager[]?[] managers, CasterKind[] kinds, int atlasCount)
	{
		for (int i = 0; i < managers.Length; i++)
		{
			MeshDataPoolManager[] array = managers[i];
			if (array == null)
			{
				continue;
			}
			CasterKind kind = kinds[i];
			for (int j = 0; j < atlasCount && j < array.Length; j++)
			{
				MeshDataPoolManager meshDataPoolManager = array[j];
				if (meshDataPoolManager == null)
				{
					continue;
				}
				List<MeshDataPool> list = EngineAccess.Pools(meshDataPoolManager);
				for (int k = 0; k < list.Count; k++)
				{
					MeshDataPool meshDataPool = list[k];
					if (!_pools.ContainsKey(meshDataPool))
					{
						_pools[meshDataPool] = new PoolEntry(meshDataPool, j, kind, EngineAccess.DimensionId(meshDataPool) != 1);
					}
				}
			}
		}
	}

	private static int CountCasterLocations(MeshDataPoolManager[]?[] managers, int atlasCount)
	{
		int num = 0;
		foreach (MeshDataPoolManager[] array in managers)
		{
			if (array == null)
			{
				continue;
			}
			for (int j = 0; j < atlasCount && j < array.Length; j++)
			{
				MeshDataPoolManager meshDataPoolManager = array[j];
				if (meshDataPoolManager == null)
				{
					continue;
				}
				List<MeshDataPool> list = EngineAccess.Pools(meshDataPoolManager);
				for (int k = 0; k < list.Count; k++)
				{
					if (EngineAccess.DimensionId(list[k]) != 1)
					{
						num += EngineAccess.Locations(list[k])?.Count ?? 0;
					}
				}
			}
		}
		return num;
	}

	internal bool StageInRange(double lx, double ly, double lz, float range, bool solidNeeded, in LodSelection lod, List<PoolEntry>[] solidByAtlas, List<PoolEntry>[] foliageByAtlas, List<PoolEntry>[] transparentByAtlas)
	{
		int gen = ++_queryGen;
		bool result = false;
		double num = range + _maxRadius;
		int num2 = CellOf(lx - num);
		int num3 = CellOf(lx + num);
		int num4 = CellOf(ly - num);
		int num5 = CellOf(ly + num);
		int num6 = CellOf(lz - num);
		int num7 = CellOf(lz + num);
		for (int i = num2; i <= num3; i++)
		{
			for (int j = num4; j <= num5; j++)
			{
				for (int k = num6; k <= num7; k++)
				{
					if (_cells.TryGetValue(CellKey.Pack(i, j, k), out Cell value))
					{
						if (solidNeeded)
						{
							Stage(value.Solid, lx, ly, lz, range, in lod, gen, solidByAtlas, foliageByAtlas, transparentByAtlas);
						}
						if (Stage(value.Foliage, lx, ly, lz, range, in lod, gen, solidByAtlas, foliageByAtlas, transparentByAtlas))
						{
							result = true;
						}
					}
				}
			}
		}
		return result;
	}

	private static bool Stage(List<Item> list, double lx, double ly, double lz, float range, in LodSelection lod, int gen, List<PoolEntry>[] solidByAtlas, List<PoolEntry>[] foliageByAtlas, List<PoolEntry>[] transparentByAtlas)
	{
		bool result = false;
		for (int i = 0; i < list.Count; i++)
		{
			Item item = list[i];
			ModelDataPoolLocation loc = item.Loc;
			if (loc.Hide)
			{
				continue;
			}
			Sphere sphere = loc.FrustumCullSphere;
			if (!lod.Draws(loc.LodLevel, in sphere))
			{
				continue;
			}
			float num = Math.Max(sphere.radius, Math.Max(sphere.radiusY, sphere.radiusZ));
			double num2 = (double)sphere.x - lx;
			double num3 = (double)sphere.y - ly;
			double num4 = (double)sphere.z - lz;
			double num5 = range + num;
			if (!(num2 * num2 + num3 * num3 + num4 * num4 > num5 * num5))
			{
				PoolEntry pool = item.Pool;
				if (pool.Stamp != gen)
				{
					pool.Stamp = gen;
					pool.Count = 0;
					(pool.Kind switch
					{
						CasterKind.Foliage => foliageByAtlas, 
						CasterKind.Transparent => transparentByAtlas, 
						_ => solidByAtlas, 
					})[pool.Atlas].Add(pool);
				}
				pool.Add(loc);
				result = true;
			}
		}
		return result;
	}

	private void Rebuild(MeshDataPoolManager[]?[] managers, CasterKind[] kinds, int atlasCount)
	{
		foreach (Cell value in _cells.Values)
		{
			value.Clear();
			_freeCells.Push(value);
		}
		_cells.Clear();
		_pools.Clear();
		_maxRadius = 0f;
		int num = 0;
		for (int i = 0; i < managers.Length; i++)
		{
			MeshDataPoolManager[] array = managers[i];
			if (array == null)
			{
				continue;
			}
			CasterKind kind = kinds[i];
			for (int j = 0; j < atlasCount && j < array.Length; j++)
			{
				MeshDataPoolManager meshDataPoolManager = array[j];
				if (meshDataPoolManager == null)
				{
					continue;
				}
				List<MeshDataPool> list = EngineAccess.Pools(meshDataPoolManager);
				for (int k = 0; k < list.Count; k++)
				{
					MeshDataPool meshDataPool = list[k];
					bool flag = EngineAccess.DimensionId(meshDataPool) != 1;
					PoolEntry poolEntry = new PoolEntry(meshDataPool, j, kind, flag);
					_pools[meshDataPool] = poolEntry;
					if (!flag)
					{
						continue;
					}
					List<ModelDataPoolLocation> list2 = EngineAccess.Locations(meshDataPool);
					if (list2 == null)
					{
						continue;
					}
					for (int l = 0; l < list2.Count; l++)
					{
						ModelDataPoolLocation modelDataPoolLocation = list2[l];
						Sphere frustumCullSphere = modelDataPoolLocation.FrustumCullSphere;
						float num2 = Math.Max(frustumCullSphere.radius, Math.Max(frustumCullSphere.radiusY, frustumCullSphere.radiusZ));
						if (num2 > _maxRadius)
						{
							_maxRadius = num2;
						}
						long key = CellKey.Pack(CellOf(frustumCullSphere.x), CellOf(frustumCullSphere.y), CellOf(frustumCullSphere.z));
						CellAt(key).For(kind).Add(new Item(poolEntry, modelDataPoolLocation));
						num++;
					}
				}
			}
		}
		_itemCount = num;
	}

	private static long ComputeSignature(MeshDataPoolManager[]?[] managers, int atlasCount)
	{
		long num = 1469598103934665603L;
		foreach (MeshDataPoolManager[] array in managers)
		{
			if (array == null)
			{
				num = (num ^ 0xF1) * 1099511628211L;
				continue;
			}
			for (int j = 0; j < atlasCount && j < array.Length; j++)
			{
				MeshDataPoolManager meshDataPoolManager = array[j];
				if (meshDataPoolManager == null)
				{
					num = (num ^ 0xF2) * 1099511628211L;
					continue;
				}
				List<MeshDataPool> list = EngineAccess.Pools(meshDataPoolManager);
				num = (num ^ list.Count) * 1099511628211L;
				for (int k = 0; k < list.Count; k++)
				{
					MeshDataPool meshDataPool = list[k];
					num = (num ^ EngineAccess.Locations(meshDataPool).Count) * 1099511628211L;
					num = (num ^ meshDataPool.indicesPosition) * 1099511628211L;
				}
			}
		}
		return num;
	}

	private Cell CellAt(long key)
	{
		if (!_cells.TryGetValue(key, out Cell value))
		{
			value = ((_freeCells.Count > 0) ? _freeCells.Pop() : new Cell());
			_cells[key] = value;
		}
		return value;
	}

	private static int CellOf(double world)
	{
		return (int)Math.Floor(world / 32.0);
	}
}
