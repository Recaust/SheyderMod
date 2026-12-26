using System;
using HarmonyLib;
using SheyderMod.Core;
using SheyderMod.Features.BlockLight.Bake;
using Vintagestory.API.Server;
using Vintagestory.Common;

namespace SheyderMod.Features.BlockLight.Patches;

[EngineBinding(ModFeature.BlockLightSun)]
[HarmonyPatch(typeof(ChunkIlluminator), "UpdateSunLight")]
internal static class SunKickPatch
{
	private static readonly AccessTools.FieldRef<ChunkIlluminator, IChunkProvider> ChunkProvider = AccessTools.FieldRefAccess<ChunkIlluminator, IChunkProvider>("chunkProvider");

	private static void Prefix(ChunkIlluminator __instance, int posX, int posY, int posZ, int oldAbsorb, int newAbsorb)
	{
		if (!BlockLightGates.DirectionalSun)
		{
			return;
		}
		try
		{
			BlockLightRuntime current = BlockLightRuntime.Current;
			if (current != null && current.IsClientMap(ChunkProvider(__instance)))
			{
				SunSchedule.InvalidateColumnsAt(posX, posY, posZ);
				if (Math.Max(oldAbsorb, newAbsorb) > 32)
				{
					current.Blockers.InvalidateAt(posX, posZ);
				}
			}
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightSun, e);
		}
	}
}
