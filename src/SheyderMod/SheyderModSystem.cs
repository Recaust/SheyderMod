using System;
using System.Collections.Generic;
using HarmonyLib;
using SheyderMod.Core;
using SheyderMod.Features.BlockLight;
using SheyderMod.Features.BlockLight.Bake;
using SheyderMod.Features.Bloom;
using SheyderMod.Features.CloudShadows;
using SheyderMod.Features.ColorGrading;
using SheyderMod.Features.Deferred;
using SheyderMod.Features.DynamicShadows;
using SheyderMod.Features.GTAO;
using SheyderMod.Features.GodRays;
using SheyderMod.Features.LensFlare;
using SheyderMod.Features.MechShadows;
using SheyderMod.Features.Overexposure;
using SheyderMod.Features.ShadowColor;
using SheyderMod.Features.SpecularMapping;
using SheyderMod.Features.SubSurface;
using SheyderMod.Features.SunShadows;
using SheyderMod.Features.VolumetricFog;
using SheyderMod.Features.WaterRipples;
using SheyderMod.Features.WaterShader;
using SheyderMod.Features.WorldFog;
using SheyderMod.Gui;
using SheyderMod.Gui.Dashboard;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace SheyderMod;

public class SheyderModSystem : ModSystem
{
	public static bool Debug;

	private ConfigLoader _config = new ConfigLoader();

	private ModContext? _ctx;

	private FeatureHost? _host;

	private SheyderMainMenu? _mainMenu;

	private readonly List<GuiInterface> _panels = new List<GuiInterface>();

	private FeatureProfilerOverlay? _profilerOverlay;

	private Harmony? _harmony;

	private BlockLightSystem? _chunkRelight;

	private BlockLightRuntime? _blockLightRuntime;

	private bool _blockLightPatched;

	public override bool ShouldLoad(EnumAppSide forSide)
	{
		return forSide == EnumAppSide.Client;
	}

	public override void StartPre(ICoreAPI api)
	{
		ShaderSlotCapacity.Raise(api);
	}

