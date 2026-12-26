using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.SpecularMapping;

public class SpecularAtlasBuilder(ICoreClientAPI capi)
{
	private sealed record LateMap(AssetLocation Loc, AssetLocation ShortLoc, AssetLocation FullLoc);

	private readonly record struct Tiles(TextureAtlasPosition? P0, TextureAtlasPosition? P90, TextureAtlasPosition? P180, TextureAtlasPosition? P270)
	{
		public bool None
		{
			get
			{
				if (P0 == null && P90 == null && P180 == null)
				{
					return P270 == null;
				}
				return false;
			}
		}
	}

	private struct PendingBlit
	{
		public int XOffset;

		public int YOffset;

		public int Width;

		public int Height;

		public byte[] RedPixels;
	}

	private sealed class AtlasMirror(ITextureAtlasAPI atlas, bool probeRotations, bool tracksLate, string name)
	{
		public readonly ITextureAtlasAPI Atlas = atlas;

		public readonly bool ProbeRotations = probeRotations;

		public readonly string Name = name;

		public readonly int AtlasW = atlas.Size.Width;

		public readonly int AtlasH = atlas.Size.Height;

		public int PageCount;

		public readonly bool TracksLate = tracksLate;

		public readonly List<LateMap> Late = new List<LateMap>();

		private TextureAtlasManager? _manager;

		private int _count;

		private readonly Dictionary<byte, List<PendingBlit>> _pending = new Dictionary<byte, List<PendingBlit>>();

		private readonly Dictionary<byte, int> _pages = new Dictionary<byte, int>();

		public bool StartTracking()
		{
			_manager = Atlas as TextureAtlasManager;
			if (_manager == null || Late.Count == 0)
			{
				return false;
			}
			_count = _manager.Count;
			return true;
		}

		public bool MirrorLate(SpecularAtlasBuilder owner)
		{
			if (_manager == null || Late.Count == 0)
			{
				return false;
			}
			int count = _manager.Count;
			if (count == _count)
			{
				return false;
			}
			_count = count;
			bool result = false;
			int rotated = 0;
			for (int num = Late.Count - 1; num >= 0; num--)
			{
				LateMap lateMap = Late[num];
				Tiles t = Probe(lateMap.ShortLoc, lateMap.FullLoc);
				if (!t.None)
				{
					Late.RemoveAt(num);
					IAsset asset = owner._capi.Assets.TryGet(lateMap.Loc);
					if (asset != null && owner.TryDecodeRedChannel(asset, out byte[] redBytes, out int w, out int h) && EnqueueTiles(owner._capi, lateMap.Loc, t, redBytes, w, h, ref rotated))
					{
						result = true;
						if (SheyderModSystem.Debug)
						{
							owner._capi.Logger.Notification("[SheyderMod/Specular] Late {0} atlas tile mirrored: {1}", Name, lateMap.Loc);
						}
					}
				}
			}
			return result;
		}

		public Tiles Probe(AssetLocation shortLoc, AssetLocation fullLoc)
		{
			return new Tiles(Atlas[shortLoc] ?? Atlas[fullLoc], ProbeRotations ? Atlas[Rot(shortLoc, "@90")] : null, ProbeRotations ? Atlas[Rot(shortLoc, "@180")] : null, ProbeRotations ? Atlas[Rot(shortLoc, "@270")] : null);
		}

		public bool EnqueueTiles(ICoreClientAPI capi, AssetLocation loc, Tiles t, byte[] red, int w, int h, ref int rotated)
		{
			bool result = false;
			if (t.P0 != null && Enqueue(capi, loc, t.P0, red, w, h))
			{
				result = true;
			}
			if (ProbeRotations && w == h)
			{
				if (t.P90 != null && Enqueue(capi, loc, t.P90, RotateRed(red, w, h, 90), w, h))
				{
					result = true;
					rotated++;
				}
				if (t.P180 != null && Enqueue(capi, loc, t.P180, RotateRed(red, w, h, 180), w, h))
				{
					result = true;
					rotated++;
				}
				if (t.P270 != null && Enqueue(capi, loc, t.P270, RotateRed(red, w, h, 270), w, h))
				{
					result = true;
					rotated++;
				}
			}
			return result;
		}

