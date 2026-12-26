namespace SheyderMod.Features.WaterRipples;

public class WaterRippleConfig
{
	public bool Enabled { get; set; } = true;

	public float Intensity { get; set; } = 3f;

	public float BoatIntensity { get; set; } = 1.6f;

	public float RaftIntensity { get; set; } = 1f;

	public RippleMode Mode { get; set; } = RippleMode.Both;

	public float FishIntensity { get; set; } = 2.3f;
}
