using System;
using SheyderMod.Features.BlockLight;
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
using SheyderMod.Features.WaterShader.EnvCubemap;
using SheyderMod.Features.WorldFog;
using Vintagestory.API.Client;

namespace SheyderMod.Core;

public static class ModConfig
{
	private const string ConfigFilename = "sheydermod.json";

	public static ConfigLoader? LoadOwn(ICoreClientAPI api)
	{
		try
		{
			ConfigLoader configLoader = api.LoadModConfig<ConfigLoader>("sheydermod.json");
			return (configLoader == null) ? null : Normalize(configLoader);
		}
		catch (Exception ex)
		{
			api.Logger.Warning("[SheyderMod] Failed to load config: " + ex.Message);
			return null;
		}
	}

	internal static ConfigLoader Normalize(ConfigLoader cfg)
	{
		ConfigLoader configLoader = cfg;
		if (configLoader.SubSurface == null)
		{
			SubSurfaceConfig subSurfaceConfig = (configLoader.SubSurface = new SubSurfaceConfig());
		}
		configLoader = cfg;
		if (configLoader.WorldFog == null)
		{
			WorldFogConfig worldFogConfig = (configLoader.WorldFog = new WorldFogConfig());
		}
		configLoader = cfg;
		if (configLoader.LensFlare == null)
		{
			LensFlareConfig lensFlareConfig = (configLoader.LensFlare = new LensFlareConfig());
		}
		configLoader = cfg;
		if (configLoader.VolumetricFog == null)
		{
			VolumetricFogConfig volumetricFogConfig = (configLoader.VolumetricFog = new VolumetricFogConfig());
		}
		configLoader = cfg;
		if (configLoader.Specular == null)
		{
			SpecularConfig specularConfig = (configLoader.Specular = new SpecularConfig());
		}
		configLoader = cfg;
		WaterConfig waterConfig;
		if (configLoader.Water == null)
		{
			waterConfig = (configLoader.Water = new WaterConfig());
		}
		waterConfig = cfg.Water;
		if (waterConfig.Cubemap == null)
		{
			WaterEnvCubemapConfig waterEnvCubemapConfig = (waterConfig.Cubemap = new WaterEnvCubemapConfig());
		}
		configLoader = cfg;
		if (configLoader.WaterRipples == null)
		{
			WaterRippleConfig waterRippleConfig = (configLoader.WaterRipples = new WaterRippleConfig());
		}
		configLoader = cfg;
		if (configLoader.Bloom == null)
		{
			BloomConfig bloomConfig = (configLoader.Bloom = new BloomConfig());
		}
		configLoader = cfg;
		if (configLoader.Gtao == null)
		{
			GtaoConfig gtaoConfig = (configLoader.Gtao = new GtaoConfig());
		}
		configLoader = cfg;
		if (configLoader.GodRays == null)
		{
			GodRaysConfig godRaysConfig = (configLoader.GodRays = new GodRaysConfig());
		}
		configLoader = cfg;
		if (configLoader.ColorGrading == null)
		{
			ColorGradingConfig colorGradingConfig = (configLoader.ColorGrading = new ColorGradingConfig());
		}
		configLoader = cfg;
		if (configLoader.MechShadows == null)
		{
			MechShadowConfig mechShadowConfig = (configLoader.MechShadows = new MechShadowConfig());
		}
		configLoader = cfg;
		if (configLoader.Deferred == null)
		{
			DeferredConfig deferredConfig = (configLoader.Deferred = new DeferredConfig());
		}
		configLoader = cfg;
		if (configLoader.BlockLight == null)
		{
			BlockLightConfig blockLightConfig = (configLoader.BlockLight = new BlockLightConfig());
		}
		configLoader = cfg;
		if (configLoader.Overexposure == null)
		{
			OverexposureConfig overexposureConfig = (configLoader.Overexposure = new OverexposureConfig());
		}
		configLoader = cfg;
		if (configLoader.DynamicShadows == null)
		{
			DynamicShadowsConfig dynamicShadowsConfig = (configLoader.DynamicShadows = new DynamicShadowsConfig());
		}
		configLoader = cfg;
		if (configLoader.SunShadows == null)
		{
			SunShadowsConfig sunShadowsConfig = (configLoader.SunShadows = new SunShadowsConfig());
		}
		configLoader = cfg;
		if (configLoader.ShadowColor == null)
		{
			ShadowColorConfig shadowColorConfig = (configLoader.ShadowColor = new ShadowColorConfig());
		}
		configLoader = cfg;
		if (configLoader.CloudShadows == null)
		{
			CloudShadowsConfig cloudShadowsConfig = (configLoader.CloudShadows = new CloudShadowsConfig());
		}
		configLoader = cfg;
		if (configLoader.Profiler == null)
		{
			ProfilerConfig profilerConfig = (configLoader.Profiler = new ProfilerConfig());
		}
		configLoader = cfg;
		if (configLoader.Core == null)
		{
			CoreConfig coreConfig = (configLoader.Core = new CoreConfig());
		}
		return cfg;
	}
}
