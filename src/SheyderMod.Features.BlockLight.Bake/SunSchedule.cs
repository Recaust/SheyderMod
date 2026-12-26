using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using SheyderMod.Core;
using SheyderMod.Features.BlockLight.Rays;
using SheyderMod.Features.BlockLight.Scheduling;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight.Bake;

internal static class SunSchedule
{
	private sealed record PhaseState(int Phase, int Generation, double PhaseDays, bool Enabled, float ShadowBrightness, float AmbientFloor);

	private static readonly object QueueLock = new object();

	private static readonly ConcurrentQueue<SunBakeJob> BakeColumns = new ConcurrentQueue<SunBakeJob>();

	private static readonly HashSet<long> PendingColumns = new HashSet<long>();

	private static readonly Dictionary<long, int> AppliedGenerations = new Dictionary<long, int>();

	private static readonly Dictionary<long, long> InvalidatedAt = new Dictionary<long, long>();

	private const long SettleMilliseconds = 400L;

	[ThreadStatic]
	private static List<ColumnInRange>? scanBuffer;

	[ThreadStatic]
	private static List<long>? releaseBuffer;

	private static PhaseState? state;

	[ThreadStatic]
	private static Vec3d? sunPosition;

	internal const double SunArcHours = 0.5;

	internal const double PhaseHours = 0.25;

	private const int ReleaseMarginChunks = 2;

	private const int BorderReach = 4;

	internal const int SunSampleCount = 5;

