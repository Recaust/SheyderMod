namespace SheyderMod.Features.SubSurface;

public class SubSurfaceConfig
{
	public bool Enabled { get; set; } = true;

	public float Strength { get; set; } = 1.3f;

	public float SpotPower { get; set; } = 3f;

	public float ConeMin { get; set; } = 0.65f;

	public float ConeMinGrass { get; set; } = 0.3f;

	public float SpotPowerGrass { get; set; } = 10f;

	public float BloomScale { get; set; } = 5f;
}
