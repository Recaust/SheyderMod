namespace SheyderMod.Features.SpecularMapping;

public class SpecularConfig
{
	public const float MaxLampStrength = 2f;

	public bool Enabled { get; set; } = true;

	public float Strength { get; set; } = 1f;

	public float LampStrength { get; set; } = 1f;

	public float BloomScale { get; set; } = 3.7f;

	public bool PrioritizeFactoryMaps { get; set; }
}
