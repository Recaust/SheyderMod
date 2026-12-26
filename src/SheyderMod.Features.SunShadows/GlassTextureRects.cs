using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace SheyderMod.Features.SunShadows;

internal sealed class GlassTextureRects
{
	internal const int MaxRects = 96;

	private const string GlassDir = "textures/block/glass/";

	private static readonly string[] Rotations = new string[4] { "", "@90", "@180", "@270" };

	private float[][] _rects = Array.Empty<float[]>();

	private int[] _counts = Array.Empty<int>();

	private bool _built;

	internal void Invalidate()
	{
		_built = false;
	}

	internal int Count(int page)
	{
		if (page >= _counts.Length)
		{
			return 0;
		}
		return _counts[page];
	}

	internal float[] Rects(int page)
	{
		if (page >= _rects.Length)
		{
			return Array.Empty<float>();
		}
		return _rects[page];
	}

	internal bool EnsureBuilt(ICoreClientAPI capi)
	{
		if (_built)
		{
			return true;
		}
		ITextureAtlasAPI blockTextureAtlas = capi.BlockTextureAtlas;
		if (blockTextureAtlas?.AtlasTextures == null || blockTextureAtlas.AtlasTextures.Count == 0)
		{
			return false;
		}
		_built = true;
		int count = blockTextureAtlas.AtlasTextures.Count;
		List<float>[] array = new List<float>[count];
		foreach (AssetLocation location in capi.Assets.GetLocations("textures/block/glass/"))
		{
			string path = location.Path;
			if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
			{
				continue;
			}
			string text = path;
			int length = "textures/".Length;
			string text2 = text.Substring(length, text.Length - 4 - length);
			string[] rotations = Rotations;
			foreach (string text3 in rotations)
			{
				TextureAtlasPosition textureAtlasPosition = blockTextureAtlas[new AssetLocation(location.Domain, text2 + text3)];
				if (textureAtlasPosition != null && textureAtlasPosition.atlasNumber < count)
				{
					List<float>[] array2 = array;
					int atlasNumber = textureAtlasPosition.atlasNumber;
					List<float> list = array2[atlasNumber] ?? (array2[atlasNumber] = new List<float>());
					if (list.Count >= 384)
					{
						capi.Logger.Warning("[SheyderMod] Colored glass: more than {0} glass textures on atlas page {1}; '{2}' does not colour light.", 96, textureAtlasPosition.atlasNumber, location);
					}
					else
					{
						list.Add(textureAtlasPosition.x1);
						list.Add(textureAtlasPosition.y1);
						list.Add(textureAtlasPosition.x2);
						list.Add(textureAtlasPosition.y2);
					}
				}
			}
		}
		_rects = new float[count][];
		_counts = new int[count];
		for (int i = 0; i < count; i++)
		{
			_rects[i] = array[i]?.ToArray() ?? Array.Empty<float>();
			_counts[i] = _rects[i].Length / 4;
		}
		return true;
	}

	internal bool Contains(int page, float u, float v, ref int hint)
	{
		int num = Count(page);
		if (num == 0)
		{
			return false;
		}
		float[] r = _rects[page];
		if (hint >= 0 && hint < num && Inside(r, hint, u, v))
		{
			return true;
		}
		for (int i = 0; i < num; i++)
		{
			if (Inside(r, i, u, v))
			{
				hint = i;
				return true;
			}
		}
		return false;
	}

	private static bool Inside(float[] r, int i, float u, float v)
	{
		if (u >= r[i * 4] && v >= r[i * 4 + 1] && u < r[i * 4 + 2])
		{
			return v < r[i * 4 + 3];
		}
		return false;
	}
}
