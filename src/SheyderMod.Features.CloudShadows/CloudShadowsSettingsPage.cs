using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.CloudShadows;

public class CloudShadowsSettingsPage : GuiInterface
{
	private const int Scale = 100;

	public override string EffectName => "Cloud Shadows";

	public override string Description => "Clouds cast shadows. Needs deferred to be enabled .";

	public override bool Enabled
	{
		get
		{
			if (_cfg.CloudShadows.Enabled)
			{
				return DeferredReady(_cfg);
			}
			return false;
		}
		set
		{
			if (DeferredReady(_cfg))
			{
				_cfg.CloudShadows.Enabled = value;
				_onChanged(_cfg);
			}
		}
	}

	public CloudShadowsSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	private static bool DeferredReady(ConfigLoader cfg)
	{
		if (cfg.Deferred.Usable)
		{
			return ClientSettings.SSAOQuality > 0;
		}
		return false;
	}

	protected override void ResetToDefaults()
	{
		bool enabled = _cfg.CloudShadows.Enabled;
		_cfg.CloudShadows = new CloudShadowsConfig
		{
			Enabled = enabled
		};
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		CloudShadowsConfig cloudShadows = _cfg.CloudShadows;
		CloudShadowsConfig cloudShadowsConfig = new CloudShadowsConfig();
		y = Row(c, y, "Strength", Steps(cloudShadows.Strength), 0, 100, 5, 100, "F2", (int v) =>
		{
			_cfg.CloudShadows.Strength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, Steps(cloudShadowsConfig.Strength));
		if (SheyderModSystem.Debug)
		{
			y = Toggle(c, y, "Debug: transmittance", cloudShadows.Debug, (bool on) =>
			{
				_cfg.CloudShadows.Debug = on;
				_onChanged(_cfg);
			});
		}
	}

	private static int Steps(float value)
	{
		return (int)Math.Round(value * 100f);
	}
}
