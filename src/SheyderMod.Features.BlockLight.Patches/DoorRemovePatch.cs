using System;
using HarmonyLib;
using SheyderMod.Core;
using SheyderMod.Features.BlockLight.Rays;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SheyderMod.Features.BlockLight.Patches;

[EngineBinding(ModFeature.BlockLightDoors)]
[HarmonyPatch(typeof(Block), "OnBlockRemoved")]
internal static class DoorRemovePatch
{
	private static void Prefix(Block __instance, IWorldAccessor world, BlockPos pos)
	{
		if (!BlockLightGates.DirectionalSun || world.Side != EnumAppSide.Client)
		{
			return;
		}
		try
		{
			if (__instance.GetBehavior<BlockBehaviorDoor>() != null)
			{
				DoorBlockers.KickDoor(world.BlockAccessor.GetBlockEntity(pos)?.GetBehavior<BEBehaviorDoor>());
			}
			else if (__instance.GetBehavior<BlockBehaviorTrapDoor>() != null)
			{
				DoorBlockers.KickTrapdoor(world.BlockAccessor.GetBlockEntity(pos)?.GetBehavior<BEBehaviorTrapDoor>());
			}
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightDoors, e);
		}
	}
}
