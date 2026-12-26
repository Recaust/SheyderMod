using System;
using HarmonyLib;
using SheyderMod.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace SheyderMod.Features.DynamicShadows.Engine;

[EngineBinding(ModFeature.ShadowHeldItems)]
[HarmonyPatch(typeof(EntityShapeRenderer), "RenderItem", new Type[]
{
	typeof(float),
	typeof(bool),
	typeof(ItemStack),
	typeof(AttachmentPointAndPose),
	typeof(ItemRenderInfo),
	typeof(bool)
})]
internal static class HeldItemCapturePatch
{
	internal delegate void Sink(EntityShapeRenderer holder, ItemStack stack, AttachmentPointAndPose apap, ItemRenderInfo renderInfo);

	internal static Sink? Capture;

	internal static readonly Action<EntityShapeRenderer, float, bool, bool> RenderHeldItem = AccessTools.MethodDelegate<Action<EntityShapeRenderer, float, bool, bool>>(AccessTools.Method(typeof(EntityShapeRenderer), "RenderHeldItem", new Type[3]
	{
		typeof(float),
		typeof(bool),
		typeof(bool)
	}));

	internal static readonly AccessTools.FieldRef<EntityShapeRenderer, bool> IsSpectator = AccessTools.FieldRefAccess<EntityShapeRenderer, bool>("isSpectator");

	[HarmonyPrefix]
	private static bool Prefix(EntityShapeRenderer __instance, ItemStack stack, AttachmentPointAndPose apap, ItemRenderInfo renderInfo)
	{
		Sink capture = Capture;
		if (capture == null)
		{
			return true;
		}
		try
		{
			capture(__instance, stack, apap, renderInfo);
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.ShadowHeldItems, e);
		}
		return false;
	}
}
