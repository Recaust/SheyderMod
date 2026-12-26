using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;

namespace SheyderMod.Features.Overexposure;

public class OverexposureSettingsPage : GuiInterface
{
	private const int Scale = 100;

	public override string EffectName => "Overexposure";

	public override string Description => "Makes the sunlight warmer in color and delivers, if wanted, a slight glow effect for bright spots. Mod specific bloom is needed to be enabled to use glare effect on sunlight.";

	public override bool Enabled
	{
		get
		{
			return _cfg.Overexposure.Enabled;
		}
		set
		{
			_cfg.Overexposure.Enabled = value;
			_onChanged(_cfg);
		}
	}

	public OverexposureSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	protected override void ResetToDefaults()
	{
		_cfg.Overexposure = new OverexposureConfig();
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		OverexposureConfig overexposure = _cfg.Overexposure;
		OverexposureConfig overexposureConfig = new OverexposureConfig();
		y = Row(c, y, "Strength", Steps(overexposure.Strength), 0, 200, 5, 100, "F2", (int v) =>
		{
			_cfg.Overexposure.Strength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, Steps(overexposureConfig.Strength));
		y = Row(c, y, "Warmth", Steps(overexposure.Warmth), 0, 100, 5, 100, "F2", (int v) =>
		{
			_cfg.Overexposure.Warmth = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, Steps(overexposureConfig.Warmth));
		y = Row(c, y, "Glare", Steps(overexposure.Glare), 0, 200, 5, 100, "F2", (int v) =>
		{
			_cfg.Overexposure.Glare = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, Steps(overexposureConfig.Glare));
	}

	private static int Steps(float value)
	{
		return (int)Math.Round(value * 100f);
	}
}
