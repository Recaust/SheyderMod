using System;
using HarmonyLib;
using SheyderMod.Core;
using Vintagestory.API.Common;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight.Smooth;

[EngineBinding(ModFeature.BlockLightSmoothFaces)]
[HarmonyPatch(typeof(TCTCache), "CalcBlockFaceLight")]
internal static class BlockFaceLightPatch
{
	private static readonly AccessTools.FieldRef<ChunkTesselator, int[]> _rgbsExt = AccessTools.FieldRefAccess<ChunkTesselator, int[]>("currentChunkRgbsExt");

	private static readonly AccessTools.FieldRef<ChunkTesselator, Block[]> _blocksExt = AccessTools.FieldRefAccess<ChunkTesselator, Block[]>("currentChunkBlocksExt");

	private static void Postfix(TCTCache __instance, int tileSide, int extNeibIndex3d, ref long __result)
	{
		if (!BlockLightGates.SmoothFaces || !__instance.aoAndSmoothShadows)
		{
			return;
		}
		try
		{
			if (!__instance.block.SideAo[tileSide])
			{
				int[] array = _rgbsExt(__instance.tct);
				__result = SmoothLight.Face(array, _blocksExt(__instance.tct), __instance.extIndex3d, tileSide, array[extNeibIndex3d], __instance.CurrentLightRGBByCorner);
			}
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightSmoothFaces, e);
		}
	}
}
