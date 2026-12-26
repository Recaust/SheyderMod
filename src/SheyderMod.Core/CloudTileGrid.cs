using System;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SheyderMod.Core;

internal abstract class CloudTileGrid(ICoreClientAPI capi, WeatherSystemClient weather)
{
	private protected readonly ICoreClientAPI Capi = capi;

	private protected readonly WeatherSystemClient Weather = weather;

	private int _centerTileX;

	private int _centerTileZ;

	private double _windOffsetX;

	private double _windOffsetZ;

	private const float InvShortMax = 1f / 32767f;

	private const double CoverageReach = 3.0;

	internal int TileSize { get; private set; }

	internal int TileLength { get; private set; }

	internal double CloudLayerY { get; private set; }

	internal abstract bool Refresh();

	private protected abstract float OcclusionAtIndex(int ix, int iz);

	private protected bool Commit(int tileSize, int tileLength, int tileArrayLength, Vec3i? centerTile, double windOffsetX, double windOffsetZ)
	{
		if (tileSize <= 0 || tileLength <= 0 || centerTile == null)
		{
			return false;
		}
		if (tileArrayLength < tileLength * tileLength)
		{
			return false;
		}
		TileSize = tileSize;
		TileLength = tileLength;
		_centerTileX = centerTile.X;
		_centerTileZ = centerTile.Z;
		_windOffsetX = windOffsetX;
		_windOffsetZ = windOffsetZ;
		CloudLayerY = (double)Weather.CloudLevelRel * (double)Capi.World.BlockAccessor.MapSizeY + 0.5;
		return true;
	}

	internal void GridOrigin(out double x, out double z)
	{
		double num = (double)TileLength * 0.5 * (double)TileSize;
		x = (double)_centerTileX * (double)TileSize + _windOffsetX - num;
		z = (double)_centerTileZ * (double)TileSize + _windOffsetZ - num;
	}

	internal float OcclusionAtWorld(double worldX, double worldZ)
	{
		double num = (worldX - (double)_centerTileX * (double)TileSize - _windOffsetX) / (double)TileSize;
		double num2 = (worldZ - (double)_centerTileZ * (double)TileSize - _windOffsetZ) / (double)TileSize;
		int num3 = (int)Math.Floor(num);
		int num4 = (int)Math.Floor(num2);
		int num5 = TileLength / 2;
		int num6 = num3 + num5;
		int num7 = num4 + num5;
		if (num6 < 0 || num6 >= TileLength || num7 < 0 || num7 >= TileLength)
		{
			return -1f;
		}
		int ix = Math.Min(num6 + 1, TileLength - 1);
		int iz = Math.Min(num7 + 1, TileLength - 1);
		float num8 = OcclusionAtIndex(num6, num7);
		float num9 = OcclusionAtIndex(ix, num7);
		float num10 = OcclusionAtIndex(num6, iz);
		float num11 = OcclusionAtIndex(ix, iz);
		if (num8 < 0f || num9 < 0f || num10 < 0f || num11 < 0f)
		{
			return -1f;
		}
		float num12 = (float)(num - (double)num3);
		float num13 = (float)(num2 - (double)num4);
		float num14 = num8 + (num9 - num8) * num12;
		float num15 = num10 + (num11 - num10) * num12;
		return num14 + (num15 - num14) * num13;
	}

	internal float CoverageAround(double worldX, double worldZ, double heightAbove)
	{
		double num = (worldX - (double)_centerTileX * (double)TileSize - _windOffsetX) / (double)TileSize;
		double num2 = (worldZ - (double)_centerTileZ * (double)TileSize - _windOffsetZ) / (double)TileSize;
		int num3 = (int)Math.Floor(num);
		int num4 = (int)Math.Floor(num2);
		double num5 = heightAbove / (double)TileSize;
		double num6 = num5 * num5;
		int num7 = TileLength / 2;
		int num8 = Math.Min((int)Math.Ceiling(3.0 * num5), num7);
		double num9 = (double)num8 * (double)num8;
		double num10 = 0.0;
		double num11 = 0.0;
		for (int i = num4 - num8; i <= num4 + num8 + 1; i++)
		{
			int num12 = i + num7;
			if (num12 < 0 || num12 >= TileLength)
			{
				continue;
			}
			double num13 = (double)i - num2;
			for (int j = num3 - num8; j <= num3 + num8 + 1; j++)
			{
				int num14 = j + num7;
				if (num14 < 0 || num14 >= TileLength)
				{
					continue;
				}
				double num15 = (double)j - num;
				double num16 = num15 * num15 + num13 * num13;
				if (!(num16 > num9))
				{
					float num17 = OcclusionAtIndex(num14, num12);
					if (!(num17 < 0f))
					{
						double num18 = num6 + num16;
						double num19 = 1.0 / (num18 * num18);
						num10 += (double)num17 * num19;
						num11 += num19;
					}
				}
			}
		}
		if (!(num11 > 0.0))
		{
			return -1f;
		}
		return (float)(num10 / num11);
	}

	private protected static float TileOcclusion(short selfThickness, short cloudOpaqueness)
	{
		return Math.Clamp((float)cloudOpaqueness * (1f / 32767f) * Math.Min(1f, (float)selfThickness * (10f / 32767f)), 0f, 1f);
	}
}
