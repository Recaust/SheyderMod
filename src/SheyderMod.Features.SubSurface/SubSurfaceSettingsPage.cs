using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;

namespace SheyderMod.Features.SubSurface;

public class SubSurfaceSettingsPage : GuiInterface
{
	private const int ScaleStrength = 100;

	private const int ScaleSpot = 100;

	private const int ScaleColor = 100;

	public override string EffectName => "SubSurface";

	public override string Description => "Enables light to pass through thin vegetation like grass, leaves, straw roofs simulating transluency.";

	public override bool Enabled
	{
		get
		{
			return _cfg.SubSurface.Enabled;
		}
		set
		{
			_cfg.SubSurface.Enabled = value;
			_onChanged(_cfg);
		}
	}

	public SubSurfaceSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	protected override void ResetToDefaults()
	{
		_cfg.SubSurface = new SubSurfaceConfig();
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		SubSurfaceConfig subSurface = _cfg.SubSurface;
		SubSurfaceConfig subSurfaceConfig = new SubSurfaceConfig();
		y = Row(c, y, "Strength", (int)Math.Round(subSurface.Strength * 100f), 0, 300, 10, 100, "F2", (int v) =>
		{
			_cfg.SubSurface.Strength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(subSurfaceConfig.Strength * 100f));
		y = Row(c, y, "Falloff Leaves", (int)Math.Round(subSurface.SpotPower * 100f), 10, 1000, 10, 100, "F1", (int v) =>
		{
			_cfg.SubSurface.SpotPower = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(subSurfaceConfig.SpotPower * 100f));
		y = Row(c, y, "Cone Leaves", (int)Math.Round(subSurface.ConeMin * 100f), 0, 99, 1, 100, "F2", (int v) =>
		{
			_cfg.SubSurface.ConeMin = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(subSurfaceConfig.ConeMin * 100f));
		y = Row(c, y, "Cone Grass", (int)Math.Round(subSurface.ConeMinGrass * 100f), 0, 99, 1, 100, "F2", (int v) =>
		{
			_cfg.SubSurface.ConeMinGrass = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(subSurfaceConfig.ConeMinGrass * 100f));
		y = Row(c, y, "Falloff Grass", (int)Math.Round(subSurface.SpotPowerGrass * 100f), 10, 1000, 10, 100, "F1", (int v) =>
		{
			_cfg.SubSurface.SpotPowerGrass = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(subSurfaceConfig.SpotPowerGrass * 100f));
	}
}
