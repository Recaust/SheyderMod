using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;

namespace SheyderMod.Features.WaterRipples;

public class WaterRippleSettingsPage : GuiInterface
{
	public override string EffectName => "Water Ripples";

	public override string Description => "Surface ripples for anything in the water, which can also break up the SSR reflection.";

	public override bool Enabled
	{
		get
		{
			return _cfg.WaterRipples.Enabled;
		}
		set
		{
			_cfg.WaterRipples.Enabled = value;
			_onChanged(_cfg);
		}
	}

	public WaterRippleSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	protected override void ResetToDefaults()
	{
		_cfg.WaterRipples = new WaterRippleConfig();
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		WaterRippleConfig waterRipples = _cfg.WaterRipples;
		WaterRippleConfig waterRippleConfig = new WaterRippleConfig();
		y = Row(c, y, "Entity Intensity", (int)Math.Round(waterRipples.Intensity * 100f), 0, 2000, 5, 100, "F2", (int v) =>
		{
			_cfg.WaterRipples.Intensity = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(waterRippleConfig.Intensity * 100f));
		y = Row(c, y, "Boat Intensity", (int)Math.Round(waterRipples.BoatIntensity * 100f), 0, 300, 5, 100, "F2", (int v) =>
		{
			_cfg.WaterRipples.BoatIntensity = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(waterRippleConfig.BoatIntensity * 100f));
		y = Row(c, y, "Raft Intensity", (int)Math.Round(waterRipples.RaftIntensity * 100f), 0, 300, 5, 100, "F2", (int v) =>
		{
			_cfg.WaterRipples.RaftIntensity = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(waterRippleConfig.RaftIntensity * 100f));
		y = Row(c, y, "Fish Intensity", (int)Math.Round(waterRipples.FishIntensity * 100f), 0, 500, 5, 100, "F2", (int v) =>
		{
			_cfg.WaterRipples.FishIntensity = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(waterRippleConfig.FishIntensity * 100f));
		y = Dropdown(c, y, "Mode", new string[3] { "Surface ripples", "SSR ripples", "Surface + SSR" }, (int)waterRipples.Mode, (int i) =>
		{
			_cfg.WaterRipples.Mode = (RippleMode)i;
			_onChanged(_cfg);
		});
	}
}
