using System.Collections.Generic;
using HarmonyLib;
using SheyderMod.Core;
using Vintagestory.GameContent.Mechanics;

namespace SheyderMod.Features.MechShadows;

[EngineBinding(ModFeature.MechShadows)]
internal static class MechRendererAccess
{
	private static readonly AccessTools.FieldRef<MechNetworkRenderer, List<MechBlockRenderer>> SubRenderersRef = AccessTools.FieldRefAccess<MechNetworkRenderer, List<MechBlockRenderer>>("MechBlockRenderer");

	internal static bool Available => EngineCompat.IsAvailable(ModFeature.MechShadows);

	internal static List<MechBlockRenderer> SubRenderers(MechNetworkRenderer renderer)
	{
		return SubRenderersRef(renderer);
	}
}
