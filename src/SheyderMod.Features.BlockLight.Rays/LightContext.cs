using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight.Rays;

internal readonly struct LightContext
{
	internal readonly int MapSizeX;

	internal readonly int MapSizeY;

	internal readonly int MapSizeZ;

	internal readonly int SunBrightness;

	internal readonly IWorldAccessor World;

	internal readonly IChunkProvider Provider;

	internal readonly IBlockAccessor BlockAccess;

	internal readonly IList<Block> BlockTypes;

	internal readonly BlockProfiles Profiles;

	private LightContext(int mapSizeX, int mapSizeY, int mapSizeZ, int sunBrightness, IWorldAccessor world, IChunkProvider provider, IBlockAccessor blockAccess, IList<Block> blockTypes, BlockProfiles profiles)
	{
		MapSizeX = mapSizeX;
		MapSizeY = mapSizeY;
		MapSizeZ = mapSizeZ;
		SunBrightness = sunBrightness;
		World = world;
		Provider = provider;
		BlockAccess = blockAccess;
		BlockTypes = blockTypes;
		Profiles = profiles;
	}

	internal static LightContext From(ClientMain game)
	{
		IList<Block> blocks = game.Blocks;
		ClientWorldMap worldMap = game.WorldMap;
		return new LightContext(worldMap.MapSizeX, worldMap.MapSizeY, worldMap.MapSizeZ, worldMap.SunBrightness, game, worldMap, worldMap.RelaxedBlockAccess, blocks, BlockProfiles.For(blocks));
	}
}
