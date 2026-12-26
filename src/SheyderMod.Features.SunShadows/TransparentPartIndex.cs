using System;
using System.Collections.Generic;
using SheyderMod.Core;
using SheyderMod.Core.Utils;
using SheyderMod.Features.DynamicShadows.Engine;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.SunShadows;

internal sealed class TransparentPartIndex : IDisposable
{
	internal struct PoolInfo
	{
		public MeshDataPool Pool;

		public int Atlas;

		public int Dimension;
	}

	private enum Kind : byte
	{
		Glass,
		NoGlass,
		Unmeasured
	}

	private struct Shape
	{
		public float X;

		public float Y;

		public float Z;

		public float R;

		public float RY;

		public float RZ;

		public Kind Kind;
	}

	private const int Pass = 3;

	internal float[] X = new float[256];

	internal float[] Y = new float[256];

	internal float[] Z = new float[256];

	internal float[] R = new float[256];

	internal float[] RY = new float[256];

	internal float[] RZ = new float[256];

	internal int[] PoolOf = new int[256];

	internal ModelDataPoolLocation?[] Location = new ModelDataPoolLocation[256];

	internal int Count;

	internal PoolInfo[] Pools = new PoolInfo[16];

	internal int PoolCount;

	internal int Rebuilds;

	private readonly Dictionary<ModelDataPoolLocation, Shape> _shapes = new Dictionary<ModelDataPoolLocation, Shape>();

	private readonly Dictionary<MeshDataPool, int> _poolIndex = new Dictionary<MeshDataPool, int>();

	private readonly Dictionary<ModelDataPoolLocation, int> _slot = new Dictionary<ModelDataPoolLocation, int>();

	private int _accounted;

	private readonly Dictionary<MeshDataPool, int> _passPools = new Dictionary<MeshDataPool, int>();

	private readonly HashSet<MeshDataPool> _otherPools = new HashSet<MeshDataPool>();

	private MeshDataPoolManager[]? _managers;

	private bool _dirty = true;

	private bool _tracking;

	private bool _failureReported;

	private readonly ICoreClientAPI _capi;

	private readonly GlassTextureRects _glass;

	private readonly PoolEditPatch.Handler _onEdit;

	internal bool Tracking
	{
		get
		{
			return _tracking;
		}
		set
		{
			if (_tracking != value)
			{
				_tracking = value;
				if (!value)
				{
					Forget();
				}
			}
		}
	}

	internal TransparentPartIndex(ICoreClientAPI capi, GlassTextureRects glass)
	{
		_capi = capi;
		_glass = glass;
		_onEdit = OnEdit;
		PoolEditPatch.OnEdit = (PoolEditPatch.Handler)Delegate.Combine(PoolEditPatch.OnEdit, _onEdit);
	}

	internal void Sync(ChunkRenderer chunks)
	{
		MeshDataPoolManager[] array = ((3 < chunks.poolsByRenderPass.Length) ? chunks.poolsByRenderPass[3] : null);
		if (_dirty || !EngineCompat.IsAvailable(ModFeature.ShadowPoolEdits) || array != _managers || !CountsAgree(array))
		{
			Rebuild(array);
		}
	}

	internal void ForgetMeasurements()
	{
		_shapes.Clear();
		_dirty = true;
		ClearArrays();
	}

	private void Forget()
	{
		_shapes.Clear();
		_passPools.Clear();
		_otherPools.Clear();
		_dirty = true;
		ClearArrays();
	}

	private bool CountsAgree(MeshDataPoolManager[]? managers)
	{
		if (managers == null)
		{
			return PoolCount == 0;
		}
		int num = 0;
		int num2 = 0;
		foreach (MeshDataPoolManager meshDataPoolManager in managers)
		{
			if (meshDataPoolManager != null)
			{
				List<MeshDataPool> list = TerrainPoolAccess.Pools(meshDataPoolManager);
				num += list.Count;
				for (int j = 0; j < list.Count; j++)
				{
					num2 += TerrainPoolAccess.Locations(list[j]).Count;
				}
			}
		}
		if (num == PoolCount)
		{
			return num2 == _accounted;
		}
		return false;
	}

