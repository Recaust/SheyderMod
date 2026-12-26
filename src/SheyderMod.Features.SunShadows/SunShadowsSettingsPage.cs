using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.SunShadows;

public class SunShadowsSettingsPage : GuiInterface
{
	public override string EffectName => "Sun Shadows";

	public override string Description => "Way more optimized rendering of sun shadows that supports infinite distant shadows without any hit on performance. Turn it on you won't regret it. You will regret not turning it on.Quality of the shadows is tied to the regular vanilla shadow quality slider in the settings.";

	public override bool Enabled
	{
		get
		{
			if (_cfg.SunShadows.Enabled)
			{
				return DeferredReady(_cfg);
			}
			return false;
		}
		set
		{
			if (DeferredReady(_cfg))
			{
				_cfg.SunShadows.Enabled = value;
				_onChanged(_cfg);
			}
		}
	}

	public SunShadowsSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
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
		bool enabled = _cfg.SunShadows.Enabled;
		_cfg.SunShadows = new SunShadowsConfig
		{
			Enabled = enabled
		};
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		SunShadowsConfig sunShadows = _cfg.SunShadows;
		SunShadowsConfig sunShadowsConfig = new SunShadowsConfig();
		y = Category(c, y, "General");
		y = Toggle(c, y, "Detail shadows", sunShadows.DetailShadows, (bool on) =>
		{
			_cfg.SunShadows.DetailShadows = on;
			_onChanged(_cfg);
		});
		y = Toggle(c, y, "Distant shadows", sunShadows.DistantShadows, (bool on) =>
		{
			_cfg.SunShadows.DistantShadows = on;
			_onChanged(_cfg);
		});
		int quality = Math.Clamp(ClientSettings.ShadowMapQuality, 1, 4);
		int view = ClientSettings.ViewDistance;
		y = Row(c, y, "Detail distance (blocks)", Math.Clamp(sunShadows.DetailDistanceLevel, 0, 2), 0, 2, 1, 1, "F0", (int v) =>
		{
			_cfg.SunShadows.DetailDistanceLevel = v;
			_onChanged(_cfg);
			return true;
		}, sunShadowsConfig.DetailDistanceLevel, (int v) => ((int)SunShadowRenderer.NearRadius(_cfg.SunShadows, quality, v, FarAt(_cfg.SunShadows.MidDistanceLevel))).ToString());
		y = Row(c, y, "Mid distance (blocks)", Math.Clamp(sunShadows.MidDistanceLevel, 0, 2), 0, 2, 1, 1, "F0", (int v) =>
		{
			_cfg.SunShadows.MidDistanceLevel = v;
			_onChanged(_cfg);
			return true;
		}, sunShadowsConfig.MidDistanceLevel, (int v) => ((int)FarAt(v)).ToString());
		y = Category(c, y, "Colored glass");
		y = Toggle(c, y, "Enabled", sunShadows.ColoredGlass, (bool on) =>
		{
			_cfg.SunShadows.ColoredGlass = on;
			_onChanged(_cfg);
		});
		y = Row(c, y, "Strength", Math.Clamp((int)Math.Round(sunShadows.ColoredGlassStrength * 100f), 0, 400), 0, 400, 5, 100, "F2", (int v) =>
		{
			_cfg.SunShadows.ColoredGlassStrength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(sunShadowsConfig.ColoredGlassStrength * 100f));
		y = Row(c, y, "Saturation", Math.Clamp((int)Math.Round(sunShadows.ColoredGlassSaturation * 10f), 10, 160), 10, 160, 1, 10, "F1", (int v) =>
		{
			_cfg.SunShadows.ColoredGlassSaturation = (float)v / 10f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(sunShadowsConfig.ColoredGlassSaturation * 10f));
		if (SheyderModSystem.Debug)
		{
			y = Toggle(c, y, "Debug: colored glass", sunShadows.DebugColoredGlass, (bool on) =>
			{
				_cfg.SunShadows.DebugColoredGlass = on;
				_onChanged(_cfg);
			});
			y = Toggle(c, y, "Debug: colored glass profile", sunShadows.DebugColoredGlassProfile, (bool on) =>
			{
				_cfg.SunShadows.DebugColoredGlassProfile = on;
				_onChanged(_cfg);
			});
		}
		double FarAt(int level)
		{
			return SunShadowRenderer.FarRadius(_cfg.SunShadows, view, quality, level);
		}
	}
}
