using System;
using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.DynamicShadows.Engine;

internal static class EngineAccess
{
	private static bool _terrainResolved;

	private static bool _entitiesResolved;

	private static AccessTools.FieldRef<ClientMain, ChunkRenderer>? _chunkRenderer;

	private static AccessTools.FieldRef<MeshDataPoolManager, List<MeshDataPool>>? _pools;

	private static AccessTools.FieldRef<MeshDataPool, List<ModelDataPoolLocation>>? _locations;

	private static AccessTools.FieldRef<MeshDataPool, MeshRef>? _modelRef;

	private static AccessTools.FieldRef<MeshDataPool, Vec3i>? _poolOrigin;

	private static AccessTools.FieldRef<MeshDataPool, int>? _dimensionId;

	private static AccessTools.FieldRef<ClientMain, Dictionary<long, EntityRenderer>>? _entityRenderers;

	internal static bool TerrainOk { get; private set; }

	internal static bool EntitiesOk { get; private set; }

	internal static bool EnsureTerrain(ILogger logger)
	{
		if (_terrainResolved)
		{
			return TerrainOk;
		}
		_terrainResolved = true;
		try
		{
			_chunkRenderer = AccessTools.FieldRefAccess<ClientMain, ChunkRenderer>("chunkRenderer");
			_pools = AccessTools.FieldRefAccess<MeshDataPoolManager, List<MeshDataPool>>("pools");
			_locations = AccessTools.FieldRefAccess<MeshDataPool, List<ModelDataPoolLocation>>("poolLocations");
			_modelRef = AccessTools.FieldRefAccess<MeshDataPool, MeshRef>("modelRef");
			string poolOriginField = typeof(MeshDataPool).GetField("poolOriginInternal", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public) != null ? "poolOriginInternal" : "poolOrigin";
			_poolOrigin = AccessTools.FieldRefAccess<MeshDataPool, Vec3i>(poolOriginField);
			_dimensionId = AccessTools.FieldRefAccess<MeshDataPool, int>("dimensionId");
			TerrainOk = true;
		}
		catch (Exception ex)
		{
			logger.Warning("[SheyderMod] Dynamic shadows cannot reach the terrain pools (" + ex.Message + "); the feature is off.");
			TerrainOk = false;
		}
		return TerrainOk;
	}

	internal static bool EnsureEntities(ILogger logger)
	{
		if (_entitiesResolved)
		{
			return EntitiesOk;
		}
		_entitiesResolved = true;
		try
		{
			_entityRenderers = AccessTools.FieldRefAccess<ClientMain, Dictionary<long, EntityRenderer>>("EntityRenderers");
			EntitiesOk = true;
		}
		catch (Exception ex)
		{
			logger.Warning("[SheyderMod] Dynamic shadows: cannot reach entity renderers (" + ex.Message + "); creatures cast no shadow.");
			EntitiesOk = false;
		}
		return EntitiesOk;
	}

	internal static ChunkRenderer? ChunkRenderer(ClientMain game)
	{
		if (!TerrainOk)
		{
			return null;
		}
		try
		{
			return _chunkRenderer(game);
		}
		catch
		{
			return null;
		}
	}

	internal static List<MeshDataPool> Pools(MeshDataPoolManager m)
	{
		return _pools(m);
	}

	internal static List<ModelDataPoolLocation> Locations(MeshDataPool p)
	{
		return _locations(p);
	}

	internal static MeshRef ModelRef(MeshDataPool p)
	{
		return _modelRef(p);
	}

	internal static Vec3i PoolOrigin(MeshDataPool p)
	{
		return _poolOrigin(p);
	}

	internal static int DimensionId(MeshDataPool p)
	{
		return _dimensionId(p);
	}

	internal static Dictionary<long, EntityRenderer> EntityRenderers(ClientMain game)
	{
		return _entityRenderers(game);
	}
}
