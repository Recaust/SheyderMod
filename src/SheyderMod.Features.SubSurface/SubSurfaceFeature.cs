using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;

namespace SheyderMod.Features.SubSurface;

public sealed class SubSurfaceFeature(Func<ConfigLoader> getConfig) : IModFeature, IDisposable, IUniformSource
{
	private readonly Func<ConfigLoader> _getConfig = getConfig;

	private static readonly EnumShaderProgram[] TargetPrograms = new EnumShaderProgram[1] { EnumShaderProgram.Chunkopaque };

	public string Id => "subsurface";

	public GuiInterface? Page => null;

	public EnumShaderProgram[] Targets => TargetPrograms;

	public bool IsEnabled(ConfigLoader c)
	{
		return c.SubSurface.Enabled;
	}

	public void Register(ModContext ctx)
	{
	}

	public void Dispose()
	{
	}

	public void WritePerFrame(IShaderProgram prog, EnumShaderProgram which, Provider frame, float envelope)
	{
		float num = Smoothstep(-0.05f, 0.45f, frame.SunPosition3D.Y);
		float sunVisibility = frame.SunVisibility;
		float num2 = Smoothstep(0.05f, 0.25f, frame.DropShadowIntensity);
		prog.Uniform("tl_Strength", envelope * _getConfig().SubSurface.Strength);
		prog.Uniform("tl_EnvGate", num * sunVisibility * num2);
		prog.Uniform("tl_eyeOffset", frame.EyeOffset);
		prog.Uniform("tl_ShadowReach", frame.ShadowRangeFar * 0.5f);
	}

	public void WriteStatic(IShaderProgram prog, EnumShaderProgram which, Provider frame)
	{
		SubSurfaceConfig subSurface = _getConfig().SubSurface;
		prog.Uniform("tl_Power", subSurface.SpotPower);
		prog.Uniform("tl_ConeMin", subSurface.ConeMin);
		prog.Uniform("tl_ConeMinGrass", subSurface.ConeMinGrass);
		prog.Uniform("tl_PowerGrass", subSurface.SpotPowerGrass);
		prog.Uniform("tl_BloomScale", subSurface.BloomScale);
	}

	private static float Smoothstep(float edge0, float edge1, float x)
	{
		float num = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
		return num * num * (3f - 2f * num);
	}
}
