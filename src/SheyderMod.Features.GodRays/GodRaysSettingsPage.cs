using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.GodRays;

public class GodRaysSettingsPage : GuiInterface
{
	public override string EffectName => "GodRays";

	public override string Description => "Creates a touch softer much faster to compute God Ray effect that looks like vanilla without drawing rays when the sun is off screen. Needs the game's GodRay setting to be on.";

	private static bool VanillaGodRaysOn => ClientSettings.GodRayQuality > 0;

	public override bool Enabled
	{
		get
		{
			if (_cfg.GodRays.Enabled)
			{
				return VanillaGodRaysOn;
			}
			return false;
		}
		set
		{
			_cfg.GodRays.Enabled = value && VanillaGodRaysOn;
			_onChanged(_cfg);
		}
	}

	public GodRaysSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	protected override void ResetToDefaults()
	{
		_cfg.GodRays = new GodRaysConfig();
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		GodRaysConfig godRays = _cfg.GodRays;
		GodRaysConfig godRaysConfig = new GodRaysConfig();
		y = Row(c, y, "Exposure", Math.Clamp((int)Math.Round(godRays.Exposure * 100f), 0, 200), 0, 200, 1, 100, "F2", (int v) =>
		{
			_cfg.GodRays.Exposure = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(godRaysConfig.Exposure * 100f));
		y = Row(c, y, "Light size", Math.Clamp((int)Math.Round(godRays.LightSize * 100f), 0, 100), 0, 100, 1, 100, "F2", (int v) =>
		{
			_cfg.GodRays.LightSize = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(godRaysConfig.LightSize * 100f));
		y = Row(c, y, "Radius", Math.Clamp((int)Math.Round(godRays.Radius * 100f), 10, 200), 10, 200, 1, 100, "F2", (int v) =>
		{
			_cfg.GodRays.Radius = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(godRaysConfig.Radius * 100f));
		y = Row(c, y, "Sky glow", Math.Clamp((int)Math.Round(godRays.SkyGlow * 100f), 0, 200), 0, 200, 1, 100, "F2", (int v) =>
		{
			_cfg.GodRays.SkyGlow = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(godRaysConfig.SkyGlow * 100f));
		y = Row(c, y, "Blue tint", Math.Clamp((int)Math.Round(godRays.BlueTint * 100f), 0, 200), 0, 200, 1, 100, "F2", (int v) =>
		{
			_cfg.GodRays.BlueTint = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(godRaysConfig.BlueTint * 100f));
		y = Row(c, y, "Samples", Math.Clamp(godRays.Samples, 1, 32), 1, 32, 1, 1, "F0", (int v) =>
		{
			_cfg.GodRays.Samples = v;
			_onChanged(_cfg);
			return true;
		}, godRaysConfig.Samples);
		y = Row(c, y, "Blur", Math.Clamp((int)Math.Round(godRays.Blur * 100f), 0, 400), 0, 400, 1, 100, "F2", (int v) =>
		{
			_cfg.GodRays.Blur = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(godRaysConfig.Blur * 100f));
	}
}
