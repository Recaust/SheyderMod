using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Features.DynamicShadows.Diagnostics;
using SheyderMod.Features.DynamicShadows.Lights;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.DynamicShadows.Shading;

internal sealed class UnshadowedLightVolume : IDisposable
{
	private const int ChunkSize = 32;

	private const int NX = 6;

	private const int NY = 4;

	private const int NZ = 6;

	private const int SizeX = 192;

	private const int SizeY = 128;

	private const int SizeZ = 192;

	private const int SlotCount = 144;

	private const int UploadsPerFrame = 8;

	private const long NoChunk = long.MinValue;

	private const string Sampler = "ul_volume";

	private static readonly Vec3f InvSize = new Vec3f(1f / 192f, 1f / 128f, 1f / 192f);

	private static readonly Vec3f Size = new Vec3f(192f, 128f, 192f);

	private readonly UnshadowedLightBaker _baker = new UnshadowedLightBaker();

	private int _tex;

	private bool _clearTexture;

	private byte[]? _darkChunk;

	private readonly long[] _slotKey = new long[144];

	private readonly bool[] _slotLit = new bool[144];

	private readonly ulong[] _slotHash = new ulong[144];

	private readonly Dictionary<long, UnshadowedLightBaker.Result> _pending = new Dictionary<long, UnshadowedLightBaker.Result>();

	private readonly List<long> _taken = new List<long>();

	private UnshadowedLightBaker.Window? _window;

	private int _generation;

	private ClientWorldMap? _map;

	private bool _allPlacedUnshadowed;

	private bool _published;

	private readonly Vec3f _windowMin = new Vec3f();

	private readonly Vec3f _texOffset = new Vec3f();

	private long _statUploads;

	private long _nextReportMs;

	private bool Ready
	{
		get
		{
			if (_tex != 0)
			{
				return _window != null;
			}
			return false;
		}
	}

	internal UnshadowedLightVolume()
	{
		Array.Fill(_slotKey, long.MinValue);
	}

	internal void Update(ClientMain game, double playerX, double playerY, double playerZ, Vec3d camPos, bool allPlacedUnshadowed, ILogger logger)
	{
		ClientWorldMap worldMap = game.WorldMap;
		if (worldMap?.hueLevels != null && worldMap.satLevels != null && worldMap.BlockLightLevels != null)
		{
			bool flag = _tex == 0;
			if (flag)
			{
				Create();
			}
			if (flag || !_published || worldMap != _map || allPlacedUnshadowed != _allPlacedUnshadowed)
			{
				Restart(game, worldMap, allPlacedUnshadowed, flag);
			}
			Follow(playerX, playerY, playerZ);
			Collect();
			Upload();
			UnshadowedLightBaker.Window window = _window;
			_windowMin.Set((float)((double)(window.X0 * 32) - camPos.X), (float)((double)(window.Y0 * 32) - camPos.Y), (float)((double)(window.Z0 * 32) - camPos.Z));
			_texOffset.Set(Mod(window.X0, 6) * 32, Mod(window.Y0, 4) * 32, Mod(window.Z0, 6) * 32);
			Report(logger);
		}
	}

	internal void Push(ShaderProgram s, bool debug)
	{
		bool ready = Ready;
		LightTable.BindSampler(s, "ul_volume", s.textureLocations.Count, TextureTarget.Texture3D, ready ? _tex : 0);
		s.Uniform("ul_on", ready ? 1 : 0);
		s.Uniform("ul_debug", (ready & debug) ? 1 : 0);
		if (ready)
		{
			s.Uniform("ul_windowMin", _windowMin);
			s.Uniform("ul_texOffset", _texOffset);
			s.Uniform("ul_invSize", InvSize);
			s.Uniform("ul_size", Size);
		}
	}

	internal void RecordBlock(int x, int y, int z)
	{
		_baker.RecordBlock(x, y, z);
	}

	internal void RecordChunk(int cx, int cy, int cz)
	{
		_baker.RecordChunk(cx, cy, cz);
	}

	internal void Release()
	{
		if (_published || _tex != 0)
		{
			if (_published)
			{
				_baker.Publish(null);
				_published = false;
			}
			if (_tex != 0)
			{
				GL.DeleteTexture(_tex);
				_tex = 0;
			}
			ResetSlots();
			_window = null;
			_map = null;
		}
	}

