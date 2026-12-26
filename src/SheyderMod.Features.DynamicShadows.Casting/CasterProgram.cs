using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.DynamicShadows.Casting;

internal static class CasterProgram
{
	internal static ShaderProgram? Compile(ICoreClientAPI capi, string name)
	{
		ShaderProgram shaderProgram = (ShaderProgram)capi.Shader.NewShaderProgram();
		shaderProgram.AssetDomain = "sheydermod";
		capi.Shader.RegisterFileShaderProgram(name, shaderProgram);
		if (shaderProgram.Compile())
		{
			return shaderProgram;
		}
		capi.Logger.Error("[SheyderMod] Shader '" + name + "' failed to compile.");
		shaderProgram.Dispose();
		return null;
	}
}
