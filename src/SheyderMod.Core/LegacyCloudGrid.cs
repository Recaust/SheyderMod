using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.GameContent;

namespace SheyderMod.Core;

internal sealed class LegacyCloudGrid(ICoreClientAPI capi, WeatherSystemClient weather, FieldInfo tilesField, FieldInfo committedField) : CloudTileGrid(capi, weather)
{
	private readonly FieldInfo _tilesField = tilesField;

	private readonly FieldInfo _committedField = committedField;

	private CloudTile[]? _tiles;

	internal static LegacyCloudGrid? TryCreate(ICoreClientAPI capi)
	{
		if (!(capi.ModLoader.GetModSystem<WeatherSystemBase>() is WeatherSystemClient weather))
		{
			return null;
		}
		FieldInfo field = typeof(CloudRenderer).GetField("Tiles", BindingFlags.Instance | BindingFlags.NonPublic);
		FieldInfo field2 = typeof(CloudRenderer).GetField("committedState", BindingFlags.Instance | BindingFlags.NonPublic);
		if (!(field == null) && !(field2 == null))
		{
			return new LegacyCloudGrid(capi, weather, field, field2);
		}
		return null;
	}

	internal override bool Refresh()
	{
		CloudRenderer cloudRenderer = Weather.cloudRenderer;
		if (cloudRenderer == null)
		{
			return false;
		}
		_tiles = _tilesField.GetValue(cloudRenderer) as CloudTile[];
		if (_tiles != null && _committedField.GetValue(cloudRenderer) is CloudTilesState cloudTilesState)
		{
			return Commit(cloudRenderer.CloudTileSize, cloudRenderer.CloudTileLength, _tiles.Length, cloudTilesState.CenterTilePos, cloudRenderer.windOffsetX, cloudRenderer.windOffsetZ);
		}
		return false;
	}

	private protected override float OcclusionAtIndex(int ix, int iz)
	{
		CloudTile cloudTile = _tiles[ix * TileLength + iz];
		if (cloudTile != null)
		{
			return CloudTileGrid.TileOcclusion(cloudTile.SelfThickness, cloudTile.CloudOpaqueness);
		}
		return -1f;
	}
}
