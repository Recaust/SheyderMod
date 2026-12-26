using HarmonyLib;
using SheyderMod.Core;
using SheyderMod.Features.BlockLight.Rays;
using Vintagestory.GameContent;

namespace SheyderMod.Features.BlockLight.Patches;

[EngineBinding(ModFeature.BlockLightDoors)]
[HarmonyPatch(typeof(BEBehaviorTrapDoor))]
internal static class TrapdoorStatePatches
{
	[HarmonyPrefix]
	[HarmonyPatch("ToggleDoorState")]
	private static void TogglePrefix(BEBehaviorTrapDoor __instance, out bool __state)
	{
		__state = __instance.Opened;
	}

	[HarmonyPostfix]
	[HarmonyPatch("ToggleDoorState")]
	private static void TogglePostfix(BEBehaviorTrapDoor __instance, bool __state)
	{
		KickIfMoved(__instance, __state);
	}

	[HarmonyPrefix]
	[HarmonyPatch("FromTreeAttributes")]
	private static void FromTreePrefix(BEBehaviorTrapDoor __instance, out bool __state)
	{
		__state = __instance.Opened;
	}

	[HarmonyPostfix]
	[HarmonyPatch("FromTreeAttributes")]
	private static void FromTreePostfix(BEBehaviorTrapDoor __instance, bool __state)
	{
		KickIfMoved(__instance, __state);
	}

	[HarmonyPostfix]
	[HarmonyPatch("OnBlockPlaced")]
	private static void PlacedPostfix(BEBehaviorTrapDoor __instance)
	{
		if (!DoorRelight.Inactive(__instance.Api))
		{
			DoorBlockers.KickTrapdoor(__instance);
		}
	}

	private static void KickIfMoved(BEBehaviorTrapDoor trapdoor, bool wasOpened)
	{
		if (!DoorRelight.Inactive(trapdoor.Api) && wasOpened != trapdoor.Opened)
		{
			DoorBlockers.KickTrapdoor(trapdoor);
		}
	}
}
