using SheyderMod.Features.WaterShader.EnvCubemap;

namespace SheyderMod.Features.WaterShader;

public class WaterConfig
{
	public bool Enabled { get; set; } = true;

	public float Strength { get; set; } = 0.8f;

	public int Steps { get; set; } = 16;

	public int Downsample { get; set; } = 6;

	public float Distortion { get; set; } = 0.4f;

	public float LandSaturation { get; set; } = 1.3f;

	public float Grain { get; set; } = 0.1f;

	public float Blur { get; set; } = 0.4f;

	public bool Taa { get; set; } = true;

	public WaterEnvCubemapConfig Cubemap { get; set; } = new WaterEnvCubemapConfig();

	public bool Debug { get; set; }
}
