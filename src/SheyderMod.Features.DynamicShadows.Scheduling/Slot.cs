namespace SheyderMod.Features.DynamicShadows.Scheduling;

internal struct Slot
{
	internal int FacesDone;

	internal int Age;

	internal int DirtyFrames;

	internal int DirtyFaces;

	internal int DirtyWindowStart;

	internal int DirtyWindowDraws;

	internal bool Foliage;

	internal WindState Wind;

	internal int WindQueryFrame;

	internal bool FoliageStoreClear;

	internal int EntityFrame;

	internal double EntityX;

	internal double EntityY;

	internal double EntityZ;

	internal int EntityFaces;

	internal int EntityFacesClear;

	internal bool EntityStatic;

	internal ulong EntitySignature;

	internal int Owner;

	internal int SampledFrame;

	internal int FadeSource;

	internal float FadeIn;

	internal double X;

	internal double Y;

	internal double Z;

	internal float Range;

	internal float Bright;

	internal bool Placed;

	internal bool HasEntities;

	internal readonly bool Ready => FacesDone >= 6;

	internal readonly bool EntityLayersMatchCube
	{
		get
		{
			if (EntityX == X && EntityY == Y)
			{
				return EntityZ == Z;
			}
			return false;
		}
	}

	internal readonly double DriftSq(in ShadowLight light)
	{
		double num = X - light.WorldX;
		double num2 = Y - light.WorldY;
		double num3 = Z - light.WorldZ;
		return num * num + num2 * num2 + num3 * num3;
	}
}
