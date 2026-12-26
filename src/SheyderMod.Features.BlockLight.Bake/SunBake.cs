using System;
using System.Collections.Generic;
using SheyderMod.Features.BlockLight.Rays;
using SheyderMod.Features.BlockLight.Storage;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight.Bake;

internal static class SunBake
{
	private const int ChunkSize = 32;

	private const int MaxSkirt = 4;

	[ThreadStatic]
	private static byte[]? levels;

	[ThreadStatic]
	private static int[]? skyFloors;

	[ThreadStatic]
	private static int[]? rainTops;

	[ThreadStatic]
	private static int[]? shadowHeights;

	[ThreadStatic]
	private static int[]? blockerTops;

	[ThreadStatic]
	private static int[]? rayFloors;

	[ThreadStatic]
	private static Queue<int>? spill;

	[ThreadStatic]
	private static BlockPos? tmpPos;

	[ThreadStatic]
	private static byte[]? pendingEntry;

	private static byte[] PendingEntry()
	{
		byte[] array = pendingEntry;
		if (array == null)
		{
			array = new byte[32768];
			Array.Fill(array, byte.MaxValue);
			pendingEntry = array;
		}
		return array;
	}

	internal static bool Bake(in LightContext ctx, SunVolume volume, SunBlockerHeights blockers, ClientChunk[] column, int chunkX, int chunkZ, double phaseDays, SunBakeStats? stats)
	{
		Vec3f sunDirection = SunSchedule.GetSunDirection(in ctx, chunkX * 32, ctx.MapSizeY - 1, chunkZ * 32, phaseDays);
		if (sunDirection == null || sunDirection.Y <= 0f)
		{
			if (stats != null)
			{
				stats.Skipped = "sun below the horizon, cleared";
			}
			return ClearColumn(in ctx, volume, column.Length, chunkX, chunkZ);
		}
		int sunBrightness = ctx.SunBrightness;
		int num = AmbientCeiling(sunBrightness);
		int num2 = Math.Min(num, 4);
		int num3 = 32 + 2 * num2;
		int originX = chunkX * 32 - num2;
		int originZ = chunkZ * 32 - num2;
		int[] floors = skyFloors ?? (skyFloors = new int[1600]);
		int[] tops = rainTops ?? (rainTops = new int[1600]);
		int[] solidTops = blockerTops ?? (blockerTops = new int[1600]);
		int[] skipRaysFrom = rayFloors ?? (rayFloors = new int[1600]);
		int[] array = shadowHeights ?? (shadowHeights = new int[1600]);
		if (!SunShadowHeights.TryCompute(in ctx, blockers, originX, originZ, num3, phaseDays, array))
		{
			Array.Fill(array, -1, 0, num3 * num3);
		}
		if (stats != null)
		{
			stats.ShadowMs = stats.Lap();
		}
		int num4 = ResolveSkyFloors(in ctx, blockers, originX, originZ, num3, array, floors, tops, solidTops, skipRaysFrom);
		if (num4 < 0)
		{
			if (stats != null)
			{
				stats.Skipped = "nothing below the sky floor, cleared";
			}
			return ClearColumn(in ctx, volume, column.Length, chunkX, chunkZ);
		}
		if (stats != null)
		{
			stats.FloorsMs = stats.Lap();
			stats.BandTop = num4;
		}
		int num5 = num4 + 1;
		byte[] array2 = EnsureLevels(num3, num5);
		Array.Clear(array2, 0, num3 * num3 * num5);
		MarkDirectlyLit(in ctx, array2, floors, tops, solidTops, skipRaysFrom, originX, originZ, num3, num4, sunBrightness, stats);
		if (stats != null)
		{
			stats.RaysMs = stats.Lap();
		}
		SpreadSpill(in ctx, array2, originX, originZ, num3, num4, sunBrightness, num);
		if (stats != null)
		{
			stats.SpillMs = stats.Lap();
		}
		bool result = Publish(in ctx, volume, array2, floors, column, chunkX, chunkZ, num3, num2, num4);
		if (stats != null)
		{
			stats.PublishMs = stats.Lap();
		}
		return result;
	}

	private static int AmbientCeiling(int sunLevel)
	{
		return Math.Max(1, sunLevel / 8);
	}

