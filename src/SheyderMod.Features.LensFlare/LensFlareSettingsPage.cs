using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;

namespace SheyderMod.Features.LensFlare;

public class LensFlareSettingsPage : GuiInterface
{
	public override string EffectName => "LensFlare";

	public override string Description => "Creates a Lens Flare that is visible when the sun is on screen.";

	public override bool Enabled
	{
		get
		{
			return _cfg.LensFlare.Enabled;
		}
		set
		{
			_cfg.LensFlare.Enabled = value;
			_onChanged(_cfg);
		}
	}

	public LensFlareSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	protected override void ResetToDefaults()
	{
		_cfg.LensFlare = new LensFlareConfig();
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		LensFlareConfig lensFlare = _cfg.LensFlare;
		LensFlareConfig lensFlareConfig = new LensFlareConfig();
		y = Row(c, y, "Brightness", (int)Math.Round(lensFlare.Brightness * 100f), 0, 500, 5, 100, "F2", (int v) =>
		{
			_cfg.LensFlare.Brightness = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(lensFlareConfig.Brightness * 100f));
		y = Row(c, y, "Streak Brightness", (int)Math.Round(lensFlare.StreakBrightness * 100f), 0, 300, 5, 100, "F2", (int v) =>
		{
			_cfg.LensFlare.StreakBrightness = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(lensFlareConfig.StreakBrightness * 100f));
		y = Row(c, y, "Point Brightness", (int)Math.Round(lensFlare.PointBrightness * 100f), 0, 300, 5, 100, "F2", (int v) =>
		{
			_cfg.LensFlare.PointBrightness = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(lensFlareConfig.PointBrightness * 100f));
		y = Row(c, y, "Streak Length", (int)Math.Round(lensFlare.StreakLength * 100f), 10, 300, 5, 100, "F2", (int v) =>
		{
			_cfg.LensFlare.StreakLength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(lensFlareConfig.StreakLength * 100f));
		y = Row(c, y, "Color Stop 1", (int)Math.Round(lensFlare.ColorMid1 * 100f), 0, 100, 1, 100, "F2", (int v) =>
		{
			_cfg.LensFlare.ColorMid1 = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(lensFlareConfig.ColorMid1 * 100f));
		y = Row(c, y, "Color Stop 2", (int)Math.Round(lensFlare.ColorMid2 * 100f), 0, 100, 1, 100, "F2", (int v) =>
		{
			_cfg.LensFlare.ColorMid2 = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(lensFlareConfig.ColorMid2 * 100f));
	}
}