		public bool Enqueue(ICoreClientAPI capi, AssetLocation assetLoc, TextureAtlasPosition pos, byte[] bytes, int w, int h)
		{
			int num = (int)Math.Round((pos.x2 - pos.x1) * (float)AtlasW);
			int num2 = (int)Math.Round((pos.y2 - pos.y1) * (float)AtlasH);
			if (num != w || num2 != h)
			{
				capi.Logger.Warning("[SheyderMod/Specular] {0} ({1} atlas) size mismatch: bitmap {2}x{3} vs atlas rect {4}x{5}. Skipping.", assetLoc, Name, w, h, num, num2);
				return false;
			}
			int xOffset = (int)Math.Round(pos.x1 * (float)AtlasW);
			int yOffset = (int)Math.Round(pos.y1 * (float)AtlasH);
			if (!_pending.TryGetValue(pos.atlasNumber, out List<PendingBlit> value))
			{
				value = new List<PendingBlit>();
				_pending[pos.atlasNumber] = value;
			}
			value.Add(new PendingBlit
			{
				XOffset = xOffset,
				YOffset = yOffset,
				Width = w,
				Height = h,
				RedPixels = bytes
			});
			return true;
		}

		public int CreatePages(SpecularAtlasBuilder owner, byte[]? zeros)
		{
			foreach (KeyValuePair<byte, List<PendingBlit>> item in _pending)
			{
				byte key = item.Key;
				if (key >= Atlas.AtlasTextures.Count)
				{
					owner._capi.Logger.Warning("[SheyderMod/Specular] {0} atlasNumber {1} out of range ({2} pages)", Name, key, Atlas.AtlasTextures.Count);
					continue;
				}
				if (!_pages.TryGetValue(key, out var value))
				{
					value = owner.CreateBlackR8Texture(AtlasW, AtlasH, zeros ?? (zeros = new byte[AtlasW * AtlasH]));
					_pages[key] = value;
					SpecularBindPatch.SpecularByAtlasTexId[Atlas.AtlasTextures[key].TextureId] = value;
					PageCount++;
				}
				GL.BindTexture(TextureTarget.Texture2D, value);
				foreach (PendingBlit item2 in item.Value)
				{
					GL.TexSubImage2D(TextureTarget.Texture2D, 0, item2.XOffset, item2.YOffset, item2.Width, item2.Height, PixelFormat.Red, PixelType.UnsignedByte, item2.RedPixels);
				}
			}
			_pending.Clear();
			return PageCount;
		}

		public void AddFallbacks()
		{
			foreach (LoadedTexture atlasTexture in Atlas.AtlasTextures)
			{
				SpecularBindPatch.SpecularByAtlasTexId.TryAdd(atlasTexture.TextureId, SpecularBindPatch.FallbackBlackTexId);
			}
		}
	}

	private readonly struct UploadState : IDisposable
	{
		private readonly int _texture;

		private readonly int _alignment;

		private UploadState(int texture, int alignment)
		{
			_texture = texture;
			_alignment = alignment;
		}

		public static UploadState Begin()
		{
			UploadState result = new UploadState(GL.GetInteger(GetPName.TextureBinding2D), GL.GetInteger(GetPName.UnpackAlignment));
			GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
			return result;
		}

		public void Dispose()
		{
			GL.BindTexture(TextureTarget.Texture2D, _texture);
			GL.PixelStore(PixelStoreParameter.UnpackAlignment, _alignment);
		}
	}

	private readonly ICoreClientAPI _capi = capi;

	private readonly List<int> _ownedTexIds = new List<int>();

	private bool _built;

	private readonly List<AtlasMirror> _tracked = new List<AtlasMirror>();

	public bool Built => _built;

