using System;
using HarmonyLib;
using SheyderMod.Core;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SheyderMod.Features.DynamicShadows.Engine;

[EngineBinding(ModFeature.ShadowDroppedItems)]
internal static class DroppedItemAccess
{
	internal static readonly AccessTools.FieldRef<EntityItemRenderer, Vec3d> LerpedPos = AccessTools.FieldRefAccess<EntityItemRenderer, Vec3d>("lerpedPos");

	internal static readonly AccessTools.FieldRef<EntityItemRenderer, float> XAngle = AccessTools.FieldRefAccess<EntityItemRenderer, float>("xangle");

	internal static readonly AccessTools.FieldRef<EntityItemRenderer, float> YAngle = AccessTools.FieldRefAccess<EntityItemRenderer, float>("yangle");

	internal static readonly AccessTools.FieldRef<EntityItemRenderer, float> ZAngle = AccessTools.FieldRefAccess<EntityItemRenderer, float>("zangle");

	internal static readonly Action<EntityItemRenderer, ItemRenderInfo, bool, float> LoadModelMatrix = AccessTools.MethodDelegate<Action<EntityItemRenderer, ItemRenderInfo, bool, float>>(AccessTools.Method(typeof(EntityItemRenderer), "LoadModelMatrix", new Type[3]
	{
		typeof(ItemRenderInfo),
		typeof(bool),
		typeof(float)
	}), null, false, null);
}
