using System;
using SheyderMod.Core;
using SheyderMod.Features.SpecularMapping;
using SheyderMod.Features.SubSurface;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.Bloom;

public class BloomSettingsPage : GuiInterface
{
	public override string EffectName => "Bloom";

	public override string Description => "Replaces engine Bloom. Needs the game's Bloom setting to be on. Affects bright spots that are affected by specular and SubSurfaceScattering.";

	private static bool VanillaBloomOn => ClientSettings.Bloom;

	public override bool Enabled
	{
		get
		{
			if (_cfg.Bloom.Enabled)
			{
				return VanillaBloomOn;
			}
			return false;
		}
		set
		{
			_cfg.Bloom.Enabled = value && VanillaBloomOn;
			_onChanged(_cfg);
		}
	}

	public BloomSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	protected override void ResetToDefaults()
	{
		_cfg.Bloom = new BloomConfig();
		_cfg.SubSurface.BloomScale = new SubSurfaceConfig().BloomScale;
		_cfg.Specular.BloomScale = new SpecularConfig().BloomScale;
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		BloomConfig bloom = _cfg.Bloom;
		BloomConfig bloomConfig = new BloomConfig();
		y = Row(c, y, "Threshold", (int)Math.Round(bloom.Threshold * 100f), 0, 100, 1, 100, "F2", (int v) =>
		{
			_cfg.Bloom.Threshold = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(bloomConfig.Threshold * 100f));
		y = Row(c, y, "Intensity", (int)Math.Round(bloom.Intensity * 100f), 0, 300, 1, 100, "F2", (int v) =>
		{
			_cfg.Bloom.Intensity = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(bloomConfig.Intensity * 100f));
		y = Row(c, y, "Radius", (int)Math.Round(bloom.Radius * 100f), 0, 400, 1, 100, "F2", (int v) =>
		{
			_cfg.Bloom.Radius = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(bloomConfig.Radius * 100f));
		SubSurfaceConfig subSurface = _cfg.SubSurface;
		SubSurfaceConfig subSurfaceConfig = new SubSurfaceConfig();
		y = Row(c, y, "Subsurface-Bloom", (int)Math.Round(subSurface.BloomScale * 100f), 0, 800, 1, 100, "F2", (int v) =>
		{
			_cfg.SubSurface.BloomScale = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(subSurfaceConfig.BloomScale * 100f));
		SpecularConfig specular = _cfg.Specular;
		SpecularConfig specularConfig = new SpecularConfig();
		y = Row(c, y, "Specular-Bloom", (int)Math.Round(specular.BloomScale * 100f), 0, 800, 1, 100, "F2", (int v) =>
		{
			_cfg.Specular.BloomScale = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(specularConfig.BloomScale * 100f));
	}
}