	private void Rebuild(MeshDataPoolManager[]? managers)
	{
		ClearArrays();
		_managers = managers;
		_dirty = false;
		Rebuilds++;
		if (managers == null)
		{
			return;
		}
		for (int i = 0; i < managers.Length; i++)
		{
			MeshDataPoolManager meshDataPoolManager = managers[i];
			if (meshDataPoolManager == null)
			{
				continue;
			}
			List<MeshDataPool> list = TerrainPoolAccess.Pools(meshDataPoolManager);
			for (int j = 0; j < list.Count; j++)
			{
				MeshDataPool pool = list[j];
				int pool2 = AddPool(pool, i);
				List<ModelDataPoolLocation> list2 = TerrainPoolAccess.Locations(pool);
				for (int k = 0; k < list2.Count; k++)
				{
					ModelDataPoolLocation modelDataPoolLocation = list2[k];
					if (!_shapes.TryGetValue(modelDataPoolLocation, out var value))
					{
						value = Unmeasured(modelDataPoolLocation);
					}
					_accounted++;
					if (value.Kind != Kind.NoGlass)
					{
						Append(modelDataPoolLocation, pool2, in value);
					}
				}
			}
		}
	}

	private void ClearArrays()
	{
		Array.Clear(Location, 0, Count);
		for (int i = 0; i < PoolCount; i++)
		{
			Pools[i].Pool = null;
		}
		Count = (PoolCount = 0);
		_accounted = 0;
		_poolIndex.Clear();
		_slot.Clear();
		_managers = null;
	}

	private int AddPool(MeshDataPool pool, int atlas)
	{
		if (PoolCount == Pools.Length)
		{
			Array.Resize(ref Pools, PoolCount * 2);
		}
		int num = PoolCount++;
		Pools[num] = new PoolInfo
		{
			Pool = pool,
			Atlas = atlas,
			Dimension = TerrainPoolAccess.DimensionId(pool)
		};
		_poolIndex[pool] = num;
		return num;
	}

	private void Append(ModelDataPoolLocation loc, int pool, in Shape shape)
	{
		if (!_slot.ContainsKey(loc))
		{
			if (Count == X.Length)
			{
				Grow();
			}
			int num = Count++;
			X[num] = shape.X;
			Y[num] = shape.Y;
			Z[num] = shape.Z;
			R[num] = shape.R;
			RY[num] = shape.RY;
			RZ[num] = shape.RZ;
			PoolOf[num] = pool;
			Location[num] = loc;
			_slot[loc] = num;
		}
	}

	private void Remove(ModelDataPoolLocation loc)
	{
		if (_slot.Remove(loc, out var value))
		{
			int num = --Count;
			if (value != num)
			{
				X[value] = X[num];
				Y[value] = Y[num];
				Z[value] = Z[num];
				R[value] = R[num];
				RY[value] = RY[num];
				RZ[value] = RZ[num];
				PoolOf[value] = PoolOf[num];
				ModelDataPoolLocation modelDataPoolLocation = Location[num];
				Location[value] = modelDataPoolLocation;
				_slot[modelDataPoolLocation] = value;
			}
			Location[num] = null;
		}
	}

	private void Grow()
	{
		int newSize = X.Length * 2;
		Array.Resize(ref X, newSize);
		Array.Resize(ref Y, newSize);
		Array.Resize(ref Z, newSize);
		Array.Resize(ref R, newSize);
		Array.Resize(ref RY, newSize);
		Array.Resize(ref RZ, newSize);
		Array.Resize(ref PoolOf, newSize);
		Array.Resize(ref Location, newSize);
	}

	private void OnEdit(MeshDataPool pool, ModelDataPoolLocation location, MeshData? mesh, bool added, int chunkX, int chunkY, int chunkZ)
	{
		if (!_tracking)
		{
			return;
		}
		try
		{
			if (!PassPage(pool, out var page))
			{
				return;
			}
			if (added)
			{
				Shape shape = Measure(location, mesh, page, pool, chunkX, chunkY, chunkZ);
				_shapes[location] = shape;
				if (_dirty)
				{
					return;
				}
				if (_poolIndex.TryGetValue(pool, out var value))
				{
					_accounted++;
					if (shape.Kind != Kind.NoGlass)
					{
						Append(location, value, in shape);
					}
				}
				else
				{
					_dirty = true;
				}
				return;
			}
			_shapes.Remove(location);
			if (!_dirty)
			{
				if (_poolIndex.ContainsKey(pool))
				{
					_accounted--;
					Remove(location);
				}
				else
				{
					_dirty = true;
				}
			}
		}
		catch (Exception ex)
		{
			_dirty = true;
			if (!_failureReported)
			{
				_failureReported = true;
				_capi.Logger.Warning("[SheyderMod] Colored glass: following a pool edit failed, the part list is rebuilt from the pools instead: {0}", ex);
			}
		}
	}

