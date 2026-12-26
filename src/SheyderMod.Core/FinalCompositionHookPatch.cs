using System;
using HarmonyLib;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Core;

[EngineBinding(ModFeature.PostProcess)]
[HarmonyPatch(typeof(ClientPlatformWindows), "RenderFinalComposition", new Type[] { })]
internal static class FinalCompositionHookPatch
{
	private static void Prefix()
	{
		PostProcessHook.Active?.RunFinalComposition();
	}
}
