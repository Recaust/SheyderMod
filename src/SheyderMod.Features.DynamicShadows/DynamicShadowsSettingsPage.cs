using System;
using SheyderMod.Core;
using SheyderMod.Features.SpecularMapping;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.DynamicShadows;

public class DynamicShadowsSettingsPage : GuiInterface
{
	private static readonly int[] Resolutions = new int[4] { 128, 256, 512, 1024 };

	public override string EffectName => "Dynamic Shadows";

	public override string? Description => "Adds Dynamic Shadows to torches, lanterns or any other light source that has a light value";

	public override bool Enabled
	{
		get
		{
			if (_cfg.DynamicShadows.Enabled)
			{
				return DeferredReady(_cfg);
			}
			return false;
		}
		set
		{
			if (DeferredReady(_cfg))
			{
				_cfg.DynamicShadows.Enabled = value;
				_onChanged(_cfg);
			}
		}
	}

	public DynamicShadowsSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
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
		_cfg.DynamicShadows = new DynamicShadowsConfig();
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		BuildBehaviourRows(c, ref y);
		BuildQualityRows(c, ref y);
	}

	private void BuildBehaviourRows(GuiElementContainer c, ref double y)
	{
		DynamicShadowsConfig dynamicShadows = _cfg.DynamicShadows;
		DynamicShadowsConfig dynamicShadowsConfig = new DynamicShadowsConfig();
		y = Toggle(c, y, "Handheld light shadows", dynamicShadows.HandheldLightShadows, (bool on) =>
		{
			_cfg.DynamicShadows.HandheldLightShadows = on;
			_onChanged(_cfg);
		});
		y = Row(c, y, "Dynamic shadow lights", dynamicShadows.HandheldLightCount, 1, 32, 1, 1, "F0", (int v) =>
		{
			_cfg.DynamicShadows.HandheldLightCount = v;
			_onChanged(_cfg);
			return true;
		}, dynamicShadowsConfig.HandheldLightCount);
		y = Toggle(c, y, "Placed light shadows", dynamicShadows.PlacedLightShadows, (bool on) =>
		{
			_cfg.DynamicShadows.PlacedLightShadows = on;
			_onChanged(_cfg);
		});
		y = Toggle(c, y, "Grass shadows", dynamicShadows.GrassShadows, (bool on) =>
		{
			_cfg.DynamicShadows.GrassShadows = on;
			_onChanged(_cfg);
		});
		y = Toggle(c, y, "Animated shadows", dynamicShadows.AnimatedShadows, (bool on) =>
		{
			_cfg.DynamicShadows.AnimatedShadows = on;
			_onChanged(_cfg);
		});
		y = Toggle(c, y, "Player shadow", dynamicShadows.PlayerShadows, (bool on) =>
		{
			_cfg.DynamicShadows.PlayerShadows = on;
			_onChanged(_cfg);
		});
		y = Toggle(c, y, "Entity shadows", dynamicShadows.EntityShadows, (bool on) =>
		{
			_cfg.DynamicShadows.EntityShadows = on;
			_onChanged(_cfg);
		});
		y = Toggle(c, y, "Item shadows", dynamicShadows.ItemShadows, (bool on) =>
		{
			_cfg.DynamicShadows.ItemShadows = on;
			_onChanged(_cfg);
		});
		if (SheyderModSystem.Debug)
		{
			y = Toggle(c, y, "Debug (profile log)", dynamicShadows.DebugProfileLog, (bool on) =>
			{
				_cfg.DynamicShadows.DebugProfileLog = on;
				_onChanged(_cfg);
			});
			y = Toggle(c, y, "Debug (unshadowed light)", dynamicShadows.DebugUnshadowedLight, (bool on) =>
			{
				_cfg.DynamicShadows.DebugUnshadowedLight = on;
				_onChanged(_cfg);
			});
		}
	}

	private void BuildQualityRows(GuiElementContainer c, ref double y)
	{
		DynamicShadowsConfig dynamicShadows = _cfg.DynamicShadows;
		DynamicShadowsConfig dynamicShadowsConfig = new DynamicShadowsConfig();
		y = Row(c, y, "Cull radius (blocks)", Math.Clamp(dynamicShadows.RadiusBlocks, 32, 384), 32, 384, 2, 1, "F0", (int v) =>
		{
			_cfg.DynamicShadows.RadiusBlocks = v;
			_onChanged(_cfg);
			return true;
		}, dynamicShadowsConfig.RadiusBlocks);
		y = Row(c, y, "Shadow resolution", IndexOfResolution(dynamicShadows.Resolution), 0, Resolutions.Length - 1, 1, 1, "F0", (int v) =>
		{
			_cfg.DynamicShadows.Resolution = Resolutions[Math.Clamp(v, 0, Resolutions.Length - 1)];
			_onChanged(_cfg);
			return true;
		}, IndexOfResolution(dynamicShadowsConfig.Resolution), (int v) => Resolutions[Math.Clamp(v, 0, Resolutions.Length - 1)].ToString());
		y = Row(c, y, "Max placed lights", Math.Clamp(dynamicShadows.MaxPlacedLights, 1, 384), 1, 384, 1, 1, "F0", (int v) =>
		{
			_cfg.DynamicShadows.MaxPlacedLights = v;
			_onChanged(_cfg);
			return true;
		}, dynamicShadowsConfig.MaxPlacedLights);
		y = Row(c, y, "Entity shadow count", Math.Clamp(dynamicShadows.EntityShadowCount, 1, 32), 1, 32, 1, 1, "F0", (int v) =>
		{
			_cfg.DynamicShadows.EntityShadowCount = v;
			_onChanged(_cfg);
			return true;
		}, dynamicShadowsConfig.EntityShadowCount);
		y = Row(c, y, "Dynamic Shadow Strength", (int)Math.Round(dynamicShadows.Strength * 100f), 0, 100, 5, 100, "F2", (int v) =>
		{
			_cfg.DynamicShadows.Strength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(dynamicShadowsConfig.Strength * 100f));
		y = Row(c, y, "Placed Shadow Strength", (int)Math.Round(dynamicShadows.PlacedStrength * 100f), 0, 100, 5, 100, "F2", (int v) =>
		{
			_cfg.DynamicShadows.PlacedStrength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(dynamicShadowsConfig.PlacedStrength * 100f));
		y = Row(c, y, "Lamp Specular Strength", (int)Math.Round(_cfg.Specular.LampStrength * 100f), 0, (int)Math.Round(200.0), 1, 100, "F2", (int v) =>
		{
			_cfg.Specular.LampStrength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(new SpecularConfig().LampStrength * 100f));
		y = Toggle(c, y, "Custom Cave Shadow Strength", dynamicShadows.CustomCaveShadowStrength, (bool on) =>
		{
			_cfg.DynamicShadows.CustomCaveShadowStrength = on;
			_onChanged(_cfg);
		});
		y = Row(c, y, "Cave Dynamic Strength", (int)Math.Round(dynamicShadows.CaveStrength * 100f), 0, 100, 5, 100, "F2", (int v) =>
		{
			_cfg.DynamicShadows.CaveStrength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(dynamicShadowsConfig.CaveStrength * 100f));
		y = Row(c, y, "Cave Placed Strength", (int)Math.Round(dynamicShadows.CavePlacedStrength * 100f), 0, 100, 5, 100, "F2", (int v) =>
		{
			_cfg.DynamicShadows.CavePlacedStrength = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(dynamicShadowsConfig.CavePlacedStrength * 100f));
	}

	private static int IndexOfResolution(int value)
	{
		int num = Math.Clamp(value, Resolutions[0], Resolutions[^1]);
		num = 1 << (int)Math.Round(Math.Log2(num));
		for (int i = 0; i < Resolutions.Length; i++)
		{
			if (Resolutions[i] == num)
			{
				return i;
			}
		}
		return Resolutions.Length - 1;
	}
}
