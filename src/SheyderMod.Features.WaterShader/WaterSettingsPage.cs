using System;
using SheyderMod.Core;
using SheyderMod.Features.WaterShader.EnvCubemap;
using SheyderMod.Gui;
using Vintagestory.API.Client;

namespace SheyderMod.Features.WaterShader;

public class WaterSettingsPage : GuiInterface
{
	private const int ScaleStrength = 100;

	private const int ScaleDistort = 100;

	private const int ScaleBlur = 100;

	private const int ScaleGrain = 100;

	private const int ScaleSat = 100;

	private const int ScaleEnv = 100;

	public override string EffectName => "Water SSR";

	public override string Description => "Enables Screen Space Reflections on water. Downsampling is the resolution the reflection gets rendered while steps are the overall bitrate.TAA is strongly recommended for high downsampling values as it prevents flickering. TAA gets only applied onto the reflection.";

	public override bool Enabled
	{
		get
		{
			return _cfg.Water.Enabled;
		}
		set
		{
			_cfg.Water.Enabled = value;
			_onChanged(_cfg);
		}
	}

	public WaterSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	protected override void ResetToDefaults()
	{
		_cfg.Water = new WaterConfig();
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		BuildReflectionRows(c, ref y);
		y = Note(c, y, "Adds a cubemap to the SSR to compensate for off screen detail.");
		BuildCubemapRows(c, ref y);
	}

	private void BuildReflectionRows(GuiElementContainer c, ref double y)
	{
		WaterConfig water = _cfg.Water;
		WaterConfig waterConfig = new WaterConfig();
		y = Row(c, y, "Strength", (int)Math.Round(water.Strength * 100f), 0, 300, 10, 100, "F2", (int v) =>
		{
			_cfg.Water.Strength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(waterConfig.Strength * 100f));
		y = Row(c, y, "Ray Steps", water.Steps, 2, 32, 1, 1, "F0", (int v) =>
		{
			_cfg.Water.Steps = v;
			_onChanged(_cfg);
			return true;
		}, waterConfig.Steps);
		y = Row(c, y, "Downsample", water.Downsample, 1, 8, 1, 1, "F0", (int v) =>
		{
			_cfg.Water.Downsample = v;
			_onChanged(_cfg);
			return true;
		}, waterConfig.Downsample);
		y = Row(c, y, "Distortion", (int)Math.Round(water.Distortion * 100f), 0, 500, 10, 100, "F2", (int v) =>
		{
			_cfg.Water.Distortion = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(waterConfig.Distortion * 100f));
		y = Row(c, y, "Land Saturation", (int)Math.Round(water.LandSaturation * 100f), 0, 300, 10, 100, "F2", (int v) =>
		{
			_cfg.Water.LandSaturation = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(waterConfig.LandSaturation * 100f));
		y = Row(c, y, "Blur", (int)Math.Round(water.Blur * 100f), 0, 300, 10, 100, "F2", (int v) =>
		{
			_cfg.Water.Blur = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(waterConfig.Blur * 100f));
		y = Toggle(c, y, "Temporal AA", water.Taa, (bool on) =>
		{
			_cfg.Water.Taa = on;
			_onChanged(_cfg);
		});
		y = Row(c, y, "Grain", (int)Math.Round(water.Grain * 100f), 0, 100, 1, 100, "F2", (int v) =>
		{
			_cfg.Water.Grain = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(waterConfig.Grain * 100f));
		if (SheyderModSystem.Debug)
		{
			y = Row(c, y, "Debug View", water.Debug ? 1 : 0, 0, 1, 1, 1, "F0", (int v) =>
			{
				_cfg.Water.Debug = v > 0;
				_onChanged(_cfg);
				return true;
			}, waterConfig.Debug ? 1 : 0);
		}
	}

	private void BuildCubemapRows(GuiElementContainer c, ref double y)
	{
		WaterEnvCubemapConfig cubemap = _cfg.Water.Cubemap;
		WaterEnvCubemapConfig cubemap2 = new WaterConfig().Cubemap;
		y = Toggle(c, y, "Cubemap", cubemap.Enabled, (bool on) =>
		{
			_cfg.Water.Cubemap.Enabled = on;
			_onChanged(_cfg);
		});
		y = Row(c, y, "Cubemap Res", cubemap.Resolution, 32, 512, 32, 1, "F0", (int v) =>
		{
			_cfg.Water.Cubemap.Resolution = v;
			_onChanged(_cfg);
			return true;
		}, cubemap2.Resolution);
		y = Row(c, y, "Cubemap Strength", (int)Math.Round(cubemap.Strength * 100f), 0, 100, 5, 100, "F2", (int v) =>
		{
			_cfg.Water.Cubemap.Strength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(cubemap2.Strength * 100f));
		y = Row(c, y, "Cubemap Min Dist", (int)Math.Round(cubemap.MinDistance), 4, 96, 2, 1, "F0", (int v) =>
		{
			_cfg.Water.Cubemap.MinDistance = v;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(cubemap2.MinDistance));
	}
}
