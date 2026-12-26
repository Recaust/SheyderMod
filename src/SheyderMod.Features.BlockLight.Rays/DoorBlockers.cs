using System;
using System.Collections.Generic;
using SheyderMod.Core;
using SheyderMod.Features.BlockLight.Bake;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace SheyderMod.Features.BlockLight.Rays;

internal static class DoorBlockers
{
	internal static bool BlocksRay(in LightContext ctx, int blockId, BlockPos pos, double startX, double startY, double startZ, double endX, double endY, double endZ)
	{
		LightBlockerKind[] blockerKinds = ctx.Profiles.BlockerKinds;
		if ((uint)blockId >= (uint)blockerKinds.Length)
		{
			return false;
		}
		LightBlockerKind lightBlockerKind = blockerKinds[blockId];
		if (lightBlockerKind == LightBlockerKind.None)
		{
			return false;
		}
		Block block = ctx.BlockTypes[blockId];
		if (((lightBlockerKind & LightBlockerKind.Door) != 0 && DoorBlocks(ctx.BlockAccess, block, pos)) || ((lightBlockerKind & LightBlockerKind.Trapdoor) != 0 && TrapdoorBlocks(block, ctx.BlockAccess, pos)))
		{
			return RayGeometry.SegmentHitsCollisionBoxes(ctx.BlockAccess, block, pos, startX, startY, startZ, endX, endY, endZ);
		}
		return false;
	}

	private static bool DoorBlocks(IBlockAccessor blockAccess, Block block, BlockPos pos)
	{
		if (TryGetDoor(blockAccess, block, pos, out BEBehaviorDoor door))
		{
			return CanBlock(door, pos);
		}
		return false;
	}

	private static bool TrapdoorBlocks(Block block, IBlockAccessor blockAccess, BlockPos pos)
	{
		BlockBehaviorTrapDoor behavior = block.GetBehavior<BlockBehaviorTrapDoor>();
		if (behavior != null && behavior.airtight)
		{
			return blockAccess.GetBlockEntity(pos)?.GetBehavior<BEBehaviorTrapDoor>() != null;
		}
		return false;
	}

	private static bool TryGetDoor(IBlockAccessor blockAccess, Block block, BlockPos pos, out BEBehaviorDoor? door)
	{
		door = blockAccess.GetBlockEntity(pos)?.GetBehavior<BEBehaviorDoor>();
		if (door != null)
		{
			return true;
		}
		if (!(block is BlockMultiblock blockMultiblock))
		{
			return false;
		}
		door = blockAccess.GetBlockEntity(pos.AddCopy(blockMultiblock.OffsetInv))?.GetBehavior<BEBehaviorDoor>();
		return door != null;
	}

	private static bool CanBlock(BEBehaviorDoor door, BlockPos pos)
	{
		BlockBehaviorDoor doorBh = door.doorBh;
		if (doorBh == null || !doorBh.airtight)
		{
			return false;
		}
		RelaxedReadOnlyDictionary<string, string> variant = door.Block.Variant;
		if (variant != null && variant["style"]?.Contains("windowed") == true)
		{
			return pos.InternalY - door.Pos.InternalY <= 0;
		}
		return true;
	}

	internal static void KickDoor(BEBehaviorDoor? door)
	{
		try
		{
			if (door?.Api == null)
			{
				return;
			}
			HashSet<BlockPos> hashSet = new HashSet<BlockPos>();
			CollectPieces(door, hashSet);
			BEBehaviorDoor leftDoor = door.LeftDoor;
			if (leftDoor != door)
			{
				CollectPieces(leftDoor, hashSet);
			}
			BEBehaviorDoor rightDoor = door.RightDoor;
			if (rightDoor != door && rightDoor != leftDoor)
			{
				CollectPieces(rightDoor, hashSet);
			}
			foreach (BlockPos item in hashSet)
			{
				Kick(item);
			}
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightDoors, e);
		}
	}

	internal static void KickTrapdoor(BEBehaviorTrapDoor? trapdoor)
	{
		try
		{
			if (trapdoor?.Api != null)
			{
				BlockBehaviorTrapDoor behavior = trapdoor.Blockentity.Block.GetBehavior<BlockBehaviorTrapDoor>();
				if (behavior != null && behavior.airtight)
				{
					Kick(trapdoor.Pos);
				}
			}
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightDoors, e);
		}
	}

	private static void CollectPieces(BEBehaviorDoor? door, HashSet<BlockPos> positions)
	{
		if (door?.Api == null || door.doorBh == null)
		{
			return;
		}
		door.doorBh.IterateOverEach(door.Pos, door.RotateYRad, door.InvertHandles, (BlockPos pos) =>
		{
			if (CanBlock(door, pos))
			{
				positions.Add(pos.Copy());
			}
			return true;
		});
	}

	private static void Kick(BlockPos pos)
	{
		SunSchedule.InvalidateColumnsAt(pos.X, pos.InternalY, pos.Z);
		if (pos.InternalY < 32768)
		{
			BlockLightRuntime.Current?.Blockers.InvalidateAt(pos.X, pos.Z);
		}
	}
}
