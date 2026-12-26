using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.ShadowColor;

public class ShadowColorSettingsPage : GuiInterface
{
	private const int Scale = 100;

	public override string EffectName => "Shadow Color";

	public override string Description => "Colors the shadows according to the weather. On a sunny bright day the shadows appear more blue-ish where when it's overcast they look more dull in color.This creates the effect of the sky actually reflecting light";

	public override bool Enabled
	{
		get
		{
			if (_cfg.ShadowColor.Enabled)
			{
				return DeferredReady(_cfg);
			}
			return false;
		}
		set
		{
			if (DeferredReady(_cfg))
			{
				_cfg.ShadowColor.Enabled = value;
				_onChanged(_cfg);
			}
		}
	}

	public ShadowColorSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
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
		bool enabled = _cfg.ShadowColor.Enabled;
		_cfg.ShadowColor = new ShadowColorConfig
		{
			Enabled = enabled
		};
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		ShadowColorConfig shadowColor = _cfg.ShadowColor;
		ShadowColorConfig shadowColorConfig = new ShadowColorConfig();
		y = Row(c, y, "Strength", Steps(shadowColor.Strength), 0, 200, 5, 100, "F2", (int v) =>
		{
			_cfg.ShadowColor.Strength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, Steps(shadowColorConfig.Strength));
		if (SheyderModSystem.Debug)
		{
			y = Toggle(c, y, "Debug: weight", shadowColor.Debug, (bool on) =>
			{
				_cfg.ShadowColor.Debug = on;
				_onChanged(_cfg);
			});
		}
	}

	private static int Steps(float value)
	{
		return (int)Math.Round(value * 100f);
	}
}
