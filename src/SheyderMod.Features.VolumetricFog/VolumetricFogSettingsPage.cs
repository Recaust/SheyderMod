using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;

namespace SheyderMod.Features.VolumetricFog;

public class VolumetricFogSettingsPage : GuiInterface
{
	public override string EffectName => "VolumetricFog";

	public override string Description => "Casts 3D fog that reacts to light. Supports different settings like only im rooms or a specific density during the morning with less in the noon to maintain clearity.Also supports noise in the fog that only appears in woods to make the fog more noticable in dense woods while having a clearer less washed out image when in open fields.";

	public override bool Enabled
	{
		get
		{
			if (_cfg.VolumetricFog.Enabled)
			{
				return ShadowsOn();
			}
			return false;
		}
		set
		{
			bool flag = value && ShadowsOn();
			_cfg.VolumetricFog.Enabled = flag;
			if (flag)
			{
				_cfg.WorldFog.Enabled = false;
			}
			_onChanged(_cfg);
		}
	}

	private bool NoiseOn
	{
		get
		{
			if (_cfg.VolumetricFog.NoiseEnabled)
			{
				return _cfg.VolumetricFog.StandardFogEnabled;
			}
			return false;
		}
	}

	private bool GlassMainOn
	{
		get
		{
			if (_cfg.SunShadows.Enabled)
			{
				return _cfg.SunShadows.ColoredGlass;
			}
			return false;
		}
	}

	public VolumetricFogSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	private bool ShadowsOn()
	{
		return capi.Settings.Int.Get("shadowMapQuality", 0) > 0;
	}

	private double GlassToggle(GuiElementContainer c, double y, string label, bool own, Action<bool> set)
	{
		GuiElementSwitch sw = null;
		y = Toggle(c, y, label, own && GlassMainOn, (bool on) =>
		{
			if (GlassMainOn)
			{
				set(on);
				_onChanged(_cfg);
			}
			else
			{
				sw?.SetValue(on: false);
			}
		}, out sw);
		return y;
	}