	public override void StartClientSide(ICoreClientAPI api)
	{
		ConflictReport.Begin(api);
		api.Event.LevelFinalize += () =>
		{
			ShaderSlotCapacity.Report(api.Logger);
			ConflictReport.Report(api);
		};
		_config = SettingsPreset.StartConfig(api);
		_blockLightRuntime = new BlockLightRuntime(api.Logger);
		BlockLightGates.Update(_config.BlockLight);
		_harmony = new Harmony(Mod.Info.ModID);
		EngineCompat.AvailabilityChanged += BlockLightGates.Refresh;
		EngineCompat.ApplyPatches(_harmony, api.Logger, IsPatchWanted);
		_blockLightPatched = _config.BlockLight.Enabled;
		TerrainVertexShaderPatch.Configure(api);
		ConflictReport.Scan(api);
		_ctx = new ModContext(api, () => _config);
		Provider frame = _ctx.Frame;
		_host = new FeatureHost(_ctx);
		api.Event.RegisterRenderer(_host, EnumRenderStage.Before, "SheyderFeatureHost");
		_host.Add(new SubSurfaceFeature(() => _config));
		_host.Add(new WorldFogFeature(api, () => _config));
		_host.Add(new LensFlareFeature(api, () => _config));
		VolumetricFogRenderer volumetricFogRenderer = new VolumetricFogRenderer(api, () => _config, _ctx);
		_host.Add(volumetricFogRenderer);
		SpecularFeature specularFeature = new SpecularFeature(api, () => _config);
		_host.Add(specularFeature);
		_host.Add(new OverexposureFeature(api, () => _config));
		_host.Add(new BloomRenderer(api, () => _config, _ctx));
		_host.Add(new GtaoRenderer(api, () => _config, _ctx));
		_host.Add(new GodRaysRenderer(api, () => _config, _ctx));
		_host.Add(new ColorGradingFeature(api, () => _config));
		_host.Add(new MechShadowRenderer(api));
		SunShadowRenderer sunShadowRenderer = new SunShadowRenderer(api, () => _config);
		_host.Add(sunShadowRenderer);
		volumetricFogRenderer.SunShadows = sunShadowRenderer;
		_host.Add(new ShadowColorFeature(api, () => _config));
		CloudShadowRenderer cloudShadowRenderer = new CloudShadowRenderer(api, () => _config);
		_host.Add(cloudShadowRenderer);
		DynamicShadowRenderer dynamicShadowRenderer = new DynamicShadowRenderer(api, () => _config);
		_host.Add(dynamicShadowRenderer);
		_host.Add(new DeferredRenderer(api, () => _config, _host, specularFeature, dynamicShadowRenderer, sunShadowRenderer, cloudShadowRenderer));
		WaterRippleFeature waterRippleFeature = new WaterRippleFeature(api, () => _config);
		_host.Add(waterRippleFeature);
		_chunkRelight = new BlockLightSystem(api, _blockLightRuntime);
		_host.Add(new WaterSsrRenderer(api, () => _config, frame, waterRippleFeature));
		_host.RegisterAll();
		if (Debug)
		{
			_profilerOverlay = new FeatureProfilerOverlay(api, _ctx.Profiler);
			api.Event.RegisterRenderer(_profilerOverlay, EnumRenderStage.Ortho, "SheyderProfilerOverlay");
		}
		_panels.Add(new SubSurfaceSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new WorldFogSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new LensFlareSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new VolumetricFogSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new SpecularSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new WaterSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new WaterRippleSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new BloomSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new GtaoSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new GodRaysSettingsPage(api, _config, onChanged, onSave));
		if (ColorGradingSettingsPage.InMenu)
		{
			_panels.Add(new ColorGradingSettingsPage(api, _config, onChanged, onSave));
		}
		_panels.Add(new MechShadowSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new SunShadowsSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new ShadowColorSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new CloudShadowsSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new DeferredSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new OverexposureSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new DynamicShadowsSettingsPage(api, _config, onChanged, onSave));
		_panels.Add(new BlockLightSettingsPage(api, _config, onChanged, onSave));
		if (Debug)
		{
			_panels.Add(new ProfilerSettingsPage(api, _config, onChanged, onSave));
		}
		ConflictReport.FeaturePages = _panels;
		DashboardPage dashboard = new DashboardPage(api, () => _config, applyConfig);
		_mainMenu = new SheyderMainMenu(api, _panels, dashboard, onSave);
		api.Input.RegisterHotKey("sheydermod-gui", Lang.Get("SheyderMod Settings Panel"), GlKeys.F8, HotkeyType.GUIOrOtherControls);
		api.Input.SetHotKeyHandler("sheydermod-gui", (KeyCombination _) =>
		{
			SheyderMainMenu? mainMenu = _mainMenu;
			if (mainMenu != null && mainMenu.IsOpened())
			{
				_mainMenu.TryClose();
			}
			else
			{
				_mainMenu?.TryOpen();
			}
			return true;
		});
		api.ChatCommands.Create("sheyder").WithDescription("SheyderMod Commands").BeginSubCommand("reload")
			.WithDescription("Reload Config")
			.HandleWith((TextCommandCallingArgs _) =>
			{
				applyConfig(SettingsPreset.StartConfig(api));
				_mainMenu?.Rebuild();
				return TextCommandResult.Success($"Reloaded: SubSurface={_config.SubSurface.Strength:F2} | WorldFog={_config.WorldFog.Enabled} | LensFlare={_config.LensFlare.Enabled} | VolumetricFog={_config.VolumetricFog.Enabled} | Specular={_config.Specular.Enabled}({_config.Specular.Strength:F2})");
			})
			.EndSubCommand()
			.BeginSubCommand("save")
			.WithDescription("Config Saved")
			.HandleWith((TextCommandCallingArgs _) =>
			{
				SaveConfig(api);
				return TextCommandResult.Success("Config Saved.");
			})
			.EndSubCommand()
			.BeginSubCommand("gui")
			.WithDescription("Open Menu/Close Menu")
			.HandleWith((TextCommandCallingArgs _) =>
			{
				SheyderMainMenu? mainMenu = _mainMenu;
				if (mainMenu != null && mainMenu.IsOpened())
				{
					_mainMenu.TryClose();
				}
				else
				{
					_mainMenu?.TryOpen();
				}
				return TextCommandResult.Success("GUI toggled.");
			})
			.EndSubCommand();
		if (Debug)
		{
			api.Logger.Notification("[SheyderMod] Mod ready. Commands: .sheyder reload | save | gui");
		}
		void applyConfig(ConfigLoader cfg)
		{
			_config = cfg;
			foreach (GuiInterface panel in _panels)
			{
				panel.SetConfig(_config);
			}
			InvalidateRendererStatics();
		}
		void onChanged(ConfigLoader cfg)
		{
			_config = cfg;
			InvalidateRendererStatics();
		}
		void onSave()
		{
			SaveConfig(api);
		}
	}

	private void InvalidateRendererStatics()
	{
		_host?.OnConfigChanged(_config);
		if (_harmony != null && _config.BlockLight.Enabled != _blockLightPatched)
		{
			_blockLightPatched = _config.BlockLight.Enabled;
			EngineCompat.SetFamilyPatched(_harmony, IsBlockLightFeature, _blockLightPatched);
		}
		BlockLightGates.Update(_config.BlockLight);
	}

	private bool IsPatchWanted(ModFeature feature)
	{
		if (feature == ModFeature.ShadowTransparentReceivers)
		{
			return _config.DynamicShadows.TransparentReceivers;
		}
		if (IsBlockLightFeature(feature))
		{
			return _config.BlockLight.Enabled;
		}
		return true;
	}

	private static bool IsBlockLightFeature(ModFeature feature)
	{
		return feature.ToString().StartsWith("BlockLight", StringComparison.Ordinal);
	}

	private void SaveConfig(ICoreClientAPI api)
	{
		try
		{
			api.StoreModConfig(_config, "sheydermod.json");
			api.ShowChatMessage("[SheyderMod] Settings Saved.");
		}
		catch (Exception ex)
		{
			api.Logger.Warning("[SheyderMod] Could not save the config: " + ex.Message);
		}
	}

	public override void Dispose()
	{
		_host?.Dispose();
		_host = null;
		_profilerOverlay?.Dispose();
		_profilerOverlay = null;
		_ctx?.Dispose();
		_ctx = null;
		_chunkRelight?.Dispose();
		_chunkRelight = null;
		SunSchedule.Reset();
		BlockLightGates.Clear();
		ConflictReport.End();
		_blockLightRuntime?.Dispose();
		_blockLightRuntime = null;
		_mainMenu?.Dispose();
		_panels.Clear();
		EngineCompat.AvailabilityChanged -= BlockLightGates.Refresh;
		_harmony?.UnpatchAll(_harmony.Id);
		_harmony = null;
	}
}
