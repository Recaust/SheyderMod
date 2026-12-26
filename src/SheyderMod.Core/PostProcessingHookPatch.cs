using HarmonyLib;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Core;

[EngineBinding(ModFeature.PostProcess)]
[HarmonyPatch(typeof(ClientPlatformWindows), "RenderPostprocessingEffects")]
internal static class PostProcessingHookPatch
{
	private static void Prefix()
	{
		PostProcessHook.Active?.RunPostprocessing();
	}
}
