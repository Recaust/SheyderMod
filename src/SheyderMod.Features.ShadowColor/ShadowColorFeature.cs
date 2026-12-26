using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.ShadowColor;

public sealed class ShadowColorFeature(ICoreClientAPI api, Func<ConfigLoader> getConfig) : IModFeature, IDisposable, IUniformSource
{
	private readonly ICoreClientAPI _capi = api;

	private readonly Func<ConfigLoader> _getConfig = getConfig;

	private static readonly EnumShaderProgram[] NoTargets = Array.Empty<EnumShaderProgram>();

	private static readonly string[] NamedPrograms = new string[1] { "instanced" };

	private const float HueExponentAtFullStrength = 0.4f;

	private const float CoverageClear = 0.05f;

	private const float CoverageOvercast = 0.8f;

	private const float FogClear = 0.003f;

	private const float FogOpaque = 0.012f;

	private const float SunHeightFull = 0.1f;

	private const float MinTint = 0.25f;

	private const float MaxTint = 4f;

	private const float FallbackSkyR = 0.74f;

	private const float FallbackSkyG = 0.98f;

	private const float FallbackSkyB = 1.98f;

	private const int SkyLutSize = 33;

	private const int HemisphereSamples = 32;

	private float[]? _skyLut;

	private bool _skyLutTried;

	private readonly Vec3f _tint = new Vec3f(1f, 1f, 1f);

	private bool _on;

	public string Id => "shadowcolor";

	public GuiInterface? Page => null;

	public EnumShaderProgram[] Targets => NoTargets;

	public string[] ProgramNames => NamedPrograms;

	public bool IsEnabled(ConfigLoader c)
	{
		if (c.ShadowColor.Enabled)
		{
			return c.Deferred.Usable;
		}
		return false;
	}

	public void Register(ModContext ctx)
	{
	}

	public void Dispose()
	{
	}

	public void PrepareFrame(float dt, Provider frame, float envelope)
	{
		float num = envelope * FrameAmount(_getConfig().ShadowColor, frame);
		_on = num > 0.001f;
		if (_on)
		{
			BuildTint(num, frame.SunElevationSin);
		}
	}

	public void WriteStatic(IShaderProgram prog, EnumShaderProgram which, Provider frame)
	{
		if (prog.HasUniform("sc_debug"))
		{
			ShadowColorConfig shadowColor = _getConfig().ShadowColor;
			prog.Uniform("sc_debug", (shadowColor.Enabled && shadowColor.Debug) ? 1 : 0);
		}
	}

	public void WritePerFrame(IShaderProgram prog, EnumShaderProgram which, Provider frame, float envelope)
	{
		if (prog.HasUniform("sc_on"))
		{
			prog.Uniform("sc_on", (_on && envelope > 0f) ? 1 : 0);
			prog.Uniform("sc_tint", _tint);
		}
	}

	private float FrameAmount(ShadowColorConfig cfg, Provider frame)
	{
		if (ShaderProgramBase.shadowmapQuality <= 0 || frame.CameraInWater)
		{
			return 0f;
		}
		float num = Smooth(0f, 0.1f, frame.SunElevationSin);
		if (num <= 0f)
		{
			return 0f;
		}
		float num2 = 1f - Smooth(0.05f, 0.8f, frame.SkyCoverage);
		float num3 = 1f - Smooth(0.003f, 0.012f, _capi.Ambient?.BlendedFogDensity ?? 0f);
		return Math.Max(0f, cfg.Strength) * num * num2 * num3 * frame.SunVisibility;
	}

