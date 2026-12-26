namespace SheyderMod.Features.Overexposure;

public class OverexposureConfig
{
	public bool Enabled { get; set; } = true;

	public float Strength { get; set; } = 0.9f;

	public float Warmth { get; set; } = 0.75f;

	public float Glare { get; set; } = 0.15f;
}
