namespace SheyderMod.Features.GTAO;

public class GtaoConfig
{
	public bool Enabled { get; set; } = true;

	public float Intensity { get; set; } = 1f;

	public float Radius { get; set; } = 0.75f;

	public float Power { get; set; } = 1.8f;

	public float FoliageBaseDamp { get; set; } = 0.3f;

	public float FoliageIntensity { get; set; } = 1f;

	public int Slices { get; set; } = 2;

	public int Steps { get; set; } = 6;
}
