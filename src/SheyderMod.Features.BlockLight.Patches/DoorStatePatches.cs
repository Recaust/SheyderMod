using HarmonyLib;
using SheyderMod.Core;
using SheyderMod.Features.BlockLight.Rays;
using Vintagestory.GameContent;

namespace SheyderMod.Features.BlockLight.Patches;

[EngineBinding(ModFeature.BlockLightDoors)]
[HarmonyPatch(typeof(BEBehaviorDoor))]
internal static class DoorStatePatches
{
	[HarmonyPrefix]
	[HarmonyPatch("ToggleDoorState")]
	private static void TogglePrefix(BEBehaviorDoor __instance, out bool __state)
	{
		__state = __instance.Opened;
	}

	[HarmonyPostfix]
	[HarmonyPatch("ToggleDoorState")]
	private static void TogglePostfix(BEBehaviorDoor __instance, bool __state)
	{
		KickIfMoved(__instance, __state);
	}

	[HarmonyPrefix]
	[HarmonyPatch("FromTreeAttributes")]
	private static void FromTreePrefix(BEBehaviorDoor __instance, out bool __state)
	{
		__state = __instance.Opened;
	}

	[HarmonyPostfix]
	[HarmonyPatch("FromTreeAttributes")]
	private static void FromTreePostfix(BEBehaviorDoor __instance, bool __state)
	{
		KickIfMoved(__instance, __state);
	}

	[HarmonyPostfix]
	[HarmonyPatch("OnBlockPlaced")]
	private static void PlacedPostfix(BEBehaviorDoor __instance)
	{
		if (!DoorRelight.Inactive(__instance.Api))
		{
			DoorBlockers.KickDoor(__instance);
		}
	}

	private static void KickIfMoved(BEBehaviorDoor door, bool wasOpened)
	{
		if (!DoorRelight.Inactive(door.Api) && wasOpened != door.Opened)
		{
			DoorBlockers.KickDoor(door);
		}
	}
}
