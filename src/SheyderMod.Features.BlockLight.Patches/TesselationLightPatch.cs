using System;
using HarmonyLib;
using SheyderMod.Core;
using SheyderMod.Features.BlockLight.Mesh;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight.Patches;

[EngineBinding(ModFeature.BlockLightMesh)]
[HarmonyPatch(typeof(ChunkTesselator), "BeginProcessChunk")]
internal static class TesselationLightPatch
{
	private static readonly AccessTools.FieldRef<ChunkTesselator, int[]> RgbsExt = AccessTools.FieldRefAccess<ChunkTesselator, int[]>("currentChunkRgbsExt");

	private static void Postfix(ChunkTesselator __instance, int chunkX, int chunkY, int chunkZ, bool __result)
	{
		if (!__result || !BlockLightGates.DirectionalSun)
		{
			return;
		}
		BlockLightRuntime current = BlockLightRuntime.Current;
		if (current == null || current.Sun.IsEmpty)
		{
			return;
		}
		try
		{
			MeshLightOverride.Apply(current, RgbsExt(__instance), chunkX, chunkY, chunkZ);
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightMesh, e);
		}
	}
}
