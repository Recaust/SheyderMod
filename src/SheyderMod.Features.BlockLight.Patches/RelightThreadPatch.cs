using System;
using HarmonyLib;
using SheyderMod.Core;
using SheyderMod.Features.BlockLight.Bake;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight.Patches;

[EngineBinding(ModFeature.BlockLightRelightThread)]
[HarmonyPatch(typeof(ClientSystemRelight), "OnSeperateThreadGameTick")]
internal static class RelightThreadPatch
{
	private static readonly AccessTools.FieldRef<ClientSystem, ClientMain> Game = AccessTools.FieldRefAccess<ClientSystem, ClientMain>("game");

	private static void Postfix(ClientSystemRelight __instance)
	{
		BlockLightRuntime current = BlockLightRuntime.Current;
		if (current == null)
		{
			return;
		}
		try
		{
			SunBakeRunner.ProcessClient(current, Game(__instance));
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightRelightThread, e);
		}
	}
}
