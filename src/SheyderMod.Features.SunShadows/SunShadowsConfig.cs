using Newtonsoft.Json;

namespace SheyderMod.Features.SunShadows;

public class SunShadowsConfig
{
	public const int MaxDistanceLevel = 2;

	public const int MinNearRange = 8;

	public const int MinFarRange = 32;

	public bool Enabled { get; set; } = true;

	public bool DetailShadows { get; set; } = true;

	[JsonProperty]
	public bool CloseUpShadows
	{
		set
		{
			DetailShadows = value;
		}
	}

	public bool DistantShadows { get; set; } = true;

	public int NearRange { get; set; } = 16;

	public int FarRange { get; set; } = 96;

	public int DetailDistanceLevel { get; set; }

	public int MidDistanceLevel { get; set; }

	public float DistantBuildBudgetMs { get; set; } = 1f;

	public bool CullToView { get; set; } = true;

	public int NearSunwardDepth { get; set; } = 100;

	public int FarSunwardDepth { get; set; } = 16;

	public int CasterReach { get; set; } = 160;

	public bool HighPrecisionDepth { get; set; }

	public bool DepthOnlySolids { get; set; } = true;

	public bool SortFrontToBack { get; set; } = true;

	public float Softness { get; set; }

	public bool ColoredGlass { get; set; } = true;

	public float ColoredGlassStrength { get; set; } = 1f;

	public float ColoredGlassSaturation { get; set; } = 10f;

	public bool DebugColoredGlass { get; set; }

	public bool DebugColoredGlassProfile { get; set; }
}
