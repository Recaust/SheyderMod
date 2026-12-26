namespace SheyderMod.Features.WorldFog;

public class WorldFogConfig
{
	public bool Enabled { get; set; }

	public float Density { get; set; } = 0.43f;

	public float FadeStart { get; set; } = 25f;

	public float FadeEnd { get; set; } = 610f;

	public float Saturation { get; set; } = 1.2f;

	public float SunScatter { get; set; } = 0.4f;
}
