using System;
using System.Collections.Generic;
using SheyderMod.Features.BlockLight.Bake;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SheyderMod.Features.BlockLight.Rays;

internal static class SunRay
{
	private const int ChunkSize = 32;

	[ThreadStatic]
	private static Dictionary<long, Vec3f?[]?>? directionCache;

	[ThreadStatic]
	private static double passPhaseDays;

	[ThreadStatic]
	private static SunBakeStats? stats;

	private static readonly Vec3f[] SkyDirections = new Vec3f[12]
	{
		new Vec3f(0.5528f, 0.8333f, 0f),
		new Vec3f(0f, 0.8333f, 0.5528f),
		new Vec3f(-0.5528f, 0.8333f, 0f),
		new Vec3f(0f, 0.8333f, -0.5528f),
		new Vec3f(0.75f, 0.5f, 0.433f),
		new Vec3f(-0.433f, 0.5f, 0.75f),
		new Vec3f(-0.75f, 0.5f, -0.433f),
		new Vec3f(0.433f, 0.5f, -0.75f),
		new Vec3f(0.493f, 0.1667f, 0.8539f),
		new Vec3f(-0.8539f, 0.1667f, 0.493f),
		new Vec3f(-0.493f, 0.1667f, -0.8539f),
		new Vec3f(0.8539f, 0.1667f, -0.493f)
	};

	private const int FlatRing = 8;

	private const int SkyRayMaxSteps = 64;

	internal static void BeginPass(double phaseDays, SunBakeStats? measure)
	{
		if (directionCache == null)
		{
			directionCache = new Dictionary<long, Vec3f[]>();
		}
		directionCache.Clear();
		ChunkCursor.Reset();
		passPhaseDays = phaseDays;
		stats = measure;
	}

	internal static void EndPass()
	{
		ChunkCursor.Reset();
		stats = null;
	}

	internal static float SkyVisibility(in LightContext ctx, int x, int y, int z, BlockPos tmpPos, bool openAbove)
	{
		int num = (openAbove ? 8 : 0);
		SunBakeStats sunBakeStats = stats;
		if (sunBakeStats != null)
		{
			sunBakeStats.SkyRays += SkyDirections.Length - num;
		}
		int num2 = num;
		for (int i = num; i < SkyDirections.Length; i++)
		{
			if (CanReachSky(in ctx, (double)x + 0.5, (double)y + 0.5, (double)z + 0.5, SkyDirections[i], tmpPos, 64))
			{
				num2++;
			}
		}
		return (float)num2 / (float)SkyDirections.Length;
	}

	internal static bool CanSeeSun(in LightContext ctx, int x, int y, int z, BlockPos tmpPos)
	{
		Vec3f[] sunDirections = GetSunDirections(in ctx, x, y, z);
		if (sunDirections == null)
		{
			return false;
		}
		SunBakeStats sunBakeStats = stats;
		foreach (Vec3f vec3f in sunDirections)
		{
			if (!(vec3f == null) && !(vec3f.Y <= 0f))
			{
				if (sunBakeStats != null)
				{
					sunBakeStats.SunRays++;
				}
				if (CanReachSky(in ctx, (double)x + 0.5, (double)y + 0.5, (double)z + 0.5, vec3f, tmpPos))
				{
					return true;
				}
			}
		}
		foreach (Vec3f vec3f2 in sunDirections)
		{
			if (vec3f2 != null && vec3f2.Y > 0f && FaceCornersReachSky(in ctx, x, y, z, vec3f2, tmpPos, sunBakeStats))
			{
				return true;
			}
		}
		return false;
	}

	private static bool FaceCornersReachSky(in LightContext ctx, int x, int y, int z, Vec3f sun, BlockPos tmpPos, SunBakeStats? measure)
	{
		float num = Math.Abs(sun.X);
		float num2 = Math.Abs(sun.Y);
		float num3 = Math.Abs(sun.Z);
		int num4 = ((!(num >= num2) || !(num >= num3)) ? ((num2 >= num3) ? 1 : 2) : 0);
		double num5 = num4 switch
		{
			0 => (sun.X >= 0f) ? 0.8 : 0.2, 
			1 => (sun.Y >= 0f) ? 0.8 : 0.2, 
			_ => (sun.Z >= 0f) ? 0.8 : 0.2, 
		};
		for (int i = 0; i < 4; i++)
		{
			double num6 = (((i & 2) == 0) ? 0.2 : 0.8);
			double num7 = (((i & 1) == 0) ? 0.2 : 0.8);
			double num8 = ((num4 == 0) ? num5 : num6);
			double num9 = num4 switch
			{
				0 => num6, 
				1 => num5, 
				_ => num7, 
			};
			double num10 = ((num4 == 2) ? num5 : num7);
			if (measure != null)
			{
				measure.CornerRays++;
			}
			if (CanReachSky(in ctx, (double)x + num8, (double)y + num9, (double)z + num10, sun, tmpPos))
			{
				return true;
			}
		}
		return false;
	}