	internal static void UpdatePhase(BlockLightRuntime runtime, IWorldAccessor world, bool enabled)
	{
		try
		{
			Tick(runtime, world, enabled);
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightSun, e);
		}
	}

	private static void Tick(BlockLightRuntime runtime, IWorldAccessor world, bool enabled)
	{
		IGameCalendar calendar = world.Calendar;
		IBlockAccessor blockAccessor = world.BlockAccessor;
		if (calendar == null || blockAccessor == null)
		{
			return;
		}
		int num = (int)Math.Floor(calendar.TotalHours / 0.25);
		PhaseState current = Volatile.Read(in state);
		long[] array = null;
		if (!IsUpToDate(current, num, enabled))
		{
			lock (QueueLock)
			{
				current = state;
				if (!IsUpToDate(current, num, enabled))
				{
					bool flag = current?.Enabled ?? false;
					Volatile.Write(ref state, new PhaseState(num, (current?.Generation ?? 0) + 1, (double)num * 0.25 / (double)calendar.HoursPerDay, enabled, BlockLightGates.ShadowBrightness, BlockLightGates.AmbientFloor));
					BakeColumns.Clear();
					PendingColumns.Clear();
					if (!enabled)
					{
						AppliedGenerations.Clear();
						if (flag)
						{
							array = DropBakes(runtime);
						}
					}
				}
			}
		}
		if (world is ClientMain clientMain)
		{
			if (array != null)
			{
				Redraw(clientMain.WorldMap, array);
			}
			runtime.Sun.PruneUnloaded(clientMain.WorldMap);
			runtime.Blockers.PruneUnloaded(blockAccessor);
			if (enabled && CoverageScan.TryGetPlayerColumn(world, out var chunkX, out var chunkZ))
			{
				ReleaseOutside(runtime, clientMain.WorldMap, chunkX, chunkZ, CoverageScan.ReleaseRadiusSquared(BlockLightGates.Range, 2));
				EnsureCoverage(world, chunkX, chunkZ);
			}
		}
	}

	private static bool IsUpToDate(PhaseState? current, int nextPhase, bool enabled)
	{
		if (current != null && current.Enabled == enabled)
		{
			if (enabled)
			{
				if (current.Phase == nextPhase && current.ShadowBrightness == BlockLightGates.ShadowBrightness)
				{
					return current.AmbientFloor == BlockLightGates.AmbientFloor;
				}
				return false;
			}
			return true;
		}
		return false;
	}

	private static long[] DropBakes(BlockLightRuntime runtime)
	{
		long[] result = runtime.Sun.Snapshot();
		runtime.Sun.Clear();
		runtime.Blockers.Clear();
		return result;
	}

	private static void Redraw(ClientWorldMap worldMap, long[] chunkIndices)
	{
		foreach (long num in chunkIndices)
		{
			if (worldMap.GetChunk(num) != null)
			{
				worldMap.SetChunkDirty(num);
			}
		}
	}

	private static void EnsureCoverage(IWorldAccessor world, int playerChunkX, int playerChunkZ)
	{
		List<ColumnInRange> list = scanBuffer ?? (scanBuffer = new List<ColumnInRange>());
		CoverageScan.Gather(world, playerChunkX, playerChunkZ, CoverageScan.RangeInChunks(BlockLightGates.Range), list);
		long tickCount = Environment.TickCount64;
		lock (QueueLock)
		{
			PhaseState phaseState = state;
			if (phaseState == null || !phaseState.Enabled)
			{
				return;
			}
			for (int i = 0; i < list.Count; i++)
			{
				ColumnInRange columnInRange = list[i];
				long num = ColumnKey(columnInRange.ChunkX, columnInRange.ChunkZ);
				if (!PendingColumns.Contains(num) && (!AppliedGenerations.TryGetValue(num, out var value) || value != phaseState.Generation) && (!InvalidatedAt.TryGetValue(num, out var value2) || tickCount - value2 >= 400))
				{
					PendingColumns.Add(num);
					BakeColumns.Enqueue(new SunBakeJob(columnInRange.ChunkX, columnInRange.ChunkZ, phaseState.Generation, phaseState.PhaseDays));
				}
			}
		}
	}

	internal static void InvalidateColumnsAt(int posX, int posY, int posZ)
	{
		if (BlockLightGates.DirectionalSun && posY < 32768)
		{
			int num = 32;
			int num2 = posX / num;
			int num3 = posZ / num;
			int num4 = posX % num;
			int num5 = posZ % num;
			int num6 = ((num4 < 4) ? (-1) : ((num4 >= num - 4) ? 1 : 0));
			int num7 = ((num5 < 4) ? (-1) : ((num5 >= num - 4) ? 1 : 0));
			InvalidateColumn(num2, num3);
			if (num6 != 0)
			{
				InvalidateColumn(num2 + num6, num3);
			}
			if (num7 != 0)
			{
				InvalidateColumn(num2, num3 + num7);
			}
			if (num6 != 0 && num7 != 0)
			{
				InvalidateColumn(num2 + num6, num3 + num7);
			}
		}
	}

	internal static void InvalidateColumn(int chunkX, int chunkZ)
	{
		long key = ColumnKey(chunkX, chunkZ);
		lock (QueueLock)
		{
			AppliedGenerations.Remove(key);
			InvalidatedAt[key] = Environment.TickCount64;
		}
	}

	private static void ReleaseOutside(BlockLightRuntime runtime, ClientWorldMap worldMap, int playerChunkX, int playerChunkZ, long releaseSq)
	{
		if (CoverageScan.ColumnDecoder.TryCreate(worldMap, out var decoder))
		{
			foreach (long liveIndex in runtime.Sun.LiveIndices)
			{
				if (decoder.IsOutside(liveIndex, playerChunkX, playerChunkZ, releaseSq) && runtime.Sun.Remove(liveIndex))
				{
					worldMap.SetChunkDirty(liveIndex);
				}
			}
		}
		lock (QueueLock)
		{
			List<long> list = releaseBuffer ?? (releaseBuffer = new List<long>());
			list.Clear();
			Collect<int>(AppliedGenerations.Keys, list);
			Collect<long>(InvalidatedAt.Keys, list);
			for (int i = 0; i < list.Count; i++)
			{
				AppliedGenerations.Remove(list[i]);
				InvalidatedAt.Remove(list[i]);
			}
		}
		void Collect<T>(Dictionary<long, T>.KeyCollection keys, List<long> into) where T : notnull
		{
			foreach (long key in keys)
			{
				long num = (int)key - playerChunkX;
				long num2 = (int)(key >> 32) - playerChunkZ;
				if (num * num + num2 * num2 > releaseSq)
				{
					into.Add(key);
				}
			}
		}
	}

	internal static void CompleteBake(in SunBakeJob job, bool applied)
	{
		long num = ColumnKey(job.ChunkX, job.ChunkZ);
		lock (QueueLock)
		{
			PendingColumns.Remove(num);
			if (applied && state?.Generation == job.Generation)
			{
				AppliedGenerations[num] = job.Generation;
				InvalidatedAt.Remove(num);
			}
		}
	}

	private static long ColumnKey(int chunkX, int chunkZ)
	{
		return ((long)chunkZ << 32) | (uint)chunkX;
	}

	internal static Vec3f? GetSunDirection(in LightContext ctx, int x, int y, int z, double phaseDays)
	{
		IGameCalendar calendar = ctx.World.Calendar;
		if (calendar == null)
		{
			return null;
		}
		if ((object)sunPosition == null)
		{
			sunPosition = new Vec3d();
		}
		return calendar.GetSunPosition(sunPosition.Set((double)x + 0.5, (double)y + 0.5, (double)z + 0.5), phaseDays);
	}

	internal static bool TryGetSunDirections(in LightContext ctx, int x, int y, int z, double phaseDays, Vec3f?[] targets)
	{
		IGameCalendar calendar = ctx.World.Calendar;
		if (calendar == null)
		{
			return false;
		}
		if ((object)sunPosition == null)
		{
			sunPosition = new Vec3d();
		}
		double num = 0.125 / (double)calendar.HoursPerDay;
		for (int i = 0; i < 5; i++)
		{
			double totalDays = phaseDays + ((double)i - 2.0) * num;
			Vec3f vec3f = calendar.GetSunPosition(sunPosition.Set((double)x + 0.5, (double)y + 0.5, (double)z + 0.5), totalDays);
			targets[i] = ((vec3f == null) ? null : new Vec3f(vec3f.X, vec3f.Y, vec3f.Z));
		}
		return true;
	}

	internal static bool TryDequeue(out SunBakeJob job)
	{
		lock (QueueLock)
		{
			return BakeColumns.TryDequeue(out job);
		}
	}

	internal static bool IsCurrent(in SunBakeJob job)
	{
		return Volatile.Read(in state)?.Generation == job.Generation;
	}

	internal static void Reset()
	{
		lock (QueueLock)
		{
			BakeColumns.Clear();
			PendingColumns.Clear();
			AppliedGenerations.Clear();
			InvalidatedAt.Clear();
			Volatile.Write(ref state, null);
		}
	}
}
