using System;
using SheyderMod.Features.BlockLight.Rays;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight.Bake;

internal static class SunBakeRunner
{
	private const long BudgetMilliseconds = 25L;

	[ThreadStatic]
	private static ClientChunk[]? clientColumn;

	[ThreadStatic]
	private static SunBakeStats? measurement;

	internal static void ProcessClient(BlockLightRuntime runtime, ClientMain game)
	{
		if (BlockLightGates.BakeLog)
		{
			if (measurement == null)
			{
				measurement = new SunBakeStats();
			}
		}
		else
		{
			measurement = null;
		}
		SunBakeStats sunBakeStats = measurement;
		LightContext ctx = default;
		bool flag = false;
		long num = Environment.TickCount64 + 25;
		do
		{
			lock (game.WorldMap.LightingTasksLock)
			{
				if (game.WorldMap.LightingTasks.Count > 0)
				{
					break;
				}
			}
			if (!TryTakeJob(out var job))
			{
				sunBakeStats?.EndPass(runtime.Logger);
				break;
			}
			if (runtime.Bind(game.WorldMap) == null)
			{
				SunSchedule.CompleteBake(in job, applied: false);
				break;
			}
			if (!flag)
			{
				ctx = LightContext.From(game);
				flag = true;
			}
			if (BakeColumn(runtime, game, in ctx, in job, sunBakeStats))
			{
				RedrawColumn(game, job.ChunkX, job.ChunkZ);
			}
		}
		while (Environment.TickCount64 < num);
	}

	private static bool TryTakeJob(out SunBakeJob job)
	{
		while (SunSchedule.TryDequeue(out job))
		{
			if (SunSchedule.IsCurrent(in job))
			{
				return true;
			}
			SunSchedule.CompleteBake(in job, applied: false);
		}
		return false;
	}

	private static bool BakeColumn(BlockLightRuntime runtime, ClientMain game, in LightContext ctx, in SunBakeJob job, SunBakeStats? stats)
	{
		ClientChunk[] array = GetClientColumn(game, job.ChunkX, job.ChunkZ);
		if (array == null)
		{
			SunSchedule.CompleteBake(in job, applied: false);
			return false;
		}
		stats?.BeginColumn(job.ChunkX, job.ChunkZ);
		SunRay.BeginPass(job.PhaseDays, stats);
		try
		{
			bool result = SunBake.Bake(in ctx, runtime.Sun, runtime.Blockers, array, job.ChunkX, job.ChunkZ, job.PhaseDays, stats);
			SunSchedule.CompleteBake(in job, applied: true);
			stats?.EndColumn(runtime.Logger);
			return result;
		}
		catch (Exception ex)
		{
			runtime.Logger.Warning("[SheyderMod] BlockLight: directional sun bake of column {0}/{1} failed: {2}", job.ChunkX, job.ChunkZ, ex);
			SunSchedule.CompleteBake(in job, applied: false);
			return false;
		}
		finally
		{
			SunRay.EndPass();
		}
	}

	private static ClientChunk[]? GetClientColumn(ClientMain game, int chunkX, int chunkZ)
	{
		int chunkMapSizeY = game.WorldMap.ChunkMapSizeY;
		ClientChunk[] array = clientColumn ?? (clientColumn = new ClientChunk[chunkMapSizeY]);
		if (array.Length != chunkMapSizeY)
		{
			array = (clientColumn = new ClientChunk[chunkMapSizeY]);
		}
		for (int i = 0; i < chunkMapSizeY; i++)
		{
			if (!(game.WorldMap.GetChunk(chunkX, i, chunkZ) is ClientChunk clientChunk))
			{
				return null;
			}
			clientChunk.Unpack();
			array[i] = clientChunk;
		}
		return array;
	}

	private static void RedrawColumn(ClientMain game, int chunkX, int chunkZ)
	{
		ClientWorldMap worldMap = game.WorldMap;
		int chunkMapSizeY = worldMap.ChunkMapSizeY;
		for (int i = -1; i <= 1; i++)
		{
			for (int j = -1; j <= 1; j++)
			{
				bool flag = j != 0 || i != 0;
				int chunkX2 = chunkX + j;
				int chunkZ2 = chunkZ + i;
				for (int k = 0; k < chunkMapSizeY; k++)
				{
					if (worldMap.IsValidChunkPos(chunkX2, k, chunkZ2) && worldMap.GetChunk(chunkX2, k, chunkZ2) != null)
					{
						worldMap.SetChunkDirty(worldMap.ChunkIndex3D(chunkX2, k, chunkZ2), !flag, relight: false, flag);
					}
				}
			}
		}
	}
}
