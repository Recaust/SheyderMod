using System;
using SheyderMod.Core;
using SheyderMod.Core.Utils;
using SheyderMod.Features.BlockLight.Bake;
using SheyderMod.Features.BlockLight.Patches;
using SheyderMod.Features.BlockLight.Scheduling;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight;

internal sealed class BlockLightSystem : IDisposable
{
	private readonly ICoreClientAPI _capi;

	private readonly ClientMain _game;

	private readonly BlockLightRuntime _runtime;

	private readonly long _tick;

	private volatile IWorldChunk? _lastNewlyLoaded;

	private bool _smoothDrawn = BlockLightGates.SmoothInMesh;

	public BlockLightSystem(ICoreClientAPI capi, BlockLightRuntime runtime)
	{
		_capi = capi;
		_game = (ClientMain)capi.World;
		_runtime = runtime;
		capi.Event.ChunkDirty += OnChunkDirty;
		ChunkOverloadPatch.OnOverloaded = OnChunkOverloaded;
		_tick = capi.Event.RegisterGameTickListener(OnTick, 1000);
	}

	private void OnChunkDirty(Vec3i chunkCoord, IWorldChunk chunk, EnumChunkDirtyReason reason)
	{
		if (reason != EnumChunkDirtyReason.NewlyLoaded)
		{
			return;
		}
		_lastNewlyLoaded = chunk;
		try
		{
			OnChunkArrived(chunkCoord);
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightSun, e);
		}
	}

	private void OnChunkOverloaded(Vec3i chunkCoord, ClientChunk chunk)
	{
		if (chunk != _lastNewlyLoaded)
		{
			OnChunkArrived(chunkCoord);
		}
	}

	private void OnChunkArrived(Vec3i chunkCoord)
	{
		if (chunkCoord.Y < 1024 && BlockLightGates.DirectionalSun)
		{
			SunSchedule.InvalidateColumn(chunkCoord.X, chunkCoord.Z);
			_runtime.Blockers.Invalidate(chunkCoord.X, chunkCoord.Z);
			if (!InBakeRange(chunkCoord.X, chunkCoord.Z))
			{
				_runtime.Sun.Remove(_game.WorldMap.ChunkIndex3D(chunkCoord.X, chunkCoord.Y, chunkCoord.Z));
			}
		}
	}

	private bool InBakeRange(int chunkX, int chunkZ)
	{
		if (!CoverageScan.TryGetPlayerColumn(_capi.World, out var chunkX2, out var chunkZ2))
		{
			return true;
		}
		long num = CoverageScan.RangeInChunks(BlockLightGates.Range);
		return CoverageScan.DistanceSquared(chunkX, chunkZ, chunkX2, chunkZ2) <= num * num;
	}

	private void OnTick(float dt)
	{
		try
		{
			if (_smoothDrawn != BlockLightGates.SmoothInMesh && LoadedColumns.RedrawAll(_game))
			{
				_smoothDrawn = BlockLightGates.SmoothInMesh;
			}
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightMesh, e);
		}
		SunSchedule.UpdatePhase(_runtime, _capi.World, BlockLightGates.DirectionalSun);
	}

	public void Dispose()
	{
		_capi.Event.ChunkDirty -= OnChunkDirty;
		_capi.Event.UnregisterGameTickListener(_tick);
		ChunkOverloadPatch.OnOverloaded = null;
	}
}