	private static int ResolveSkyFloors(in LightContext ctx, SunBlockerHeights blockers, int originX, int originZ, int size, int[] heights, int[] floors, int[] tops, int[] solidTops, int[] skipRaysFrom)
	{
		int num = -1;
		int num2 = ctx.MapSizeY - 1;
		IMapChunk mapChunk = null;
		SunBlockerHeights.Entry entry = null;
		int num3 = int.MinValue;
		int num4 = int.MinValue;
		for (int i = 0; i < size; i++)
		{
			int num5 = originZ + i;
			for (int j = 0; j < size; j++)
			{
				int num6 = i * size + j;
				int num7 = originX + j;
				if (num7 < 0 || num5 < 0 || num7 >= ctx.MapSizeX || num5 >= ctx.MapSizeZ)
				{
					floors[num6] = (skipRaysFrom[num6] = 0);
					tops[num6] = (solidTops[num6] = -1);
					continue;
				}
				int num8 = num7 / 32;
				int num9 = num5 / 32;
				if (num8 != num3 || num9 != num4)
				{
					num3 = num8;
					num4 = num9;
					mapChunk = ctx.BlockAccess.GetMapChunk(num3, num4);
					entry = ((mapChunk == null) ? null : blockers.Get(in ctx, num3, num4));
				}
				if (mapChunk == null)
				{
					floors[num6] = (skipRaysFrom[num6] = num2 + 1);
					tops[num6] = (solidTops[num6] = num2);
					continue;
				}
				int num10 = num5 % 32 * 32 + num7 % 32;
				int num11 = mapChunk.RainHeightMap[num10];
				int num12 = ((int?)((entry != null) ? new short?(entry.Heights[num10]) : ((short?)null))) ?? num11;
				int val = heights[num6];
				int num13 = (floors[num6] = Math.Min(Math.Max(num11, val) + 1, num2 + 1));
				tops[num6] = num11;
				solidTops[num6] = num12;
				skipRaysFrom[num6] = Math.Min(Math.Max(num12, val) + 1, num13);
				if (num13 - 1 > num)
				{
					num = num13 - 1;
				}
			}
		}
		return Math.Min(num, num2);
	}

	private static void MarkDirectlyLit(in LightContext ctx, byte[] values, int[] floors, int[] tops, int[] solidTops, int[] skipRaysFrom, int originX, int originZ, int size, int bandMax, int sunLevel, SunBakeStats? stats)
	{
		BlockPos blockPos = tmpPos ?? (tmpPos = new BlockPos(0));
		int num = size * size;
		byte b = (byte)sunLevel;
		for (int i = 0; i < size; i++)
		{
			int num2 = originZ + i;
			if (num2 < 0 || num2 >= ctx.MapSizeZ)
			{
				continue;
			}
			for (int j = 0; j < size; j++)
			{
				int num3 = originX + j;
				if (num3 < 0 || num3 >= ctx.MapSizeX)
				{
					continue;
				}
				int num4 = i * size + j;
				int num5 = floors[num4];
				int num6 = tops[num4];
				int solidTop = solidTops[num4];
				int num7 = skipRaysFrom[num4];
				for (int k = num5; k <= bandMax; k++)
				{
					values[k * num + num4] = b;
				}
				int num8 = Math.Min(num5 - 1, bandMax);
				for (int num9 = num8 / 32; num9 >= 0; num9--)
				{
					IWorldChunk worldChunk = ChunkCursor.Get(in ctx, num3 / 32, num9, num2 / 32);
					if (worldChunk != null)
					{
						int num10 = num2 % 32 * 32 + num3 % 32;
						for (int num11 = Math.Min(num8, num9 * 32 + 32 - 1); num11 >= num9 * 32; num11--)
						{
							int sunlight = worldChunk.Lighting.GetSunlight(num11 % 32 * 32 * 32 + num10);
							if (sunlight != 0)
							{
								if (num11 >= num7)
								{
									values[num11 * num + num4] = b;
									if (stats != null)
									{
										stats.SkippedUnderCover++;
									}
								}
								else
								{
									bool flag = SunRay.CanSeeSun(in ctx, num3, num11, num2, blockPos);
									if (stats != null)
									{
										CountTested(stats, num11, num6, solidTop, flag);
									}
									if (flag)
									{
										values[num11 * num + num4] = b;
									}
									else
									{
										float sky = SunRay.SkyVisibility(in ctx, num3, num11, num2, blockPos, num11 > num6);
										values[num11 * num + num4] = Ambient(sunlight, sky, sunLevel);
									}
								}
							}
						}
					}
				}
			}
		}
	}

	private static void CountTested(SunBakeStats stats, int y, int rainTop, int solidTop, bool seesSun)
	{
		stats.Tested++;
		if (seesSun)
		{
			stats.LitByRay++;
		}
		if (y > rainTop)
		{
			stats.InShadowBand++;
		}
		else if (y > solidTop)
		{
			stats.UnderVegetation++;
		}
	}

	private static byte Ambient(int vanilla, float sky, int sunLevel)
	{
		float ambientFloor = BlockLightGates.AmbientFloor;
		float num = Math.Min((float)vanilla / (float)sunLevel, 1f);
		float num2 = ambientFloor * num * num + (1f - ambientFloor) * sky;
		return (byte)((float)vanilla * BlockLightGates.ShadowBrightness * num2 + 0.5f);
	}

