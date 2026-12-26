namespace SheyderMod.Features.GodRays;

public class GodRaysConfig
{
	public bool Enabled { get; set; } = true;

	public float Exposure { get; set; } = 0.5f;

	public float LightSize { get; set; } = 0.35f;

	public float Radius { get; set; } = 0.14f;

	public float SkyGlow { get; set; } = 1f;

	public float BlueTint { get; set; } = 0.82f;

	public int Samples { get; set; } = 16;

	public float Blur { get; set; } = 1.27f;
}
