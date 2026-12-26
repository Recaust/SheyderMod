using System;
using HarmonyLib;
using SheyderMod.Core;
using SheyderMod.Features.BlockLight.Storage;
using Vintagestory.API.MathTools;
using Vintagestory.Common;

namespace SheyderMod.Features.BlockLight.Patches;

[EngineBinding(ModFeature.BlockLightEntities)]
[HarmonyPatch(typeof(WorldMap))]
internal static class RenderLightPatch
{
	private const int ChunkSize = 32;

	private const int Mask = 31;

	[HarmonyPostfix]
	[HarmonyPatch("GetLightRGBSVec4f", new Type[]
	{
		typeof(int),
		typeof(int),
		typeof(int),
		typeof(Vec4f)
	}, new ArgumentType[]
	{
		ArgumentType.Normal,
		ArgumentType.Normal,
		ArgumentType.Normal,
		ArgumentType.Ref
	})]
	private static void Postfix(WorldMap __instance, int posX, int posY, int posZ, Vec4f __result)
	{
		if (__result == null || !BlockLightGates.DirectionalSun)
		{
			return;
		}
		BlockLightRuntime current = BlockLightRuntime.Current;
		if (current == null || current.Sun.IsEmpty || __instance != current.Map || posY >= 32768 || (posX | posY | posZ) < 0 || posX >= __instance.MapSizeX || posY >= __instance.MapSizeY || posZ >= __instance.MapSizeZ)
		{
			return;
		}
		LightTables tables = current.Tables;
		if (tables == null)
		{
			return;
		}
		try
		{
			long chunkIndex = __instance.ChunkIndex3D(posX / 32, posY / 32, posZ / 32);
			byte[] array = current.Sun.Get(chunkIndex);
			if (array != null)
			{
				byte b = array[((posY & 0x1F) * 32 + (posZ & 0x1F)) * 32 + (posX & 0x1F)];
				if (b != byte.MaxValue)
				{
					__result.A = tables.SunFraction(b);
				}
			}
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightEntities, e);
		}
	}

	[HarmonyPostfix]
	[HarmonyPatch("GetLightestRGBVec4f", new Type[]
	{
		typeof(int),
		typeof(int),
		typeof(int),
		typeof(int),
		typeof(Vec4f)
	}, new ArgumentType[]
	{
		ArgumentType.Normal,
		ArgumentType.Normal,
		ArgumentType.Normal,
		ArgumentType.Normal,
		ArgumentType.Ref
	})]
	private static void PostfixLightest(WorldMap __instance, int posX, int posY, int posZ, int height, ref Vec4f lightrgbs)
	{
		if (lightrgbs == null || height < 1 || !BlockLightGates.DirectionalSun)
		{
			return;
		}
		BlockLightRuntime current = BlockLightRuntime.Current;
		if (current == null || current.Sun.IsEmpty || __instance != current.Map || posY >= 32768 || (posX | posY | posZ) < 0 || posX >= __instance.MapSizeX || posZ >= __instance.MapSizeZ)
		{
			return;
		}
		LightTables tables = current.Tables;
		if (tables == null)
		{
			return;
		}
		try
		{
			int maxBaked = -1;
			bool anyBaked = false;
			bool anyVanilla = false;
			int lastChunkY = -1;
			byte[]? array = null;
			for (int i = 0; i < height; i++)
			{
				int y = posY + i;
				if (y >= 32768 || y >= __instance.MapSizeY)
				{
					anyVanilla = true;
					continue;
				}
				int chunkY = y / 32;
				if (chunkY != lastChunkY)
				{
					lastChunkY = chunkY;
					array = current.Sun.Get(__instance.ChunkIndex3D(posX / 32, chunkY, posZ / 32));
				}
				if (array != null)
				{
					byte b = array[((y & 0x1F) * 32 + (posZ & 0x1F)) * 32 + (posX & 0x1F)];
					if (b != byte.MaxValue)
					{
						anyBaked = true;
						if (b > maxBaked)
						{
							maxBaked = b;
						}
						continue;
					}
				}
				anyVanilla = true;
			}
			if (anyBaked && !anyVanilla)
			{
				lightrgbs.A = tables.SunFraction((byte)maxBaked);
			}
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightEntities, e);
		}
	}
}