	private static void SpreadSpill(in LightContext ctx, byte[] values, int originX, int originZ, int size, int bandMax, int sunLevel, int ceiling)
	{
		Queue<int> queue = spill ?? (spill = new Queue<int>());
		queue.Clear();
		int num = size * size;
		for (int i = 0; i <= bandMax; i++)
		{
			int num2 = i * num;
			for (int j = 0; j < num; j++)
			{
				if (values[num2 + j] == sunLevel && HasDarkerNeighbour(values, size, bandMax, i, j, ceiling))
				{
					queue.Enqueue(num2 + j);
				}
			}
		}
		BlockPos blockPos = tmpPos ?? (tmpPos = new BlockPos(0));
		while (queue.Count > 0)
		{
			int num3 = queue.Dequeue();
			int num4 = values[num3];
			int num5 = num3 / num;
			int num6 = num3 - num5 * num;
			int num7 = num6 / size;
			int num8 = num6 - num7 * size;
			for (int k = 0; k < 6; k++)
			{
				Vec3i vec3i = BlockFacing.ALLNORMALI[k];
				int num9 = num8 + vec3i.X;
				int num10 = num5 + vec3i.Y;
				int num11 = num7 + vec3i.Z;
				if (num9 < 0 || num11 < 0 || num10 < 0 || num9 >= size || num11 >= size || num10 > bandMax)
				{
					continue;
				}
				int num12 = (num10 * size + num11) * size + num9;
				if (values[num12] >= ceiling)
				{
					continue;
				}
				int num13 = originX + num9;
				int num14 = originZ + num11;
				if (num13 < 0 || num14 < 0 || num13 >= ctx.MapSizeX || num14 >= ctx.MapSizeZ)
				{
					continue;
				}
				IWorldChunk worldChunk = ChunkCursor.Get(in ctx, num13 / 32, num10 / 32, num14 / 32);
				if (worldChunk == null)
				{
					continue;
				}
				int index3d = (num10 % 32 * 32 + num14 % 32) * 32 + num13 % 32;
				if (worldChunk.Lighting.GetSunlight(index3d) == 0)
				{
					continue;
				}
				int num15 = Math.Min(num4 - 1 - worldChunk.GetLightAbsorptionAt(index3d, blockPos.Set(num13, num10, num14), ctx.BlockTypes), ceiling);
				if (num15 > values[num12])
				{
					values[num12] = (byte)num15;
					if (num15 > 1)
					{
						queue.Enqueue(num12);
					}
				}
			}
		}
	}

	private static bool HasDarkerNeighbour(byte[] values, int size, int bandMax, int y, int index, int ceiling)
	{
		int num = index / size;
		int num2 = index - num * size;
		for (int i = 0; i < 6; i++)
		{
			Vec3i vec3i = BlockFacing.ALLNORMALI[i];
			int num3 = num2 + vec3i.X;
			int num4 = y + vec3i.Y;
			int num5 = num + vec3i.Z;
			if (num3 >= 0 && num5 >= 0 && num4 >= 0 && num3 < size && num5 < size && num4 <= bandMax && values[(num4 * size + num5) * size + num3] < ceiling)
			{
				return true;
			}
		}
		return false;
	}

	private static bool Publish(in LightContext ctx, SunVolume volume, byte[] values, int[] floors, ClientChunk[] column, int chunkX, int chunkZ, int size, int skirt, int bandMax)
	{
		int num = size * size;
		int num2 = 1024;
		bool flag = false;
		for (int i = 0; i < column.Length; i++)
		{
			long chunkIndex = ctx.Provider.ChunkIndex3D(chunkX, i, chunkZ);
			bool flag2 = volume.Get(chunkIndex) != null;
			byte[] array = PendingEntry();
			bool flag3 = false;
			int num3 = i * 32;
			if (num3 <= bandMax)
			{
				IChunkLight lighting = column[i].Lighting;
				int val = Math.Min(bandMax, num3 + 32 - 1);
				for (int j = 0; j < 32; j++)
				{
					for (int k = 0; k < 32; k++)
					{
						int num4 = (j + skirt) * size + k + skirt;
						int num5 = j * 32 + k;
						int num6 = Math.Min(val, floors[num4] - 1);
						for (int l = num3; l <= num6; l++)
						{
							byte b = values[l * num + num4];
							int num7 = (l - num3) * num2 + num5;
							if (b != lighting.GetSunlight(num7))
							{
								array[num7] = b;
								flag3 = true;
							}
						}
					}
				}
			}
			if (flag3)
			{
				volume.Publish(chunkIndex, array);
				pendingEntry = null;
			}
			else if (flag2)
			{
				volume.Remove(chunkIndex);
			}
			flag |= flag3 | flag2;
		}
		return flag;
	}

	private static bool ClearColumn(in LightContext ctx, SunVolume volume, int height, int chunkX, int chunkZ)
	{
		bool flag = false;
		for (int i = 0; i < height; i++)
		{
			flag |= volume.Remove(ctx.Provider.ChunkIndex3D(chunkX, i, chunkZ));
		}
		return flag;
	}

	private static byte[] EnsureLevels(int size, int bandHeight)
	{
		int num = size * size * bandHeight;
		byte[] array = levels;
		if (array == null || array.Length < num)
		{
			array = (levels = new byte[num]);
		}
		return array;
	}
}