	protected override void ResetToDefaults()
	{
		_cfg.VolumetricFog = new VolumetricFogConfig();
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		VolumetricFogConfig volumetricFog = _cfg.VolumetricFog;
		VolumetricFogConfig volumetricFogConfig = new VolumetricFogConfig();
		y = Category(c, y, "General");
		GuiElementSwitch noiseSwitch = null;
		y = Toggle(c, y, "Standard fog", volumetricFog.StandardFogEnabled, (bool on) =>
		{
			_cfg.VolumetricFog.StandardFogEnabled = on;
			_onChanged(_cfg);
			noiseSwitch?.SetValue(NoiseOn);
		});
		y = Row(c, y, "Brightness", Math.Clamp((int)Math.Round(volumetricFog.Brightness * 100f), 100, 400), 100, 400, 1, 100, "F2", (int v) =>
		{
			_cfg.VolumetricFog.Brightness = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.Brightness * 100f));
		y = Row(c, y, "Morning density", Math.Clamp((int)Math.Round(volumetricFog.Density * 10000f), 0, 1000), 0, 1000, 1, 10000, "F4", (int v) =>
		{
			_cfg.VolumetricFog.Density = (float)v / 10000f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.Density * 10000f));
		y = Row(c, y, "Noon density", Math.Clamp((int)Math.Round(volumetricFog.NoonDensity * 10000f), 0, 1000), 0, 1000, 1, 10000, "F4", (int v) =>
		{
			_cfg.VolumetricFog.NoonDensity = (float)v / 10000f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.NoonDensity * 10000f));
		y = Row(c, y, "Evening density", Math.Clamp((int)Math.Round(volumetricFog.EveningDensity * 10000f), 0, 1000), 0, 1000, 1, 10000, "F4", (int v) =>
		{
			_cfg.VolumetricFog.EveningDensity = (float)v / 10000f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.EveningDensity * 10000f));
		y = Row(c, y, "Max fog depth", Math.Clamp((int)Math.Round(volumetricFog.MaxFogDepth), 0, 64), 0, 64, 1, 1, "F0", (int v) =>
		{
			_cfg.VolumetricFog.MaxFogDepth = v;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.MaxFogDepth));
		y = Row(c, y, "Open land fog", Math.Clamp((int)Math.Round(volumetricFog.OpenLandFog * 100f), 0, 100), 0, 100, 1, 100, "F2", (int v) =>
		{
			_cfg.VolumetricFog.OpenLandFog = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.OpenLandFog * 100f));
		y = Row(c, y, "Forward scattering", Math.Clamp((int)Math.Round(volumetricFog.ForwardScattering * 100f), 0, 90), 0, 90, 1, 100, "F2", (int v) =>
		{
			_cfg.VolumetricFog.ForwardScattering = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.ForwardScattering * 100f));
		y = Row(c, y, "Fog start", Math.Clamp((int)Math.Round(volumetricFog.FogStart), 0, 128), 0, 128, 1, 1, "F0", (int v) =>
		{
			_cfg.VolumetricFog.FogStart = v;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.FogStart));
		y = Row(c, y, "Ray smoothing", Math.Clamp((int)Math.Round(volumetricFog.Smoothing * 100f), 0, 800), 0, 800, 1, 100, "F2", (int v) =>
		{
			_cfg.VolumetricFog.Smoothing = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.Smoothing * 100f));
		y = Row(c, y, "Steps", volumetricFog.StepCount, 1, 32, 1, 1, "F0", (int v) =>
		{
			_cfg.VolumetricFog.StepCount = v;
			_onChanged(_cfg);
			return true;
		}, volumetricFogConfig.StepCount);
		if (SheyderModSystem.Debug)
		{
			y = Toggle(c, y, "Debug: land map", volumetricFog.DebugLandMap, (bool on) =>
			{
				_cfg.VolumetricFog.DebugLandMap = on;
				_onChanged(_cfg);
			});
		}
		y = Row(c, y, "Storm tint", Math.Clamp((int)Math.Round(volumetricFog.StormTintStrength * 100f), 0, 100), 0, 100, 1, 100, "F2", (int v) =>
		{
			_cfg.VolumetricFog.StormTintStrength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.StormTintStrength * 100f));
		y = Category(c, y, "Noise");
		y = Toggle(c, y, "Enabled", NoiseOn, (bool on) =>
		{
			if (_cfg.VolumetricFog.StandardFogEnabled)
			{
				_cfg.VolumetricFog.NoiseEnabled = on;
				_onChanged(_cfg);
			}
			noiseSwitch?.SetValue(NoiseOn);
		}, out noiseSwitch);
		y = Row(c, y, "Strength", Math.Clamp((int)Math.Round(volumetricFog.NoiseStrength * 100f), 0, 200), 0, 200, 1, 100, "F2", (int v) =>
		{
			_cfg.VolumetricFog.NoiseStrength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.NoiseStrength * 100f));
		y = Row(c, y, "Density", Math.Clamp((int)Math.Round(volumetricFog.NoiseDensity * 10000f), 100, 500), 100, 500, 1, 10000, "F4", (int v) =>
		{
			_cfg.VolumetricFog.NoiseDensity = (float)v / 10000f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.NoiseDensity * 10000f));
		y = Row(c, y, "Size", Math.Clamp((int)Math.Round(volumetricFog.NoiseSize * 4f) * 25, 25, 3200), 25, 3200, 25, 100, "F2", (int v) =>
		{
			_cfg.VolumetricFog.NoiseSize = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.NoiseSize * 100f));
		y = Row(c, y, "Sun stretch", Math.Clamp((int)Math.Round(volumetricFog.NoiseSunStretch * 10f), 10, 80), 10, 80, 1, 10, "F1", (int v) =>
		{
			_cfg.VolumetricFog.NoiseSunStretch = (float)v / 10f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.NoiseSunStretch * 10f));
		y = Row(c, y, "Radius", Math.Clamp((int)Math.Round(volumetricFog.NoiseRadius * 2f) * 5, 5, 320), 5, 320, 5, 10, "F1", (int v) =>
		{
			_cfg.VolumetricFog.NoiseRadius = (float)v / 10f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.NoiseRadius * 10f));
		y = Row(c, y, "Height", Math.Clamp((int)Math.Round(volumetricFog.NoiseHeight), 1, 32), 1, 32, 1, 1, "F0", (int v) =>
		{
			_cfg.VolumetricFog.NoiseHeight = v;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.NoiseHeight));
		y = Row(c, y, "Steps", Math.Clamp(volumetricFog.NoiseStepCount, 2, 64), 2, 64, 1, 1, "F0", (int v) =>
		{
			_cfg.VolumetricFog.NoiseStepCount = v;
			_onChanged(_cfg);
			return true;
		}, volumetricFogConfig.NoiseStepCount);
		y = Category(c, y, "Rooms");
		y = Toggle(c, y, "Enabled", volumetricFog.RoomsEnabled, (bool on) =>
		{
			_cfg.VolumetricFog.RoomsEnabled = on;
			_onChanged(_cfg);
		});
		y = Row(c, y, "Morning density", Math.Clamp((int)Math.Round(volumetricFog.RoomDensity * 10000f), 0, 2000), 0, 2000, 1, 10000, "F4", (int v) =>
		{
			_cfg.VolumetricFog.RoomDensity = (float)v / 10000f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.RoomDensity * 10000f));
		y = Row(c, y, "Noon density", Math.Clamp((int)Math.Round(volumetricFog.RoomNoonDensity * 10000f), 0, 2000), 0, 2000, 1, 10000, "F4", (int v) =>
		{
			_cfg.VolumetricFog.RoomNoonDensity = (float)v / 10000f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.RoomNoonDensity * 10000f));
		y = Row(c, y, "Evening density", Math.Clamp((int)Math.Round(volumetricFog.RoomEveningDensity * 10000f), 0, 2000), 0, 2000, 1, 10000, "F4", (int v) =>
		{
			_cfg.VolumetricFog.RoomEveningDensity = (float)v / 10000f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.RoomEveningDensity * 10000f));
		y = Row(c, y, "Brightness", Math.Clamp((int)Math.Round(volumetricFog.RoomBrightness * 100f), 100, 400), 100, 400, 1, 100, "F2", (int v) =>
		{
			_cfg.VolumetricFog.RoomBrightness = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.RoomBrightness * 100f));
		y = Row(c, y, "Steps", Math.Clamp(volumetricFog.RoomStepCount, 2, 64), 2, 64, 1, 1, "F0", (int v) =>
		{
			_cfg.VolumetricFog.RoomStepCount = v;
			_onChanged(_cfg);
			return true;
		}, volumetricFogConfig.RoomStepCount);
		if (SheyderModSystem.Debug)
		{
			y = Toggle(c, y, "Debug: room mask", volumetricFog.DebugRoomMask, (bool on) =>
			{
				_cfg.VolumetricFog.DebugRoomMask = on;
				_onChanged(_cfg);
			});
		}
		y = Category(c, y, "Colored glass (needs to be turned on in Sun Shadows first)");
		y = GlassToggle(c, y, "Standard fog", volumetricFog.StandardColoredGlass, (bool on) =>
		{
			_cfg.VolumetricFog.StandardColoredGlass = on;
		});
		y = GlassToggle(c, y, "Room fog", volumetricFog.RoomColoredGlass, (bool on) =>
		{
			_cfg.VolumetricFog.RoomColoredGlass = on;
		});
		y = Row(c, y, "Saturation", Math.Clamp((int)Math.Round(volumetricFog.ColoredGlassSaturation * 2f), 2, 64), 2, 64, 1, 2, "F1", (int v) =>
		{
			_cfg.VolumetricFog.ColoredGlassSaturation = (float)v / 2f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(volumetricFogConfig.ColoredGlassSaturation * 2f));
	}
}
