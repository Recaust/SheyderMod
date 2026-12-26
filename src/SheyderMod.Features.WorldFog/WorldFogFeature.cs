using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SheyderMod.Features.WorldFog;

public sealed class WorldFogFeature(ICoreClientAPI api, Func<ConfigLoader> getConfig) : IModFeature, IDisposable, IUniformSource
{
	private readonly ICoreClientAPI _capi = api;

	private readonly Func<ConfigLoader> _getConfig = getConfig;

	private static readonly EnumShaderProgram[] TargetPrograms = new EnumShaderProgram[5]
	{
		EnumShaderProgram.Chunkopaque,
		EnumShaderProgram.Chunktransparent,
		EnumShaderProgram.Chunktopsoil,
		EnumShaderProgram.Chunkliquid,
		EnumShaderProgram.Entityanimated
	};

	private readonly Vec3f _colSun = new Vec3f(1f, 0.9f, 0.3f);

	private readonly Vec3f _colOpp = new Vec3f(0.3f, 0.4f, 0.62f);

	private readonly Vec3f _sunAz = new Vec3f(1f, 0f, 0f);

	private float _colorUpdateAccum;

	private const float ColorUpdateInterval = 0.05f;

	public string Id => "worldfog";

	public GuiInterface? Page => null;

	public EnumShaderProgram[] Targets => TargetPrograms;

	public bool IsEnabled(ConfigLoader c)
	{
		return c.WorldFog.Enabled;
	}

	public void Register(ModContext ctx)
	{
	}

	public void Dispose()
	{
	}

	public void PrepareFrame(float dt, Provider frame, float envelope)
	{
		_colorUpdateAccum += dt;
		if (_colorUpdateAccum >= 0.05f)
		{
			_colorUpdateAccum = 0f;
			UpdateFogColors();
		}
	}

	public void WritePerFrame(IShaderProgram prog, EnumShaderProgram which, Provider frame, float envelope)
	{
		prog.Uniform("wf_ColSun", _colSun);
		prog.Uniform("wf_ColOpp", _colOpp);
		prog.Uniform("wf_SunAz", _sunAz);
		prog.Uniform("wf_Intensity", envelope);
	}

	public void WriteStatic(IShaderProgram prog, EnumShaderProgram which, Provider frame)
	{
		WorldFogConfig worldFog = _getConfig().WorldFog;
		float num = Math.Max(worldFog.FadeStart + 1f, worldFog.FadeEnd);
		float value = 3f / Math.Max(1f, num - worldFog.FadeStart);
		float value2 = 1f + 4f * GameMath.Clamp(worldFog.SunScatter, 0f, 1f);
		prog.Uniform("wf_Density", worldFog.Density);
		prog.Uniform("wf_FadeStart", worldFog.FadeStart);
		prog.Uniform("wf_FallOff", value);
		prog.Uniform("wf_SunScatterExp", value2);
		prog.Uniform("wf_Saturation", worldFog.Saturation);
	}

	private static float Luma(float r, float g, float b)
	{
		return r * 0.2126f + g * 0.7152f + b * 0.0722f;
	}

	private void UpdateFogColors()
	{
		try
		{
			IClientGameCalendar clientGameCalendar = _capi.World?.Calendar;
			if (clientGameCalendar == null)
			{
				return;
			}
			Vec3f sunPositionNormalized = clientGameCalendar.SunPositionNormalized;
			float num = sunPositionNormalized?.Y ?? 0.4f;
			Vec4f vec4f = _capi.Ambient?.BlendedFogColor;
			float num2 = vec4f?.X ?? 0.55f;
			float num3 = vec4f?.Y ?? 0.62f;
			float num4 = vec4f?.Z ?? 0.72f;
			Vec3f sunColor = clientGameCalendar.SunColor;
			float num5 = ((sunColor != null) ? sunColor.X : 1f);
			float num6 = ((sunColor != null) ? sunColor.Y : 0.85f);
			float num7 = ((sunColor != null) ? sunColor.Z : 0.6f);
			float val = 1f - GameMath.Clamp(num / 0.3f, 0f, 1f);
			float num8 = Math.Max(GameMath.Clamp(clientGameCalendar.SunsetMod, 0f, 1f), val);
			float num9 = 0.2f + 0.8f * GameMath.Clamp(clientGameCalendar.DayLightStrength, 0f, 1f);
			float num10 = Luma(num2, num3, num4);
			float num11 = num10 + (num2 - num10) * 1.7f;
			float num12 = num10 + (num3 - num10) * 1.7f;
			float num13 = num10 + (num4 - num10) * 1.7f;
			float num14 = num9 * (1f + 0.25f * num8);
			_colSun.X = GameMath.Clamp((num11 + (num5 - num11) * 0.55f) * (1f + 0.35f * num8) * num14, 0f, 1f);
			_colSun.Y = GameMath.Clamp((num12 + (num6 - num12) * 0.55f) * (1f + 0.05f * num8) * num14, 0f, 1f);
			_colSun.Z = GameMath.Clamp((num13 + (num7 - num13) * 0.55f) * (1f - 0.25f * num8) * num14, 0f, 1f);
			float num15 = num11 * 0.7f;
			float num16 = num12 * 0.82f;
			float num17 = num13 * 1.2f;
			float num18 = Luma(num15, num16, num17);
			float num19 = num9 * (1f - 0.35f * num8);
			_colOpp.X = GameMath.Clamp((num18 + (num15 - num18) * 1.25f) * num19, 0f, 1f);
			_colOpp.Y = GameMath.Clamp((num18 + (num16 - num18) * 1.25f) * num19, 0f, 1f);
			_colOpp.Z = GameMath.Clamp((num18 + (num17 - num18) * 1.25f) * num19, 0f, 1f);
			if (sunPositionNormalized != null)
			{
				float x = sunPositionNormalized.X;
				float z = sunPositionNormalized.Z;
				float num20 = (float)Math.Sqrt(x * x + z * z);
				if (num20 > 0.0001f)
				{
					_sunAz.X = x / num20;
					_sunAz.Y = 0f;
					_sunAz.Z = z / num20;
				}
			}
		}
		catch
		{
		}
	}
}