	private static Vec3f?[]? GetSunDirections(in LightContext ctx, int x, int y, int z)
	{
		long key = MapUtil.Index2dL(x, z, ctx.MapSizeX);
		if (!directionCache.TryGetValue(key, out Vec3f[] value))
		{
			Vec3f[] array = new Vec3f[5];
			value = (SunSchedule.TryGetSunDirections(in ctx, x, y, z, passPhaseDays, array) ? array : null);
			directionCache[key] = value;
		}
		return value;
	}

	private static bool CanReachSky(in LightContext ctx, double startX, double startY, double startZ, Vec3f sun, BlockPos tmpPos, int maxSteps = int.MaxValue)
	{
		int num = (int)Math.Floor(startX);
		int num2 = (int)Math.Floor(startY);
		int num3 = (int)Math.Floor(startZ);
		int num4 = Math.Sign(sun.X);
		int num5 = Math.Sign(sun.Y);
		int num6 = Math.Sign(sun.Z);
		double num7 = RayGeometry.FirstVoxelCrossing(startX, sun.X, num4);
		double num8 = RayGeometry.FirstVoxelCrossing(startY, sun.Y, num5);
		double num9 = RayGeometry.FirstVoxelCrossing(startZ, sun.Z, num6);
		double num10 = ((num4 == 0) ? double.PositiveInfinity : ((double)(1f / Math.Abs(sun.X))));
		double num11 = ((num5 == 0) ? double.PositiveInfinity : ((double)(1f / Math.Abs(sun.Y))));
		double num12 = ((num6 == 0) ? double.PositiveInfinity : ((double)(1f / Math.Abs(sun.Z))));
		double num13 = ((double)ctx.MapSizeY - startY) / (double)sun.Y;
		if (sun.X > 0f)
		{
			num13 = Math.Min(num13, ((double)ctx.MapSizeX - startX) / (double)sun.X);
		}
		else if (sun.X < 0f)
		{
			num13 = Math.Min(num13, (0.0 - startX) / (double)sun.X);
		}
		if (sun.Z > 0f)
		{
			num13 = Math.Min(num13, ((double)ctx.MapSizeZ - startZ) / (double)sun.Z);
		}
		else if (sun.Z < 0f)
		{
			num13 = Math.Min(num13, (0.0 - startZ) / (double)sun.Z);
		}
		double endX = startX + (double)sun.X * num13;
		double endY = startY + (double)sun.Y * num13;
		double endZ = startZ + (double)sun.Z * num13;
		int num14 = int.MinValue;
		int num15 = int.MinValue;
		IMapChunk mapChunk = null;
		int num16 = int.MinValue;
		int num17 = int.MinValue;
		int num18 = int.MinValue;
		IWorldChunk worldChunk = null;
		bool result = true;
		int num19 = 0;
		while (num2 < ctx.MapSizeY)
		{
			if (num19++ >= maxSteps)
			{
				result = false;
				break;
			}
			if (num7 <= num8 && num7 <= num9)
			{
				num += num4;
				num7 += num10;
			}
			else if (num8 <= num9)
			{
				num2 += num5;
				num8 += num11;
			}
			else
			{
				num3 += num6;
				num9 += num12;
			}
			if (num < 0 || num3 < 0 || num >= ctx.MapSizeX || num3 >= ctx.MapSizeZ)
			{
				break;
			}
			int num20 = num / 32;
			int num21 = num3 / 32;
			if (num20 != num14 || num21 != num15)
			{
				num14 = num20;
				num15 = num21;
				mapChunk = ChunkCursor.GetMap(in ctx, num14, num15);
				if (mapChunk == null)
				{
					result = false;
					break;
				}
			}
			int num22 = num3 % 32 * 32 + num % 32;
			if (num2 > mapChunk.RainHeightMap[num22])
			{
				break;
			}
			int num23 = num2 / 32;
			if (num14 != num16 || num23 != num17 || num15 != num18)
			{
				num16 = num14;
				num17 = num23;
				num18 = num15;
				worldChunk = ChunkCursor.Get(in ctx, num16, num17, num18);
				if (worldChunk == null)
				{
					result = false;
					break;
				}
			}
			int index3d = (num2 % 32 * 32 + num3 % 32) * 32 + num % 32;
			tmpPos.Set(num, num2, num3);
			if (Occlusion.BlocksRay(in ctx, worldChunk, index3d, tmpPos, startX, startY, startZ, endX, endY, endZ))
			{
				result = false;
				break;
			}
		}
		SunBakeStats sunBakeStats = stats;
		if (sunBakeStats != null)
		{
			sunBakeStats.Steps += num19;
		}
		return result;
	}
}
