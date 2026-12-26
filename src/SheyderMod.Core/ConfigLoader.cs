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
using SheyderMod.Features.WorldFog;

namespace SheyderMod.Core;

public class ConfigLoader
{
	public SubSurfaceConfig SubSurface { get; set; } = new SubSurfaceConfig();

	public WorldFogConfig WorldFog { get; set; } = new WorldFogConfig();

	public LensFlareConfig LensFlare { get; set; } = new LensFlareConfig();

	public VolumetricFogConfig VolumetricFog { get; set; } = new VolumetricFogConfig();

	public SpecularConfig Specular { get; set; } = new SpecularConfig();

	public WaterConfig Water { get; set; } = new WaterConfig();

	public WaterRippleConfig WaterRipples { get; set; } = new WaterRippleConfig();

	public BloomConfig Bloom { get; set; } = new BloomConfig();

	public GtaoConfig Gtao { get; set; } = new GtaoConfig();

	public GodRaysConfig GodRays { get; set; } = new GodRaysConfig();

	public ColorGradingConfig ColorGrading { get; set; } = new ColorGradingConfig();

	public MechShadowConfig MechShadows { get; set; } = new MechShadowConfig();

	public DeferredConfig Deferred { get; set; } = new DeferredConfig();

	public BlockLightConfig BlockLight { get; set; } = new BlockLightConfig();

	public OverexposureConfig Overexposure { get; set; } = new OverexposureConfig();

	public DynamicShadowsConfig DynamicShadows { get; set; } = new DynamicShadowsConfig();

	public SunShadowsConfig SunShadows { get; set; } = new SunShadowsConfig();

	public ShadowColorConfig ShadowColor { get; set; } = new ShadowColorConfig();

	public CloudShadowsConfig CloudShadows { get; set; } = new CloudShadowsConfig();

	public ProfilerConfig Profiler { get; set; } = new ProfilerConfig();

	public CoreConfig Core { get; set; } = new CoreConfig();
}