	public void Dispose()
	{
		Release();
		_baker.Dispose();
	}

	private void Create()
	{
		_clearTexture = HasClearTexture();
		_tex = GL.GenTexture();
		GL.BindTexture(TextureTarget.Texture3D, _tex);
		GL.TexImage3D(TextureTarget.Texture3D, 0, PixelInternalFormat.Rgba8, 192, 128, 192, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
		GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureMinFilter, 9729);
		GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureMagFilter, 9729);
		GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapS, 10497);
		GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapT, 10497);
		GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapR, 10497);
		GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureBaseLevel, 0);
		GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureMaxLevel, 0);
		if (_clearTexture)
		{
			GL.ClearTexImage(_tex, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
		}
		else
		{
			for (int i = 0; i < 144; i++)
			{
				WriteSlot(i, DarkChunk());
			}
		}
		GL.BindTexture(TextureTarget.Texture3D, 0);
	}

	private static bool HasClearTexture()
	{
		int integer = GL.GetInteger(GetPName.MajorVersion);
		int integer2 = GL.GetInteger(GetPName.MinorVersion);
		if (integer > 4 || (integer == 4 && integer2 >= 4))
		{
			return true;
		}
		int integer3 = GL.GetInteger(GetPName.NumExtensions);
		for (int i = 0; i < integer3; i++)
		{
			if (GL.GetString(StringNameIndexed.Extensions, i) == "GL_ARB_clear_texture")
			{
				return true;
			}
		}
		return false;
	}

	private byte[] DarkChunk()
	{
		return _darkChunk ?? (_darkChunk = new byte[131072]);
	}

	private void Restart(ClientMain game, ClientWorldMap map, bool allPlacedUnshadowed, bool cleared)
	{
		_generation++;
		if (!cleared)
		{
			for (int i = 0; i < 144; i++)
			{
				if (_slotLit[i])
				{
					ClearSlot(i);
				}
			}
		}
		ResetSlots();
		_window = null;
		_map = map;
		_allPlacedUnshadowed = allPlacedUnshadowed;
		_baker.Publish(new UnshadowedLightBaker.World(_generation, map, game.Blocks, game.GetLockFreeBlockAccessor(), allPlacedUnshadowed));
		_published = true;
	}

	private void ResetSlots()
	{
		Array.Fill(_slotKey, long.MinValue);
		Array.Clear(_slotLit);
		Array.Clear(_slotHash);
		foreach (UnshadowedLightBaker.Result value in _pending.Values)
		{
			_baker.Return(value);
		}
		_pending.Clear();
	}

	private void Follow(double px, double py, double pz)
	{
		double num = px / 32.0;
		double num2 = py / 32.0;
		double num3 = pz / 32.0;
		UnshadowedLightBaker.Window window = _window;
		int num4 = ((window != null && InBand(num - (double)window.X0, 6)) ? window.X0 : ((int)Math.Floor(num - 3.0)));
		int num5 = ((window != null && InBand(num2 - (double)window.Y0, 4)) ? window.Y0 : ((int)Math.Floor(num2 - 2.0)));
		int num6 = ((window != null && InBand(num3 - (double)window.Z0, 6)) ? window.Z0 : ((int)Math.Floor(num3 - 3.0)));
		if (window != null && num4 == window.X0 && num5 == window.Y0 && num6 == window.Z0)
		{
			return;
		}
		for (int i = 0; i < 6; i++)
		{
			for (int j = 0; j < 4; j++)
			{
				for (int k = 0; k < 6; k++)
				{
					int num7 = num4 + k;
					int num8 = num5 + j;
					int num9 = num6 + i;
					int num10 = SlotOf(num7, num8, num9);
					long num11 = CellKey.Pack(num7, num8, num9);
					if (_slotKey[num10] != num11)
					{
						if (_slotLit[num10])
						{
							ClearSlot(num10);
						}
						_slotKey[num10] = num11;
						_baker.Request(num11, _generation);
					}
				}
			}
		}
		_window = new UnshadowedLightBaker.Window(num4, num5, num6);
		_baker.MoveWindow(_window);
	}

	private static bool InBand(double rel, int n)
	{
		int num = (n - 2) / 2;
		if (rel >= (double)num)
		{
			return rel <= (double)(n - num);
		}
		return false;
	}

	private void Collect()
	{
		UnshadowedLightBaker.Result result;
		while (_baker.Results.TryDequeue(out result))
		{
			if (result.Generation != _generation || _slotKey[SlotOf(result.ChunkX, result.ChunkY, result.ChunkZ)] != result.Key)
			{
				_baker.Return(result);
				continue;
			}
			if (_pending.Remove(result.Key, out UnshadowedLightBaker.Result value))
			{
				_baker.Return(value);
			}
			_pending[result.Key] = result;
		}
	}

	private void Upload()
	{
		if (_pending.Count == 0)
		{
			return;
		}
		int num = 0;
		_taken.Clear();
		foreach (var (num3, result2) in _pending)
		{
			if (num >= 8)
			{
				break;
			}
			_taken.Add(num3);
			int num4 = SlotOf(result2.ChunkX, result2.ChunkY, result2.ChunkZ);
			if (_slotKey[num4] != num3)
			{
				continue;
			}
			if (result2.Data == null)
			{
				if (_slotLit[num4])
				{
					ClearSlot(num4);
				}
			}
			else if (!_slotLit[num4] || _slotHash[num4] != result2.Hash)
			{
				WriteSlot(num4, result2.Data);
				_slotLit[num4] = true;
				_slotHash[num4] = result2.Hash;
				num++;
			}
		}
		foreach (long item in _taken)
		{
			if (_pending.Remove(item, out UnshadowedLightBaker.Result value))
			{
				_baker.Return(value);
			}
		}
		_statUploads += num;
	}

	private void ClearSlot(int slot)
	{
		_slotLit[slot] = false;
		_slotHash[slot] = 0uL;
		if (!_clearTexture)
		{
			WriteSlot(slot, DarkChunk());
			return;
		}
		int num = slot % 6;
		int num2 = slot / 6 % 4;
		int num3 = slot / 24;
		GL.ClearTexSubImage(_tex, 0, num * 32, num2 * 32, num3 * 32, 32, 32, 32, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
	}

	private void WriteSlot(int slot, byte[] data)
	{
		int num = slot % 6;
		int num2 = slot / 6 % 4;
		int num3 = slot / 24;
		GL.BindTexture(TextureTarget.Texture3D, _tex);
		GL.TexSubImage3D(TextureTarget.Texture3D, 0, num * 32, num2 * 32, num3 * 32, 32, 32, 32, PixelFormat.Rgba, PixelType.UnsignedByte, data);
		GL.BindTexture(TextureTarget.Texture3D, 0);
	}

	private static int SlotOf(int cx, int cy, int cz)
	{
		return Mod(cx, 6) + 6 * (Mod(cy, 4) + 4 * Mod(cz, 6));
	}

	private static int Mod(int v, int n)
	{
		return (v % n + n) % n;
	}

	private void Report(ILogger logger)
	{
		string text = _baker.TakeFirstError();
		if (text != null)
		{
			logger.Warning("[SheyderMod] Unshadowed light: a bake failed ({0}); retried a few times, then on the next change there.", text);
		}
		if (!ShadowProfile.LogEnabled)
		{
			return;
		}
		long tickCount = Environment.TickCount64;
		if (tickCount < _nextReportMs)
		{
			return;
		}
		_nextReportMs = tickCount + 5000;
		(long Bakes, long Fills, long Seeds, long Errors, double Ms, double MaxMs) tuple = _baker.TakeStats();
		long item = tuple.Bakes;
		long item2 = tuple.Fills;
		long item3 = tuple.Seeds;
		long item4 = tuple.Errors;
		double item5 = tuple.Ms;
		double item6 = tuple.MaxMs;
		int num = 0;
		bool[] slotLit = _slotLit;
		for (int i = 0; i < slotLit.Length; i++)
		{
			if (slotLit[i])
			{
				num++;
			}
		}
		logger.Notification("[SheyderMod] Unshadowed light (5 s): {0} bakes ({1} with light, {2} emitters seeded, {3} failed), worker {4:F1} ms, slowest {5:F2} ms; {6} chunk uploads; {7}/{8} chunks lit, {9} waiting.", item, item2, item3, item4, item5, item6, _statUploads, num, 144, _pending.Count);
		_statUploads = 0L;
	}
}
