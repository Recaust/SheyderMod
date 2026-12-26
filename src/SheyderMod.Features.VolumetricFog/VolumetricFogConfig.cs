namespace SheyderMod.Features.VolumetricFog;

public class VolumetricFogConfig
{
	public bool Enabled { get; set; } = true;

	public bool StandardFogEnabled { get; set; } = true;

	public bool StandardColoredGlass { get; set; } = true;

	public float Brightness { get; set; } = 1f;

	public float Density { get; set; } = 0.008f;

	public float NoonDensity { get; set; } = 0.008f;

	public float EveningDensity { get; set; } = 0.0127f;

	public float MaxFogDepth { get; set; } = 10f;

	public float OpenLandFog { get; set; } = 0.1f;

	public bool NoiseEnabled { get; set; } = true;

	public float NoiseStrength { get; set; } = 0.2f;

	public float NoiseDensity { get; set; } = 0.01f;

	public float NoiseSize { get; set; } = 2.75f;

	public float NoiseSunStretch { get; set; } = 2f;

	public float NoiseRadius { get; set; } = 24f;

	public float NoiseHeight { get; set; } = 5f;

	public int NoiseStepCount { get; set; } = 8;

	public bool DebugLandMap { get; set; }

	public bool RoomsEnabled { get; set; } = true;

	public bool RoomColoredGlass { get; set; } = true;

	public float ColoredGlassSaturation { get; set; } = 8f;

	public float RoomDensity { get; set; } = 0.0256f;

	public float RoomNoonDensity { get; set; } = 0.0256f;

	public float RoomEveningDensity { get; set; } = 0.0256f;

	public float RoomBrightness { get; set; } = 1f;

	public int RoomStepCount { get; set; } = 16;

	public bool DebugRoomMask { get; set; }

	public float ForwardScattering { get; set; }

	public float FogStart { get; set; }

	public int StepCount { get; set; } = 16;

	public float StormTintStrength { get; set; } = 1f;

	public float Smoothing { get; set; } = 2.56f;
}
