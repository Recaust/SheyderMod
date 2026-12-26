using System;
using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Core;

[EngineBinding(ModFeature.TerrainVertexShaders)]
[HarmonyPatch(typeof(ShaderRegistry), "LoadShader")]
internal static class TerrainVertexShaderPatch
{
	private const string DistantVistasModId = "distantvistas";

	private const string NoEdgeFadeDefine = "#define SM_NO_EDGE_FADE 1\r\n";

	private static readonly Func<ShaderProgram, string, HashSet<string>?, string> HandleIncludes = AccessTools.MethodDelegate<Func<ShaderProgram, string, HashSet<string>, string>>(AccessTools.Method(typeof(ShaderRegistry), "HandleIncludes"));

	internal static bool NoEdgeFade { get; private set; }

	internal static void Configure(ICoreClientAPI api)
	{
		NoEdgeFade = api.ModLoader.IsModEnabled("distantvistas");
	}

	[HarmonyPostfix]
	internal static void Postfix(ShaderProgram program, EnumShaderType shaderType)
	{
		if (shaderType != EnumShaderType.VertexShader)
		{
			return;
		}
		ICoreClientAPI api = ConflictReport.Api;
		if (api == null || program?.VertexShader == null)
		{
			return;
		}
		string passName = program.PassName;
		if (passName != "chunkopaque" && passName != "chunktopsoil")
		{
			return;
		}
		try
		{
			RestoreOwnSource(program, api);
			if (NoEdgeFade)
			{
				program.VertexShader.PrefixCode += "#define SM_NO_EDGE_FADE 1\r\n";
			}
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.TerrainVertexShaders, e);
		}
	}

	private static void RestoreOwnSource(ShaderProgram program, ICoreClientAPI api)
	{
		string passName = program.PassName;
		string text = passName + ".vsh";
		if (program.VertexShader.Code.Contains(ConflictReport.MarkerOf(text)) || !ConflictReport.IsOurs(api, passName + ".fsh"))
		{
			return;
		}
		string text2 = ConflictReport.OwnSource(api, text);
		if (text2 == null)
		{
			api.Logger.Warning("[SheyderMod] {0} comes from another mod and SheyderMod's own copy was not found; foliage in GTAO, SubSurface and the sun shadows will be wrong.", text);
			return;
		}
		program.VertexShader.Code = HandleIncludes(program, text2, null);
		if (SheyderModSystem.Debug)
		{
			api.Logger.Notification("[SheyderMod] {0}: another mod's copy replaced by SheyderMod's.", text);
		}
	}
}
