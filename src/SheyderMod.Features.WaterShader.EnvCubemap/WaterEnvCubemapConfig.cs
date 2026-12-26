namespace SheyderMod.Features.WaterShader.EnvCubemap;

public class WaterEnvCubemapConfig
{
	public bool Enabled { get; set; } = true;

	public int Resolution { get; set; } = 64;

	public float Strength { get; set; } = 0.8f;

	public float MinDistance { get; set; } = 24f;

	public float UpdateRate { get; set; } = 0.15f;
}