	private bool PassPage(MeshDataPool pool, out int page)
	{
		if (_passPools.TryGetValue(pool, out page))
		{
			return true;
		}
		if (_otherPools.Contains(pool))
		{
			return false;
		}
		if (TerrainPoolAccess.Available && _capi.World is ClientMain game)
		{
			ChunkRenderer chunkRenderer = TerrainPoolAccess.ChunkRenderer(game);
			if (chunkRenderer != null)
			{
				MeshDataPoolManager[][] poolsByRenderPass = chunkRenderer.poolsByRenderPass;
				if (poolsByRenderPass != null && 3 < poolsByRenderPass.Length)
				{
					MeshDataPoolManager[] array = poolsByRenderPass[3];
					for (int i = 0; i < array.Length; i++)
					{
						MeshDataPoolManager meshDataPoolManager = array[i];
						if (meshDataPoolManager != null && TerrainPoolAccess.Pools(meshDataPoolManager).Contains(pool))
						{
							_passPools[pool] = (page = i);
							return true;
						}
					}
					_otherPools.Add(pool);
					return false;
				}
			}
		}
		return false;
	}

	private Shape Measure(ModelDataPoolLocation loc, MeshData? mesh, int page, MeshDataPool pool, int chunkX, int chunkY, int chunkZ)
	{
		if (mesh?.xyz == null || mesh.Uv == null || !_glass.EnsureBuilt(_capi))
		{
			return Unmeasured(loc);
		}
		if (_glass.Count(page) == 0)
		{
			return new Shape
			{
				Kind = Kind.NoGlass
			};
		}
		Vec3i vec3i = TerrainPoolAccess.PoolOrigin(pool);
		float num = vec3i?.X ?? (chunkX << 5);
		float num2 = vec3i?.Y ?? (chunkY << 5);
		float num3 = vec3i?.Z ?? (chunkZ << 5);
		float[] xyz = mesh.xyz;
		float[] uv = mesh.Uv;
		int num4 = Math.Min(mesh.VerticesCount, Math.Min(xyz.Length / 3, uv.Length / 2)) / 4;
		float num5 = float.MaxValue;
		float num6 = float.MaxValue;
		float num7 = float.MaxValue;
		float num8 = float.MinValue;
		float num9 = float.MinValue;
		float num10 = float.MinValue;
		int hint = -1;
		bool flag = false;
		for (int i = 0; i < num4; i++)
		{
			int num11 = i * 4;
			float u = 0.25f * (uv[2 * num11] + uv[2 * num11 + 2] + uv[2 * num11 + 4] + uv[2 * num11 + 6]);
			float v = 0.25f * (uv[2 * num11 + 1] + uv[2 * num11 + 3] + uv[2 * num11 + 5] + uv[2 * num11 + 7]);
			if (!_glass.Contains(page, u, v, ref hint))
			{
				continue;
			}
			flag = true;
			for (int j = 0; j < 4; j++)
			{
				int num12 = 3 * (num11 + j);
				float num13 = xyz[num12];
				float num14 = xyz[num12 + 1];
				float num15 = xyz[num12 + 2];
				if (num13 < num5)
				{
					num5 = num13;
				}
				if (num13 > num8)
				{
					num8 = num13;
				}
				if (num14 < num6)
				{
					num6 = num14;
				}
				if (num14 > num9)
				{
					num9 = num14;
				}
				if (num15 < num7)
				{
					num7 = num15;
				}
				if (num15 > num10)
				{
					num10 = num15;
				}
			}
		}
		if (!flag)
		{
			return new Shape
			{
				Kind = Kind.NoGlass
			};
		}
		return new Shape
		{
			X = num + 0.5f * (num5 + num8),
			Y = num2 + 0.5f * (num6 + num9),
			Z = num3 + 0.5f * (num7 + num10),
			R = 0.5f * (num8 - num5),
			RY = 0.5f * (num9 - num6),
			RZ = 0.5f * (num10 - num7),
			Kind = Kind.Glass
		};
	}

	private static Shape Unmeasured(ModelDataPoolLocation loc)
	{
		Sphere frustumCullSphere = loc.FrustumCullSphere;
		return new Shape
		{
			X = frustumCullSphere.x,
			Y = frustumCullSphere.y,
			Z = frustumCullSphere.z,
			R = frustumCullSphere.radius,
			RY = frustumCullSphere.radiusY,
			RZ = frustumCullSphere.radiusZ,
			Kind = Kind.Unmeasured
		};
	}

	public void Dispose()
	{
		PoolEditPatch.OnEdit = (PoolEditPatch.Handler)Delegate.Remove(PoolEditPatch.OnEdit, _onEdit);
		Forget();
	}
}
