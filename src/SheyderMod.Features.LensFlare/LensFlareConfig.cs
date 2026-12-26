using Vintagestory.API.MathTools;

namespace SheyderMod.Features.LensFlare;

public class LensFlareConfig
{
	public bool Enabled { get; set; } = true;

	public float Brightness { get; set; } = 0.3f;

	public float StreakBrightness { get; set; } = 0.6f;

	public float PointBrightness { get; set; } = 1.2f;

	public float StreakLength { get; set; } = 0.3f;

	public Vec3f TintCenter { get; set; } = new Vec3f
	{
		R = 1f,
		G = 0.7f,
		B = 0.35f
	};

	public Vec3f TintMid { get; set; } = new Vec3f
	{
		R = 0.3f,
		G = 0.85f,
		B = 0.4f
	};

	public Vec3f TintEdge { get; set; } = new Vec3f
	{
		R = 0.2f,
		G = 0.5f,
		B = 0.95f
	};

	public float ColorMid1 { get; set; } = 0.4f;

	public float ColorMid2 { get; set; } = 0.75f;
}
