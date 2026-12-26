using HarmonyLib;
using SheyderMod.Core;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.Deferred;

[EngineBinding(ModFeature.Deferred)]
[HarmonyPatch(typeof(ShaderRegistry), "LoadShader")]
internal static class DeferredShaderPatch
{
	private const string Define = "#define SHEYDER_DEFERRED 1\r\n";

	private const string DlForwardDefine = "#define SHEYDER_DL_FORWARD 1\r\n";

	internal static bool InjectDefine;

	[HarmonyPostfix]
	internal static void Postfix(ShaderProgram program, EnumShaderType shaderType)
	{
		if (!InjectDefine || program == null)
		{
			return;
		}
		string passName = program.PassName;
		if (passName == "chunktransparent")
		{
			if (shaderType == EnumShaderType.FragmentShader && EngineCompat.IsAvailable(ModFeature.ShadowTransparentReceivers))
			{
				Shader fragmentShader = program.FragmentShader;
				if (fragmentShader != null)
				{
					fragmentShader.PrefixCode += "#define SHEYDER_DL_FORWARD 1\r\n";
				}
			}
		}
		else if (!(passName != "chunkopaque") || !(passName != "chunktopsoil") || !(passName != "entityanimated") || !(passName != "standard") || !(passName != "instanced"))
		{
			Shader shader = shaderType switch
			{
				EnumShaderType.FragmentShader => program.FragmentShader, 
				EnumShaderType.VertexShader => program.VertexShader, 
				_ => null, 
			};
			if (shader != null)
			{
				shader.PrefixCode += "#define SHEYDER_DEFERRED 1\r\n";
			}
		}
	}
}
