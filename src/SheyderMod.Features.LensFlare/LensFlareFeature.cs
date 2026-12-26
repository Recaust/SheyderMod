using System;
using System.Collections.Generic;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;

namespace SheyderMod.Features.LensFlare;

public sealed class LensFlareFeature(ICoreClientAPI api, Func<ConfigLoader> getConfig) : IModFeature, IDisposable, IUniformSource, IPostEffect
{
	private readonly ICoreClientAPI _capi = api;

	private readonly Func<ConfigLoader> _getConfig = getConfig;

	private const int PostOrder = 400;

	private PostStep[]? _steps;

	private bool _active;

	private static readonly EnumShaderProgram[] TargetPrograms = new EnumShaderProgram[1] { EnumShaderProgram.Final };

	public string Id => "lensflare";

	public GuiInterface? Page => null;

	public IReadOnlyList<PostStep> Steps
	{
		get
		{
			PostStep[] array = _steps;
			if (array == null)
			{
				PostStep[] array2 = new PostStep[1]
				{
					new PostStep(PostSlot.FinalComposition, 400, BindSunToFinal)
				};
				PostStep[] array3 = array2;
				_steps = array2;
				array = array3;
			}
			return array;
		}
	}

	public EnumShaderProgram[] Targets => TargetPrograms;

	public bool IsEnabled(ConfigLoader c)
	{
		return c.LensFlare.Enabled;
	}

	public void Register(ModContext ctx)
	{
		ctx.Post.Register(this, Id);
	}

	public void Dispose()
	{
	}

	private void BindSunToFinal(RenderScope scope)
	{
		if (!_active)
		{
			return;
		}
		IShaderProgram engineShader = _capi.Render.GetEngineShader(EnumShaderProgram.Final);
		DefaultShaderUniforms shaderUniforms = _capi.Render.ShaderUniforms;
		if (engineShader == null || shaderUniforms == null || !ConflictReport.Supports(Id, engineShader))
		{
			return;
		}
		engineShader.Use();
		try
		{
			engineShader.Uniform("sunPosScreenIn", shaderUniforms.SunPositionScreen);
			engineShader.Uniform("sunPos3dIn", shaderUniforms.SunPosition3D);
			engineShader.Uniform("playerViewVector", shaderUniforms.PlayerViewVector);
		}
		finally
		{
			engineShader.Stop();
		}
	}

	public void WritePerFrame(IShaderProgram prog, EnumShaderProgram which, Provider frame, float envelope)
	{
		_active = envelope > 0f;
		prog.Uniform("lf_Intensity", envelope);
		prog.Uniform("lf_SunOcclusion", _capi.Render.ShaderUniforms.SunSpecularIntensity);
		prog.Uniform("lf_CloudFade", frame.SunVisibility);
	}

	public void WriteStatic(IShaderProgram prog, EnumShaderProgram which, Provider frame)
	{
		LensFlareConfig lensFlare = _getConfig().LensFlare;
		prog.Uniform("lf_Brightness", lensFlare.Brightness);
		prog.Uniform("lf_StreakBrightness", lensFlare.StreakBrightness);
		prog.Uniform("lf_PointBrightness", lensFlare.PointBrightness);
		prog.Uniform("lf_StreakLen", lensFlare.StreakLength);
		prog.Uniform("lf_ColorMid1", lensFlare.ColorMid1);
		prog.Uniform("lf_ColorMid2", lensFlare.ColorMid2);
		prog.Uniform("lf_TintCenter", lensFlare.TintCenter);
		prog.Uniform("lf_TintMid", lensFlare.TintMid);
		prog.Uniform("lf_TintEdge", lensFlare.TintEdge);
	}
}