	public void Build(bool factoryFirst)
	{
		if (_built)
		{
			return;
		}
		IBlockTextureAtlasAPI blockTextureAtlas = _capi.BlockTextureAtlas;
		if (blockTextureAtlas == null || blockTextureAtlas.AtlasTextures == null || blockTextureAtlas.AtlasTextures.Count == 0 || blockTextureAtlas.Size == null)
		{
			if (SheyderModSystem.Debug)
			{
				_capi.Logger.Notification("[SheyderMod/Specular] BlockTextureAtlas not ready yet; will build later");
			}
			return;
		}
		SpecularBindPatch.SpecularByAtlasTexId.Clear();
		_tracked.Clear();
		List<AtlasMirror> list = new List<AtlasMirror>();
		AddMirror(list, _capi.BlockTextureAtlas, probeRotations: true, tracksLate: true, "block");
		AddMirror(list, _capi.ItemTextureAtlas, probeRotations: false, tracksLate: false, "item");
		AddMirror(list, _capi.EntityTextureAtlas, probeRotations: false, tracksLate: true, "entity");
		int num = 0;
		foreach (AtlasMirror item3 in list)
		{
			num = Math.Max(num, item3.AtlasW * item3.AtlasH);
		}
		byte[] zeros = new byte[num];
		int num2 = 0;
		int num3 = 0;
		int rotated = 0;
		int num4 = 0;
		foreach (AssetLocation location in _capi.Assets.GetLocations("textures/"))
		{
			string path = location.Path;
			if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || !ExtractFilename(path).StartsWith("s_", StringComparison.Ordinal))
			{
				continue;
			}
			num2++;
			if (IsOverruled(location, factoryFirst))
			{
				num4++;
				continue;
			}
			(AssetLocation shortLoc, AssetLocation fullLoc) tuple = DeriveColormapLocs(location);
			AssetLocation item = tuple.shortLoc;
			AssetLocation item2 = tuple.fullLoc;
			byte[] redBytes = null;
			int w = 0;
			int h = 0;
			bool flag = false;
			bool flag2 = false;
			LateMap lateMap = null;
			foreach (AtlasMirror item4 in list)
			{
				Tiles t = item4.Probe(item, item2);
				if (t.None)
				{
					if (item4.TracksLate)
					{
						item4.Late.Add(lateMap ?? (lateMap = new LateMap(location, item, item2)));
					}
					continue;
				}
				if (!flag)
				{
					flag = true;
					IAsset asset = _capi.Assets.TryGet(location);
					if (asset == null || !TryDecodeRedChannel(asset, out redBytes, out w, out h))
					{
						redBytes = null;
					}
				}
				if (redBytes == null)
				{
					break;
				}
				if (item4.EnqueueTiles(_capi, location, t, redBytes, w, h, ref rotated))
				{
					flag2 = true;
				}
			}
			if (flag2)
			{
				num3++;
			}
			else if (!flag)
			{
				_capi.Logger.VerboseDebug("[SheyderMod/Specular] No atlas position for colormap '{0}' (from '{1}'). Skipping.", item, location);
			}
		}
		int num5 = 0;
		using (UploadState.Begin())
		{
			SpecularBindPatch.FallbackBlackTexId = CreateBlackR8Texture(1, 1, new byte[1]);
			foreach (AtlasMirror item5 in list)
			{
				num5 += item5.CreatePages(this, zeros);
				item5.AddFallbacks();
			}
		}
		foreach (AtlasMirror item6 in list)
		{
			if (item6.TracksLate && item6.StartTracking())
			{
				_tracked.Add(item6);
			}
		}
		_built = true;
		if (!SheyderModSystem.Debug)
		{
			return;
		}
		foreach (AtlasMirror item7 in list)
		{
			_capi.Logger.Notification("[SheyderMod/Specular]   {0} atlas: {1} parallel page(s) (atlas {2}x{3}, {4} page(s))", item7.Name, item7.PageCount, item7.AtlasW, item7.AtlasH, item7.Atlas.AtlasTextures.Count);
		}
		_capi.Logger.Notification("[SheyderMod/Specular] Atlas built: {0}/{1} specular maps resolved (+{2} rotated variants, {3} overruled) across {4} parallel page(s) over {5} atlas(es)", num3, num2, rotated, num4, num5, list.Count);
	}

	public void MirrorLateInserts()
	{
		foreach (AtlasMirror item in _tracked)
		{
			if (item.MirrorLate(this))
			{
				using (UploadState.Begin())
				{
					item.CreatePages(this, null);
				}
			}
		}
	}

	public void Unload()
	{
		if (!_built && _ownedTexIds.Count == 0)
		{
			return;
		}
		foreach (int ownedTexId in _ownedTexIds)
		{
			GL.DeleteTexture(ownedTexId);
		}
		_ownedTexIds.Clear();
		SpecularBindPatch.SpecularByAtlasTexId.Clear();
		SpecularBindPatch.FallbackBlackTexId = 0;
		_tracked.Clear();
		_built = false;
	}

	private static void AddMirror(List<AtlasMirror> mirrors, ITextureAtlasAPI atlas, bool probeRotations, bool tracksLate, string name)
	{
		if (atlas != null && atlas.AtlasTextures != null && atlas.AtlasTextures.Count != 0 && atlas.Size != null)
		{
			mirrors.Add(new AtlasMirror(atlas, probeRotations, tracksLate, name));
		}
	}

	private int CreateBlackR8Texture(int w, int h, byte[] zeros)
	{
		int num = GL.GenTexture();
		GL.BindTexture(TextureTarget.Texture2D, num);
		GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.R8, w, h, 0, PixelFormat.Red, PixelType.UnsignedByte, zeros);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, 9728);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, 9728);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, 33071);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, 33071);
		_ownedTexIds.Add(num);
		return num;
	}

	private static byte[] RotateRed(byte[] src, int w, int h, int rot)
	{
		byte[] array = new byte[src.Length];
		switch (rot)
		{
		case 90:
		{
			for (int k = 0; k < w; k++)
			{
				for (int l = 0; l < h; l++)
				{
					array[l + k * w] = src[l * w + (w - 1 - k)];
				}
			}
			break;
		}
		case 180:
		{
			for (int m = 0; m < h; m++)
			{
				for (int n = 0; n < w; n++)
				{
					array[n + m * w] = src[(h - 1 - m) * w + (w - 1 - n)];
				}
			}
			break;
		}
		case 270:
		{
			for (int i = 0; i < w; i++)
			{
				for (int j = 0; j < h; j++)
				{
					array[j + i * w] = src[(h - 1 - j) * w + i];
				}
			}
			break;
		}
		default:
			Array.Copy(src, array, src.Length);
			break;
		}
		return array;
	}

	private static string ExtractFilename(string path)
	{
		int num = path.LastIndexOf('/');
		if (num < 0)
		{
			return path;
		}
		return path.Substring(num + 1);
	}

	private static AssetLocation Rot(AssetLocation loc, string suffix)
	{
		return new AssetLocation(loc.Domain, loc.Path + suffix);
	}

	private bool IsOverruled(AssetLocation loc, bool factoryFirst)
	{
		if (loc.Domain == "sheydermod")
		{
			if (!factoryFirst)
			{
				return _capi.Assets.Exists(new AssetLocation("game", loc.Path));
			}
			return false;
		}
		if (loc.Domain == "game")
		{
			if (factoryFirst)
			{
				return _capi.Assets.Exists(new AssetLocation("sheydermod", loc.Path));
			}
			return false;
		}
		return false;
	}

	private static (AssetLocation shortLoc, AssetLocation fullLoc) DeriveColormapLocs(AssetLocation specularLoc)
	{
		string domain = ((specularLoc.Domain == "sheydermod") ? "game" : specularLoc.Domain);
		string path = specularLoc.Path;
		int num = path.LastIndexOf('/');
		string text = ((num >= 0) ? path.Substring(0, num + 1) : "");
		string text2 = ((num >= 0) ? path.Substring(num + 1) : path);
		if (text2.StartsWith("s_", StringComparison.Ordinal))
		{
			text2 = text2.Substring(2);
		}
		AssetLocation item = new AssetLocation(domain, text + text2);
		string text3 = (text.StartsWith("textures/", StringComparison.Ordinal) ? text.Substring("textures/".Length) : text);
		string text4;
		if (!text2.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
		{
			text4 = text2;
		}
		else
		{
			string text5 = text2;
			text4 = text5.Substring(0, text5.Length - 4);
		}
		string text6 = text4;
		return (shortLoc: new AssetLocation(domain, text3 + text6), fullLoc: item);
	}

	private bool TryDecodeRedChannel(IAsset asset, out byte[] redBytes, out int w, out int h)
	{
		redBytes = null;
		w = (h = 0);
		BitmapExternal bitmapExternal = null;
		try
		{
			bitmapExternal = _capi.Render.BitmapCreateFromPng(asset.Data);
			if (bitmapExternal == null)
			{
				return false;
			}
			w = bitmapExternal.Width;
			h = bitmapExternal.Height;
			int[] pixels = bitmapExternal.Pixels;
			byte[] array = new byte[pixels.Length];
			for (int i = 0; i < pixels.Length; i++)
			{
				array[i] = (byte)(pixels[i] >> 16);
			}
			redBytes = array;
			return true;
		}
		catch (Exception ex)
		{
			_capi.Logger.Warning("[SheyderMod/Specular] Failed to decode {0}: {1}", asset.Location, ex.Message);
			return false;
		}
		finally
		{
			bitmapExternal?.Dispose();
		}
	}
}
