using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SheyderMod.Features.BlockLight.Rays;

internal sealed class BlockProfiles
{
	internal readonly LightBlockerKind[] BlockerKinds;

	internal readonly LightShape[] Shapes;

	private static readonly ConditionalWeakTable<IList<Block>, BlockProfiles> Cache = new ConditionalWeakTable<IList<Block>, BlockProfiles>();

	[ThreadStatic]
	private static IList<Block>? lastBlockTypes;

	[ThreadStatic]
	private static BlockProfiles? lastProfiles;

	private BlockProfiles(LightBlockerKind[] blockerKinds, LightShape[] shapes)
	{
		BlockerKinds = blockerKinds;
		Shapes = shapes;
	}

	internal static BlockProfiles For(IList<Block> blockTypes)
	{
		int count = blockTypes.Count;
		if (lastBlockTypes == blockTypes && lastProfiles.Shapes.Length >= count)
		{
			return lastProfiles;
		}
		BlockProfiles blockProfiles = Cache.GetValue(blockTypes, Build);
		if (blockProfiles.Shapes.Length < count)
		{
			blockProfiles = Build(blockTypes);
			Cache.AddOrUpdate(blockTypes, blockProfiles);
		}
		lastBlockTypes = blockTypes;
		lastProfiles = blockProfiles;
		return blockProfiles;
	}

	private static BlockProfiles Build(IList<Block> blockTypes)
	{
		int count = blockTypes.Count;
		LightBlockerKind[] array = new LightBlockerKind[count];
		LightShape[] array2 = new LightShape[count];
		for (int i = 0; i < count; i++)
		{
			Block block = blockTypes[i];
			if (block != null)
			{
				if (block.GetBehavior<BlockBehaviorDoor>() != null || block is BlockMultiblock)
				{
					array[i] |= LightBlockerKind.Door;
				}
				if (block.GetBehavior<BlockBehaviorTrapDoor>() != null)
				{
					array[i] |= LightBlockerKind.Trapdoor;
				}
				array2[i] = Classify(block);
			}
		}
		return new BlockProfiles(array, array2);
	}

	private static LightShape Classify(Block block)
	{
		if (block is BlockMicroBlock)
		{
			return LightShape.Partial;
		}
		Cuboidf[] collisionBoxes = block.CollisionBoxes;
		if (collisionBoxes == null || collisionBoxes.Length == 0)
		{
			return LightShape.FullCube;
		}
		if (collisionBoxes.Length != 1 || !FillsCell(collisionBoxes[0]))
		{
			return LightShape.Partial;
		}
		return LightShape.FullCube;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static bool FillsCell(Cuboidf box)
	{
		if (box.MinX <= 0f && box.MinY <= 0f && box.MinZ <= 0f && box.MaxX >= 1f && box.MaxY >= 1f)
		{
			return box.MaxZ >= 1f;
		}
		return false;
	}
}
