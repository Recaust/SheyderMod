using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Core.Utils;

[EngineBinding(ModFeature.TerrainPools)]
internal static class TerrainPoolAccess
{
	private static readonly AccessTools.FieldRef<ClientMain, ChunkRenderer> ChunkRendererRef = AccessTools.FieldRefAccess<ClientMain, ChunkRenderer>("chunkRenderer");

	private static readonly AccessTools.FieldRef<MeshDataPoolManager, List<MeshDataPool>> PoolsRef = AccessTools.FieldRefAccess<MeshDataPoolManager, List<MeshDataPool>>("pools");

	private static readonly AccessTools.FieldRef<MeshDataPool, List<ModelDataPoolLocation>> LocationsRef = AccessTools.FieldRefAccess<MeshDataPool, List<ModelDataPoolLocation>>("poolLocations");

	private static readonly AccessTools.FieldRef<MeshDataPool, MeshRef> ModelRefRef = AccessTools.FieldRefAccess<MeshDataPool, MeshRef>("modelRef");

	private static readonly AccessTools.FieldRef<MeshDataPool, Vec3i> PoolOriginRef = AccessTools.FieldRefAccess<MeshDataPool, Vec3i>(typeof(MeshDataPool).GetField("poolOriginInternal", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public) != null ? "poolOriginInternal" : "poolOrigin");

	private static readonly AccessTools.FieldRef<MeshDataPool, int> DimensionIdRef = AccessTools.FieldRefAccess<MeshDataPool, int>("dimensionId");

	internal static bool Available => EngineCompat.IsAvailable(ModFeature.TerrainPools);

	internal static ChunkRenderer? ChunkRenderer(ClientMain game)
	{
		return ChunkRendererRef(game);
	}

	internal static List<MeshDataPool> Pools(MeshDataPoolManager manager)
	{
		return PoolsRef(manager);
	}

	internal static List<ModelDataPoolLocation> Locations(MeshDataPool pool)
	{
		return LocationsRef(pool);
	}

	internal static MeshRef ModelRef(MeshDataPool pool)
	{
		return ModelRefRef(pool);
	}

	internal static Vec3i PoolOrigin(MeshDataPool pool)
	{
		return PoolOriginRef(pool);
	}

	internal static int DimensionId(MeshDataPool pool)
	{
		return DimensionIdRef(pool);
	}
}
