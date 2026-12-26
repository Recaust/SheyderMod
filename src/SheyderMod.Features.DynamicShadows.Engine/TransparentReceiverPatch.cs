using System;
using HarmonyLib;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Core;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.DynamicShadows.Engine;

[EngineBinding(ModFeature.ShadowTransparentReceivers)]
[HarmonyPatch(typeof(ShaderProgramBase), "BindTexture2D", new Type[]
{
	typeof(string),
	typeof(int),
	typeof(int)
})]
internal static class TransparentReceiverPatch
{
	internal static Action<ShaderProgram>? Feed;

	[HarmonyPostfix]
	private static void Postfix(ShaderProgramBase __instance, int textureNumber)
	{
		if (textureNumber != 0 || !(__instance is ShaderProgramChunktransparent shaderProgramChunktransparent))
		{
			return;
		}
		Action<ShaderProgram> feed = Feed;
		if (feed == null || !EngineCompat.IsAvailable(ModFeature.ShadowTransparentReceivers) || !ConflictReport.Supports("dynamicshadows", shaderProgramChunktransparent))
		{
			return;
		}
		try
		{
			feed(shaderProgramChunktransparent);
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.ShadowTransparentReceivers, e);
		}
		finally
		{
			GL.ActiveTexture((TextureUnit)(33984 + textureNumber));
		}
	}
}
