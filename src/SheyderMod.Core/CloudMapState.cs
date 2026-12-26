namespace SheyderMod.Core;

public readonly struct CloudMapState
{
	public int TextureId { get; init; }

	public int TileSize { get; init; }

	public double GridOriginX { get; init; }

	public double GridOriginZ { get; init; }

	public double DeckY { get; init; }

	public float LoMin { get; init; }

	public float HiMax { get; init; }

	public bool AnyCloud { get; init; }
}
