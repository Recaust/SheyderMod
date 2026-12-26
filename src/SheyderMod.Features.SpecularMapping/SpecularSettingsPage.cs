using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;

namespace SheyderMod.Features.SpecularMapping;

public class SpecularSettingsPage : GuiInterface
{
	private const int ScaleStrength = 100;

	public override string EffectName => "Specular";

	public override string Description => "Enables reflected light on surfaces.";

	public override bool Enabled
	{
		get
		{
			return _cfg.Specular.Enabled;
		}
		set
		{
			_cfg.Specular.Enabled = value;
			_onChanged(_cfg);
		}
	}

	public SpecularSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	protected override void ResetToDefaults()
	{
		_cfg.Specular = new SpecularConfig();
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		SpecularConfig specular = _cfg.Specular;
		SpecularConfig specularConfig = new SpecularConfig();
		y = Row(c, y, "Strength", (int)Math.Round(specular.Strength * 100f), 0, 100, 1, 100, "F2", (int v) =>
		{
			_cfg.Specular.Strength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(specularConfig.Strength * 100f));
		y = Row(c, y, "Lamp strength", (int)Math.Round(specular.LampStrength * 100f), 0, (int)Math.Round(200.0), 1, 100, "F2", (int v) =>
		{
			_cfg.Specular.LampStrength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(specularConfig.LampStrength * 100f));
		y = Toggle(c, y, "Prefer factory maps", specular.PrioritizeFactoryMaps, (bool on) =>
		{
			_cfg.Specular.PrioritizeFactoryMaps = on;
			_onChanged(_cfg);
		});
	}
}
