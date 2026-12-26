using System;
using HarmonyLib;
using SheyderMod.Core;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace SheyderMod.Features.DynamicShadows.Engine;

[EngineBinding(ModFeature.ShadowPoolEdits)]
[HarmonyPatch(typeof(MeshDataPool))]
internal static class PoolEditPatch
{
	internal delegate void Handler(MeshDataPool pool, ModelDataPoolLocation location, MeshData? mesh, bool added, int chunkX, int chunkY, int chunkZ);

	internal static Handler? OnEdit;

	private const int ChunkShift = 5;

	[HarmonyPostfix]
	[HarmonyPatch("TryAdd")]
	private static void AfterAdd(MeshDataPool __instance, ModelDataPoolLocation? __result, Vec3i modelOrigin, MeshData modeldata)
	{
		if (__result == null)
		{
			return;
		}
		Handler onEdit = OnEdit;
		if (onEdit == null || !EngineCompat.IsAvailable(ModFeature.ShadowPoolEdits))
		{
			return;
		}
		try
		{
			if (modelOrigin != null)
			{
				onEdit(__instance, __result, modeldata, added: true, modelOrigin.X >> 5, modelOrigin.Y >> 5, modelOrigin.Z >> 5);
			}
			else
			{
				EditAtSphere(onEdit, __instance, __result, modeldata, added: true);
			}
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.ShadowPoolEdits, e);
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch("RemoveLocation")]
	private static void AfterRemove(MeshDataPool __instance, ModelDataPoolLocation location)
	{
		if (location == null)
		{
			return;
		}
		Handler onEdit = OnEdit;
		if (onEdit == null || !EngineCompat.IsAvailable(ModFeature.ShadowPoolEdits))
		{
			return;
		}
		try
		{
			EditAtSphere(onEdit, __instance, location, null, added: false);
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.ShadowPoolEdits, e);
		}
	}

	private static void EditAtSphere(Handler edit, MeshDataPool pool, ModelDataPoolLocation location, MeshData? mesh, bool added)
	{
		Sphere frustumCullSphere = location.FrustumCullSphere;
		edit(pool, location, mesh, added, (int)Math.Floor(frustumCullSphere.x) >> 5, (int)Math.Floor(frustumCullSphere.y) >> 5, (int)Math.Floor(frustumCullSphere.z) >> 5);
	}
}
