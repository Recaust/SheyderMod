namespace SheyderMod.Features.DynamicShadows;

internal struct ShadowLight
{
	internal double WorldX;

	internal double WorldY;

	internal double WorldZ;

	internal float Range;

	internal float Bright;

	internal bool Placed;

	internal bool IsOwn;

	internal readonly bool IsMovable => !Placed;
}
