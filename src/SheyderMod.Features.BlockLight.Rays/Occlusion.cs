using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SheyderMod.Features.BlockLight.Rays;

internal static class Occlusion
{
	internal static bool BlocksRay(in LightContext ctx, IWorldChunk chunk, int index3d, BlockPos pos, double startX, double startY, double startZ, double endX, double endY, double endZ)
	{
		int num = chunk.Data[index3d];
		if (num == 0)
		{
			return false;
		}
		if (chunk.GetLightAbsorptionAt(index3d, pos, ctx.BlockTypes) > 32 && GeometryStops(in ctx, chunk, index3d, num, pos, startX, startY, startZ, endX, endY, endZ))
		{
			return true;
		}
		return DoorBlockers.BlocksRay(in ctx, num, pos, startX, startY, startZ, endX, endY, endZ);
	}

	private static bool GeometryStops(in LightContext ctx, IWorldChunk chunk, int index3d, int blockId, BlockPos pos, double startX, double startY, double startZ, double endX, double endY, double endZ)
	{
		LightShape[] shapes = ctx.Profiles.Shapes;
		if ((uint)blockId >= (uint)shapes.Length || shapes[blockId] == LightShape.FullCube)
		{
			return true;
		}
		int fluid = chunk.Data.GetFluid(index3d);
		if (fluid != 0 && fluid != blockId && (uint)fluid < (uint)ctx.BlockTypes.Count)
		{
			Block block = ctx.BlockTypes[fluid];
			if (block != null && block.LightAbsorption > 32)
			{
				return true;
			}
		}
		Cuboidf[] collisionBoxes = ctx.BlockTypes[blockId].GetCollisionBoxes(ctx.BlockAccess, pos);
		if (collisionBoxes == null || collisionBoxes.Length == 0)
		{
			return true;
		}
		return RayGeometry.SegmentHitsBoxes(collisionBoxes, pos, startX, startY, startZ, endX, endY, endZ);
	}
}
