using System;
using Newtonsoft.Json.Linq;
using SheyderMod.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace SheyderMod.Gui.Dashboard;

public sealed class SettingsPreset
{
	private readonly AssetLocation? _file;

	private JObject? _values;

	private bool _valuesRead;

	public static readonly SettingsPreset[] All = new SettingsPreset[4]
	{
		new SettingsPreset("Default", "Factory settings. Tuned for the RTX 3050 and equivalents", "default.json"),
		new SettingsPreset("Performance only", "Enables only the performance increasing options for those who want vanilla visuals much more optimized", "performance.json"),
		new SettingsPreset("Visual clearity", "A hand-tuned look that is tuned for visual clarity while enhancing the graphics.", "nil.json"),
		new SettingsPreset("Custom", "Your own settings, as last stored with \"Save\".", null)
	};

	public string Name { get; }

	public string Description { get; }

	public static SettingsPreset Default => All[0];

	private SettingsPreset(string name, string description, string? file)
	{
		Name = name;
		Description = description;
		_file = ((file == null) ? null : new AssetLocation("sheydermod", "config/" + file));
	}

	public static ConfigLoader StartConfig(ICoreClientAPI capi)
	{
		ConfigLoader configLoader = ModConfig.LoadOwn(capi);
		if (configLoader != null)
		{
			return configLoader;
		}
		ConfigLoader configLoader2 = Default.Load(capi) ?? ModConfig.Normalize(new ConfigLoader());
		KeepUnsetSections(new ConfigLoader(), configLoader2);
		return configLoader2;
	}

	public ConfigLoader? Load(ICoreClientAPI capi)
	{
		if (_file == null)
		{
			return ModConfig.LoadOwn(capi);
		}
		try
		{
			ConfigLoader configLoader = capi.Assets.TryGet(_file)?.ToObject<ConfigLoader>();
			if (configLoader == null)
			{
				capi.Logger.Warning($"[SheyderMod] Preset file {_file} is missing.");
			}
			return (configLoader == null) ? null : ModConfig.Normalize(configLoader);
		}
		catch (Exception ex)
		{
			capi.Logger.Warning($"[SheyderMod] Could not read preset {_file}: {ex.Message}");
			return null;
		}
	}

	public bool Matches(ICoreClientAPI capi, JObject current)
	{
		JObject jObject;
		if (_file == null)
		{
			ConfigLoader configLoader = ModConfig.LoadOwn(capi);
			jObject = ((configLoader == null) ? null : Snapshot(configLoader));
		}
		else
		{
			if (!_valuesRead)
			{
				ConfigLoader configLoader2 = Load(capi);
				_values = ((configLoader2 == null) ? null : Snapshot(configLoader2));
				_valuesRead = true;
			}
			jObject = _values;
		}
		if (jObject != null)
		{
			return JToken.DeepEquals(jObject, current);
		}
		return false;
	}

	public static JObject Snapshot(ConfigLoader cfg)
	{
		JObject jObject = JObject.FromObject(cfg);
		jObject.Remove("Profiler");
		jObject.Remove("Core");
		return jObject;
	}

	public static void KeepUnsetSections(ConfigLoader running, ConfigLoader loaded)
	{
		loaded.Profiler = running.Profiler;
		loaded.Core = running.Core;
	}
}
