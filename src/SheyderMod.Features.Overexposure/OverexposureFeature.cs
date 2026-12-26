using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.Overexposure;

public sealed class OverexposureFeature(ICoreClientAPI api, Func<ConfigLoader> getConfig) : IModFeature, IDisposable, IUniformSource
{
	private readonly ICoreClientAPI _capi = api;

	private readonly Func<ConfigLoader> _getConfig = getConfig;

	private static readonly EnumShaderProgram[] TargetPrograms = new EnumShaderProgram[2]
	{
		EnumShaderProgram.Chunkopaque,
		EnumShaderProgram.Chunktopsoil
	};

	private static readonly string[] NamedPrograms = new string[1] { "instanced" };

	private const float WarmR = 1f;

	private const float WarmG = 0.75f;

	private const float WarmB = 0.4f;

	private const float Additive = 0.75f;

	private const float FullSunHeight = 0.4f;

	private const float FogCutoff = 0.01f;

	private float _amountBase;

	public string Id => "overexposure";

	public GuiInterface? Page => null;

	public EnumShaderProgram[] Targets => TargetPrograms;

	public string[] ProgramNames => NamedPrograms;

	public bool IsEnabled(ConfigLoader c)
	{
		return c.Overexposure.Enabled;
	}

	public void Register(ModContext ctx)
	{
	}

	public void Dispose()
	{
	}

	public void PrepareFrame(float dt, Provider frame, float envelope)
	{
		_amountBase = FrameAmountBase(_getConfig().Overexposure, frame);
	}

	public void WritePerFrame(IShaderProgram prog, EnumShaderProgram which, Provider frame, float envelope)
	{
		prog.Uniform("ox_Strength", envelope * _amountBase);
	}

	public void WriteStatic(IShaderProgram prog, EnumShaderProgram which, Provider frame)
	{
		OverexposureConfig overexposure = _getConfig().Overexposure;
		float warmth = GameMath.Clamp(overexposure.Warmth, 0f, 1f);
		prog.Uniform("ox_SunBias", Bias(1f, warmth), Bias(0.75f, warmth), Bias(0.4f, warmth));
		prog.Uniform("ox_BloomFeed", Math.Max(0f, overexposure.Glare));
	}

	private static float Bias(float warm, float warmth)
	{
		return 1.75f * (1f + (warm - 1f) * warmth) - 1f;
	}

	private float FrameAmountBase(OverexposureConfig cfg, Provider frame)
	{
		if (ShaderProgramBase.shadowmapQuality <= 0)
		{
			return 0f;
		}
		if (frame.CameraInWater)
		{
			return 0f;
		}
		float num = GameMath.Clamp(frame.SunElevationSin / 0.4f, 0f, 1f);
		if (num <= 0f)
		{
			return 0f;
		}
		IAmbientManager ambient = _capi.Ambient;
		float num2 = ((ambient != null) ? Math.Max(ambient.BlendedFogDensity, Math.Abs(ambient.BlendedFlatFogDensity)) : 0f);
		float num3 = GameMath.Clamp((0.01f - num2) / 0.01f, 0f, 1f);
		if (num3 <= 0f)
		{
			return 0f;
		}
		return Math.Max(0f, cfg.Strength) * num * num3 * frame.SunVisibility;
	}
}
