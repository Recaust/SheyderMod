using System;
using System.Reflection;
using FluffyClouds;
using Vintagestory.API.Client;
using Vintagestory.GameContent;

namespace SheyderMod.Core;

internal sealed class CloudMapGrid(ICoreClientAPI capi, WeatherSystemClient weather, FluffyCloudsModSystem modSystem, FieldInfo mapField) : CloudTileGrid(capi, weather)
{
	private readonly FluffyCloudsModSystem _modSystem = modSystem;

	private readonly FieldInfo _mapField = mapField;

	private FluffyClouds.CloudTile[]? _tiles;

	private const float UndulationSwing = 1.5f;

	internal int TextureMap { get; private set; }

	internal static CloudMapGrid? TryCreate(ICoreClientAPI capi)
	{
		if (!(capi.ModLoader.GetModSystem<WeatherSystemBase>() is WeatherSystemClient weather))
		{
			return null;
		}
		FluffyCloudsModSystem modSystem = capi.ModLoader.GetModSystem<FluffyCloudsModSystem>();
		if (modSystem == null)
		{
			return null;
		}
		FieldInfo field = typeof(FluffyCloudsModSystem).GetField("map", BindingFlags.Instance | BindingFlags.NonPublic);
		if (!(field == null))
		{
			return new CloudMapGrid(capi, weather, modSystem, field);
		}
		return null;
	}

	internal override bool Refresh()
	{
		if (!(_mapField.GetValue(_modSystem) is CloudRendererMap cloudRendererMap))
		{
			return false;
		}
		_tiles = cloudRendererMap.Tiles;
		TextureMap = cloudRendererMap.TextureMap;
		if (_tiles != null)
		{
			return Commit(cloudRendererMap.CloudTileSize, cloudRendererMap.CloudTileLength, _tiles.Length, cloudRendererMap.committedState?.CenterTilePos, cloudRendererMap.windOffsetX, cloudRendererMap.windOffsetZ);
		}
		return false;
	}

	private protected override float OcclusionAtIndex(int ix, int iz)
	{
		FluffyClouds.CloudTile cloudTile = _tiles[ix * TileLength + iz];
		if (cloudTile != null)
		{
			return CloudTileGrid.TileOcclusion(cloudTile.SelfThickness, cloudTile.CloudOpaqueness);
		}
		return -1f;
	}

	internal void ScanShape(out float loMin, out float hiMax, out bool anyCloud)
	{
		loMin = 0f;
		hiMax = 0f;
		anyCloud = false;
		FluffyClouds.CloudTile[] tiles = _tiles;
		if (tiles == null)
		{
			return;
		}
		foreach (FluffyClouds.CloudTile cloudTile in tiles)
		{
			if (cloudTile == null)
			{
				continue;
			}
			float num = (float)cloudTile.SelfThickness * (1f / 32767f);
			float num2 = (float)cloudTile.UndulatingCloudMode * (1f / 32767f);
			if ((float)cloudTile.CloudOpaqueness * (1f / 32767f) * Math.Min(1f, 10f * num) <= 0.001f && num2 <= 0.001f)
			{
				continue;
			}
			float num3 = (float)cloudTile.ThinCloudMode * (1f / 32767f);
			float num4 = num - 0.1f;
			float num5 = (500f - 500f * num3) * Math.Max(0f, 1f - 3f * num3) * num4 * num4;
			float num6 = 37.5f * num2;
			float num7 = (-12.5f - 0.05f * num5 - num6) / 50f;
			float num8 = (12.5f + num5 + num6) / 50f;
			if (!anyCloud)
			{
				loMin = num7;
				hiMax = num8;
				anyCloud = true;
				continue;
			}
			if (num7 < loMin)
			{
				loMin = num7;
			}
			if (num8 > hiMax)
			{
				hiMax = num8;
			}
		}
	}
}