	private void BuildTint(float amount, float sunElevationSin)
	{
		EnsureSkyLut();
		SkyColor(sunElevationSin, out var r, out var g, out var b);
		Hue(ref r, ref g, ref b);
		Vec3f ambientColor = _capi.Render.AmbientColor;
		float r2 = ambientColor?.X ?? 1f;
		float g2 = ambientColor?.Y ?? 1f;
		float b2 = ambientColor?.Z ?? 1f;
		Hue(ref r2, ref g2, ref b2);
		float y = 0.4f * amount;
		float num = MathF.Pow(r / r2, y);
		float num2 = MathF.Pow(g / g2, y);
		float num3 = MathF.Pow(b / b2, y);
		float num4 = Luma(num * r2, num2 * g2, num3 * b2);
		if (num4 > 0.0001f)
		{
			num /= num4;
			num2 /= num4;
			num3 /= num4;
		}
		_tint.Set(Math.Clamp(num, 0.25f, 4f), Math.Clamp(num2, 0.25f, 4f), Math.Clamp(num3, 0.25f, 4f));
	}

	private static void Hue(ref float r, ref float g, ref float b)
	{
		float num = Luma(r, g, b);
		if (num < 0.0001f)
		{
			r = (g = (b = 1f));
			return;
		}
		r = Math.Max(r / num, 0.05f);
		g = Math.Max(g / num, 0.05f);
		b = Math.Max(b / num, 0.05f);
	}

	private void SkyColor(float sunY, out float r, out float g, out float b)
	{
		if (_skyLut == null)
		{
			r = 0.74f;
			g = 0.98f;
			b = 1.98f;
			return;
		}
		float num = Math.Clamp((sunY + 1f) * 0.5f, 0f, 1f) * 32f;
		int num2 = Math.Min((int)num, 31);
		float num3 = num - (float)num2;
		int num4 = num2 * 3;
		int num5 = num4 + 3;
		r = _skyLut[num4] + (_skyLut[num5] - _skyLut[num4]) * num3;
		g = _skyLut[num4 + 1] + (_skyLut[num5 + 1] - _skyLut[num4 + 1]) * num3;
		b = _skyLut[num4 + 2] + (_skyLut[num5 + 2] - _skyLut[num4 + 2]) * num3;
	}

	private void EnsureSkyLut()
	{
		if (_skyLutTried)
		{
			return;
		}
		_skyLutTried = true;
		BitmapExternal bitmapExternal = null;
		try
		{
			IAsset asset = _capi.Assets.TryGet(new AssetLocation("textures/environment/sky.png"));
			if (asset == null)
			{
				return;
			}
			bitmapExternal = _capi.Render.BitmapCreateFromPng(asset.Data);
			if (bitmapExternal == null)
			{
				return;
			}
			int width = bitmapExternal.Width;
			int height = bitmapExternal.Height;
			int[] pixels = bitmapExternal.Pixels;
			float[] array = new float[99];
			for (int i = 0; i < 33; i++)
			{
				int num = Math.Min(width - 1, (int)((float)i / 32f * (float)width));
				double num2 = 0.0;
				double num3 = 0.0;
				double num4 = 0.0;
				double num5 = 0.0;
				for (int j = 0; j < 32; j++)
				{
					double num6 = ((double)j + 0.5) / 32.0;
					int num7 = Math.Min(height - 1, (int)(Math.Pow(1.0 - num6, 0.25) * (double)height));
					int num8 = pixels[num7 * width + num];
					num2 += (double)((num8 >> 16) & 0xFF) * num6;
					num3 += (double)((num8 >> 8) & 0xFF) * num6;
					num4 += (double)(num8 & 0xFF) * num6;
					num5 += num6;
				}
				array[i * 3] = (float)(num2 / num5 / 255.0);
				array[i * 3 + 1] = (float)(num3 / num5 / 255.0);
				array[i * 3 + 2] = (float)(num4 / num5 / 255.0);
			}
			_skyLut = array;
		}
		catch (Exception ex)
		{
			_capi.Logger.Warning("[SheyderMod] Shadow color: could not read sky.png (" + ex.Message + "), using the stock sky hue.");
		}
		finally
		{
			bitmapExternal?.Dispose();
		}
	}

	private static float Smooth(float edge0, float edge1, float x)
	{
		float num = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
		return num * num * (3f - 2f * num);
	}

	private static float Luma(float r, float g, float b)
	{
		return r * 0.2126f + g * 0.7152f + b * 0.0722f;
	}
}
