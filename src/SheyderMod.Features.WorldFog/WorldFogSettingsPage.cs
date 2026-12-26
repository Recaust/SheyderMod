using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;

namespace SheyderMod.Features.WorldFog;

public class WorldFogSettingsPage : GuiInterface
{
	public override string EffectName => "WorldFog";

	public override string Description => "Cover distant terrain in fog. This is a cheap alternative to volumetric fog. Sunscatter defines the region that uses the color of the sun.Does this use anybode?";

	public override bool Enabled
	{
		get
		{
			return _cfg.WorldFog.Enabled;
		}
		set
		{
			_cfg.WorldFog.Enabled = value;
			if (value)
			{
				_cfg.VolumetricFog.Enabled = false;
			}
			_onChanged(_cfg);
		}
	}

	public WorldFogSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	protected override void ResetToDefaults()
	{
		_cfg.WorldFog = new WorldFogConfig();
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		WorldFogConfig worldFog = _cfg.WorldFog;
		WorldFogConfig worldFogConfig = new WorldFogConfig();
		y = Row(c, y, "Fade Start", (int)Math.Round(worldFog.FadeStart), 0, 500, 5, 1, "F0", (int v) =>
		{
			_cfg.WorldFog.FadeStart = v;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(worldFogConfig.FadeStart));
		y = Row(c, y, "Fade End", (int)Math.Round(worldFog.FadeEnd), 10, 1000, 10, 1, "F0", (int v) =>
		{
			_cfg.WorldFog.FadeEnd = Math.Max(_cfg.WorldFog.FadeStart + 1f, v);
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(worldFogConfig.FadeEnd));
		y = Row(c, y, "Density", (int)Math.Round(worldFog.Density * 100f), 0, 100, 1, 100, "F2", (int v) =>
		{
			_cfg.WorldFog.Density = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(worldFogConfig.Density * 100f));
		y = Row(c, y, "Saturation", (int)Math.Round(worldFog.Saturation * 100f), 0, 300, 5, 100, "F2", (int v) =>
		{
			_cfg.WorldFog.Saturation = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(worldFogConfig.Saturation * 100f));
		y = Row(c, y, "Sunscatter", (int)Math.Round(worldFog.SunScatter * 100f), 0, 100, 1, 100, "F2", (int v) =>
		{
			_cfg.WorldFog.SunScatter = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(worldFogConfig.SunScatter * 100f));
	}
}
