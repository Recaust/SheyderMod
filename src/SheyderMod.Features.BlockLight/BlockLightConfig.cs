namespace SheyderMod.Features.BlockLight;

public class BlockLightConfig
{
	public bool Enabled { get; set; } = true;

	public float ShadowBrightness { get; set; } = 0.7f;

	public float AmbientFloor { get; set; } = 0.3f;

	public int RangeBlocks { get; set; } = 96;

	public bool DebugBakeLog { get; set; }
}
