namespace SheyderMod.Features.DynamicShadows;

public class DynamicShadowsConfig
{
	public const int MaxLightsCeiling = 384;

	public const int MinRadiusBlocks = 32;

	public const int MaxRadiusBlocks = 384;

	public const int MaxHandheldLights = 32;

	public const int MaxEntityShadowCount = 32;

	public const float MaxHandSideOffset = 0.2f;

	public bool Enabled { get; set; } = true;

	public bool HandheldLightShadows { get; set; } = true;

	public int HandheldLightCount { get; set; } = 2;

	public bool PlacedLightShadows { get; set; } = true;

	public bool GrassShadows { get; set; } = true;

	public bool AnimatedShadows { get; set; } = true;

	public bool PlayerShadows { get; set; } = true;

	public bool EntityShadows { get; set; } = true;

	public bool ItemShadows { get; set; } = true;

	public int RadiusBlocks { get; set; } = 192;

	public int Resolution { get; set; } = 256;

	public int MaxPlacedLights { get; set; } = 192;

	public int EntityShadowCount { get; set; } = 16;

	public bool CustomCaveShadowStrength { get; set; }

	public float CaveStrength { get; set; } = 0.75f;

	public float CavePlacedStrength { get; set; } = 0.75f;

	public bool TransparentReceivers { get; set; }

	public int RefreshBudget { get; set; } = 4;

	public int WorldChangeRedrawsPerFrame { get; set; } = 1;

	public float DistantWorldChangeInterval { get; set; } = 1f;

	public int FarFreshCubesPerFrame { get; set; } = 2;

	public int FluidRadius { get; set; } = 6;

	public int FluidViewDistance { get; set; } = 12;

	public float ShadowSoftness { get; set; } = 2.5f;

	public int AnimatedShadowInterval { get; set; } = 2;

	public int PlayerFullRateRadius { get; set; } = 24;

	public float EntityShadowRate { get; set; } = 60f;

	public int NearTierDistance { get; set; } = 24;

	public int MidTierDistance { get; set; } = 64;

	public int NearTierLights { get; set; } = 16;

	public int MidTierLights { get; set; } = 32;

	public float TierFadeSeconds { get; set; } = 0.2f;

	public float HeightOffset { get; set; } = 1.2f;

	public float HandSideOffset { get; set; } = 0.15f;

	public float Strength { get; set; } = 0.75f;

	public float PlacedStrength { get; set; } = 0.5f;

	public float CaveFadeSeconds { get; set; } = 1f;

	public int EntityLightCount { get; set; } = 24;

	public int DroppedItemShadowCount { get; set; } = 8;

	public bool Debug { get; set; }

	public bool DebugUnshadowedLight { get; set; }

	public bool DebugProfileLog { get; set; }
}
