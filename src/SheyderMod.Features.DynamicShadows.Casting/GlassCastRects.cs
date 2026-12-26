using System;
using System.Collections.Generic;
using SheyderMod.Features.DynamicShadows.Diagnostics;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace SheyderMod.Features.DynamicShadows.Casting;

internal sealed class GlassCastRects
{
	internal const int MaxRects = 32;

	private const int OpaqueAlpha = 230;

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
		return _rects[page];
	}

	internal void EnsureBuilt(ICoreClientAPI capi)
	{
		if (_built)
		{
			return;
		}
		ITextureAtlasAPI blockTextureAtlas = capi.BlockTextureAtlas;
		if (blockTextureAtlas?.AtlasTextures == null || blockTextureAtlas.AtlasTextures.Count == 0)
		{
			return;
		}
		_built = true;
		int count = blockTextureAtlas.AtlasTextures.Count;
		List<float>[] array = new List<float>[count];
		int num = 0;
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
			bool flag = false;
			bool flag2 = false;
			string[] rotations = Rotations;
			foreach (string text3 in rotations)
			{
				TextureAtlasPosition textureAtlasPosition = blockTextureAtlas[new AssetLocation(location.Domain, text2 + text3)];
				if (textureAtlasPosition != null && textureAtlasPosition.atlasNumber < count)
				{
					if (!flag)
					{
						flag = true;
						flag2 = HasOpaqueTexel(capi, location);
					}
					if (!flag2)
					{
						break;
					}
					List<float>[] array2 = array;
					int atlasNumber = textureAtlasPosition.atlasNumber;
					List<float> list = array2[atlasNumber] ?? (array2[atlasNumber] = new List<float>());
					if (list.Count >= 128)
					{
						capi.Logger.Warning("[SheyderMod] Dynamic shadows: more than {0} casting glass textures on atlas page {1}; '{2}' casts no shadow.", 32, textureAtlasPosition.atlasNumber, location);
					}
					else
					{
						list.Add(textureAtlasPosition.x1);
						list.Add(textureAtlasPosition.y1);
						list.Add(textureAtlasPosition.x2);
						list.Add(textureAtlasPosition.y2);
						num++;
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
		if (ShadowProfile.LogEnabled)
		{
			capi.Logger.Notification("[SheyderMod] Dynamic shadows: {0} glass atlas rect(s) cast (lead struts).", num);
		}
	}

	private static bool HasOpaqueTexel(ICoreClientAPI capi, AssetLocation loc)
	{
		IAsset asset = capi.Assets.TryGet(loc);
		if (asset == null)
		{
			return false;
		}
		BitmapExternal bitmapExternal = null;
		try
		{
			bitmapExternal = capi.Render.BitmapCreateFromPng(asset.Data);
			if (bitmapExternal == null)
			{
				return false;
			}
			int[] pixels = bitmapExternal.Pixels;
			for (int i = 0; i < pixels.Length; i++)
			{
				if (pixels[i] >>> 24 >= 230)
				{
					return true;
				}
			}
			return false;
		}
		catch (Exception)
		{
			return false;
		}
		finally
		{
			bitmapExternal?.Dispose();
		}
	}
}
