using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Features.DynamicShadows;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.VolumetricFog.Rooms;

internal sealed class RoomMaskVolume : IDisposable
{
	private struct Box
	{
		internal int X0;

		internal int Y0;

		internal int Z0;

		internal int X1;

		internal int Y1;

		internal int Z1;
	}

	private const int ChunkSize = 32;

	private const int NX = 4;

	private const int NY = 3;

	private const int NZ = 4;

	private const int SizeX = 128;

	private const int SizeY = 96;

	private const int SizeZ = 128;

	private const int SlotCount = 48;

	private const int UploadsPerFrame = 8;

	private const int MaxBoxes = 4;

	private const long NoChunk = long.MinValue;

	private const string Sampler = "vf_RoomTex";

	private static readonly Vec3f InvSize = new Vec3f(1f / 128f, 1f / 96f, 1f / 128f);

	private static readonly Vec3f Size = new Vec3f(128f, 96f, 128f);

	private readonly RoomMaskBaker _baker = new RoomMaskBaker();

	private int _tex;

	private bool _clearTexture;

	private byte[]? _emptyChunk;

	private readonly long[] _slotKey = new long[48];

	private readonly RoomMaskBaker.Mask?[] _slotMask = new RoomMaskBaker.Mask[48];

	private readonly Dictionary<long, RoomMaskBaker.Result> _pending = new Dictionary<long, RoomMaskBaker.Result>();

	private readonly List<long> _taken = new List<long>();

	private RoomMaskBaker.Window? _window;

	private int _generation;

	private ClientWorldMap? _map;

	private bool _published;

	private readonly Vec3f _windowMin = new Vec3f();

	private readonly Vec3f _texBase = new Vec3f();

	private ShaderProgram? _constantsWrittenTo;

	private readonly List<Box> _boxes = new List<Box>();

	private readonly List<double> _boxDistance = new List<double>();

	private bool _boxesDirty;

	private readonly float[] _boxMin = new float[16];

	private readonly float[] _boxMax = new float[16];

	private int _boxCount;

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

	internal bool HasRooms
	{
		get
		{
			if (Ready)
			{
				return _boxCount > 0;
			}
			return false;
		}
	}

	internal RoomMaskVolume()
	{
		Array.Fill(_slotKey, long.MinValue);
	}

	internal void Update(ClientMain game, Vec3d origin, ILogger logger, bool debug)
	{
		ClientWorldMap worldMap = game.WorldMap;
		if (worldMap != null)
		{
			bool flag = _tex == 0;
			if (flag)
			{
				Create();
			}
			if (flag || !_published || worldMap != _map)
			{
				Restart(game, worldMap, flag);
			}
			Follow(origin.X, origin.Y, origin.Z);
			Collect();
			Upload();
			_baker.Wake();
			RoomMaskBaker.Window window = _window;
			float num = (float)((double)(window.X0 * 32) - origin.X);
			float num2 = (float)((double)(window.Y0 * 32) - origin.Y);
			float num3 = (float)((double)(window.Z0 * 32) - origin.Z);
			_windowMin.Set(num, num2, num3);
			_texBase.Set(((float)(Mod(window.X0, 4) * 32) - num) / 128f, ((float)(Mod(window.Y0, 3) * 32) - num2) / 96f, ((float)(Mod(window.Z0, 4) * 32) - num3) / 128f);
			if (_boxesDirty)
			{
				MergeBoxes();
			}
			PickBoxes(origin);
			Report(logger, debug);
		}
	}

	internal void Push(ShaderProgram s, int unit, bool march)
	{
		bool ready = Ready;
		BindSampler(s, "vf_RoomTex", unit, ready ? _tex : 0);
		s.Uniform("vf_RoomOn", ready ? 1f : 0f);
		int num = ((ready & march) ? _boxCount : 0);
		s.Uniform("vf_RoomBoxCount", num);
		if (ready)
		{
			if (s != _constantsWrittenTo)
			{
				s.Uniform("vf_RoomSize", Size);
				s.Uniform("vf_RoomInvSize", InvSize);
				_constantsWrittenTo = s;
			}
			s.Uniform("vf_RoomWindowMin", _windowMin);
			s.Uniform("vf_RoomTexBase", _texBase);
			if (num != 0)
			{
				s.UniformMatrix("vf_RoomBoxMin", _boxMin);
				s.UniformMatrix("vf_RoomBoxMax", _boxMax);
			}
		}
	}

	internal void RecordBlock(int x, int y, int z, int oldId)
	{
		_baker.RecordBlock(x, y, z, oldId);
	}

	internal void RecordChunk(int cx, int cy, int cz, bool loaded)
	{
		_baker.RecordChunk(cx, cy, cz, loaded);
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
		GL.TexImage3D(TextureTarget.Texture3D, 0, PixelInternalFormat.R8, 128, 96, 128, 0, PixelFormat.Red, PixelType.UnsignedByte, IntPtr.Zero);
		GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureMinFilter, 9729);
		GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureMagFilter, 9729);
		GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapS, 10497);
		GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapT, 10497);
		GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureWrapR, 10497);
		GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureBaseLevel, 0);
		GL.TexParameter(TextureTarget.Texture3D, TextureParameterName.TextureMaxLevel, 0);
		if (_clearTexture)
		{
			GL.ClearTexImage(_tex, 0, PixelFormat.Red, PixelType.UnsignedByte, IntPtr.Zero);
		}
		else
		{
			for (int i = 0; i < 48; i++)
			{
				WriteSlot(i, EmptyChunk());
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

	private byte[] EmptyChunk()
	{
		return _emptyChunk ?? (_emptyChunk = new byte[32768]);
	}

	private void Restart(ClientMain game, ClientWorldMap map, bool cleared)
	{
		_generation++;
		if (!cleared)
		{
			for (int i = 0; i < 48; i++)
			{
				if (_slotMask[i] != null)
				{
					ClearSlot(i);
				}
			}
		}
		ResetSlots();
		_window = null;
		_map = map;
		_baker.Publish(new RoomMaskBaker.World(_generation, map, game.Blocks));
		_published = true;
	}

	private void ResetSlots()
	{
		Array.Fill(_slotKey, long.MinValue);
		Array.Clear(_slotMask);
		_pending.Clear();
		_boxes.Clear();
		_boxCount = 0;
		_boxesDirty = false;
	}

	private void Follow(double px, double py, double pz)
	{
		double num = px / 32.0;
		double num2 = py / 32.0;
		double num3 = pz / 32.0;
		RoomMaskBaker.Window window = _window;
		int num4 = ((window != null && InBand(num - (double)window.X0, 4)) ? window.X0 : ((int)Math.Floor(num - 2.0)));
		int num5 = ((window != null && InBand(num2 - (double)window.Y0, 3)) ? window.Y0 : ((int)Math.Floor(num2 - 1.5)));
		int num6 = ((window != null && InBand(num3 - (double)window.Z0, 4)) ? window.Z0 : ((int)Math.Floor(num3 - 2.0)));
		if (window != null && num4 == window.X0 && num5 == window.Y0 && num6 == window.Z0)
		{
			return;
		}
		RoomMaskBaker.Window window2 = new RoomMaskBaker.Window(num4, num5, num6);
		_baker.MoveWindow(window2);
		for (int i = 0; i < 4; i++)
		{
			for (int j = 0; j < 3; j++)
			{
				for (int k = 0; k < 4; k++)
				{
					int num7 = num4 + k;
					int num8 = num5 + j;
					int num9 = num6 + i;
					int num10 = SlotOf(num7, num8, num9);
					long num11 = CellKey.Pack(num7, num8, num9);
					if (_slotKey[num10] != num11)
					{
						if (_slotMask[num10] != null)
						{
							ClearSlot(num10);
						}
						_slotKey[num10] = num11;
						_baker.Request(num11, _generation);
					}
				}
			}
		}
		_window = window2;
	}

	private static bool InBand(double rel, int n)
	{
		double num = (double)(n - 2) / 2.0;
		if (rel >= num)
		{
			return rel <= (double)n - num;
		}
		return false;
	}

	private void Collect()
	{
		RoomMaskBaker.Result result;
		while (_baker.Results.TryDequeue(out result))
		{
			if (result.Generation == _generation && _slotKey[SlotOf(result.ChunkX, result.ChunkY, result.ChunkZ)] == result.Key)
			{
				_pending[result.Key] = result;
			}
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
			RoomMaskBaker.Mask mask = _slotMask[num4];
			if (result2.Mask == null)
			{
				if (mask != null)
				{
					ClearSlot(num4);
				}
			}
			else if (mask == null || mask.Hash != result2.Mask.Hash)
			{
				WriteSlot(num4, result2.Mask.Data);
				_slotMask[num4] = result2.Mask;
				_boxesDirty = true;
				num++;
			}
		}
		foreach (long item in _taken)
		{
			_pending.Remove(item);
		}
		_statUploads += num;
	}

	private void ClearSlot(int slot)
	{
		_slotMask[slot] = null;
		_boxesDirty = true;
		if (!_clearTexture)
		{
			WriteSlot(slot, EmptyChunk());
			return;
		}
		int num = slot % 4;
		int num2 = slot / 4 % 3;
		int num3 = slot / 12;
		GL.ClearTexSubImage(_tex, 0, num * 32, num2 * 32, num3 * 32, 32, 32, 32, PixelFormat.Red, PixelType.UnsignedByte, IntPtr.Zero);
	}

	private void WriteSlot(int slot, byte[] data)
	{
		int num = slot % 4;
		int num2 = slot / 4 % 3;
		int num3 = slot / 12;
		GL.BindTexture(TextureTarget.Texture3D, _tex);
		GL.TexSubImage3D(TextureTarget.Texture3D, 0, num * 32, num2 * 32, num3 * 32, 32, 32, 32, PixelFormat.Red, PixelType.UnsignedByte, data);
		GL.BindTexture(TextureTarget.Texture3D, 0);
	}

	private void MergeBoxes()
	{
		_boxesDirty = false;
		_boxes.Clear();
		for (int i = 0; i < 48; i++)
		{
			RoomMaskBaker.Mask mask = _slotMask[i];
			if (mask != null)
			{
				CellKey.Unpack(_slotKey[i], out var x, out var y, out var z);
				int num = x * 32;
				int num2 = y * 32;
				int num3 = z * 32;
				_boxes.Add(new Box
				{
					X0 = num + mask.MinX,
					Y0 = num2 + mask.MinY,
					Z0 = num3 + mask.MinZ,
					X1 = num + mask.MaxX + 1,
					Y1 = num2 + mask.MaxY + 1,
					Z1 = num3 + mask.MaxZ + 1
				});
			}
		}
		bool flag;
		do
		{
			flag = false;
			for (int j = 0; j < _boxes.Count; j++)
			{
				for (int num4 = _boxes.Count - 1; num4 > j; num4--)
				{
					Box box = _boxes[j];
					Box box2 = _boxes[num4];
					if (box.X0 <= box2.X1 && box2.X0 <= box.X1 && box.Y0 <= box2.Y1 && box2.Y0 <= box.Y1 && box.Z0 <= box2.Z1 && box2.Z0 <= box.Z1)
					{
						_boxes[j] = new Box
						{
							X0 = Math.Min(box.X0, box2.X0),
							Y0 = Math.Min(box.Y0, box2.Y0),
							Z0 = Math.Min(box.Z0, box2.Z0),
							X1 = Math.Max(box.X1, box2.X1),
							Y1 = Math.Max(box.Y1, box2.Y1),
							Z1 = Math.Max(box.Z1, box2.Z1)
						};
						_boxes.RemoveAt(num4);
						flag = true;
					}
				}
			}
		}
		while (flag);
	}

	private void PickBoxes(Vec3d origin)
	{
		_boxCount = 0;
		if (_boxes.Count == 0)
		{
			return;
		}
		_boxDistance.Clear();
		foreach (Box box2 in _boxes)
		{
			double num = Math.Max(Math.Max((double)box2.X0 - origin.X, origin.X - (double)box2.X1), 0.0);
			double num2 = Math.Max(Math.Max((double)box2.Y0 - origin.Y, origin.Y - (double)box2.Y1), 0.0);
			double num3 = Math.Max(Math.Max((double)box2.Z0 - origin.Z, origin.Z - (double)box2.Z1), 0.0);
			_boxDistance.Add(num * num + num2 * num2 + num3 * num3);
		}
		while (_boxCount < 4)
		{
			int num4 = -1;
			for (int i = 0; i < _boxDistance.Count; i++)
			{
				if (_boxDistance[i] < double.MaxValue && (num4 < 0 || _boxDistance[i] < _boxDistance[num4]))
				{
					num4 = i;
				}
			}
			if (num4 >= 0)
			{
				_boxDistance[num4] = double.MaxValue;
				Box box = _boxes[num4];
				int num5 = 4 * _boxCount++;
				_boxMin[num5] = (float)((double)box.X0 - origin.X);
				_boxMin[num5 + 1] = (float)((double)box.Y0 - origin.Y);
				_boxMin[num5 + 2] = (float)((double)box.Z0 - origin.Z);
				_boxMax[num5] = (float)((double)box.X1 - origin.X);
				_boxMax[num5 + 1] = (float)((double)box.Y1 - origin.Y);
				_boxMax[num5 + 2] = (float)((double)box.Z1 - origin.Z);
				continue;
			}
			break;
		}
	}

	private static void BindSampler(ShaderProgram s, string name, int unit, int texture)
	{
		if (!s.uniformLocations.TryGetValue(name, out var value))
		{
			value = GL.GetUniformLocation(s.ProgramId, name);
			s.uniformLocations[name] = value;
		}
		GL.Uniform1(value, unit);
		GL.ActiveTexture((TextureUnit)(33984 + unit));
		GL.BindTexture(TextureTarget.Texture3D, texture);
	}

	private static int SlotOf(int cx, int cy, int cz)
	{
		return Mod(cx, 4) + 4 * (Mod(cy, 3) + 3 * Mod(cz, 4));
	}

	private static int Mod(int v, int n)
	{
		return (v % n + n) % n;
	}

	private void Report(ILogger logger, bool debug)
	{
		string text = _baker.TakeFirstError();
		if (text != null)
		{
			logger.Warning("[SheyderMod] Room mask: a bake failed ({0}); retried a few times, then on the next change there.", text);
		}
		if (!debug)
		{
			return;
		}
		long tickCount = Environment.TickCount64;
		if (tickCount < _nextReportMs)
		{
			return;
		}
		_nextReportMs = tickCount + 5000;
		(long Bakes, long Rooms, long Errors, double Ms, double MaxMs) tuple = _baker.TakeStats();
		long item = tuple.Bakes;
		long item2 = tuple.Rooms;
		long item3 = tuple.Errors;
		double item4 = tuple.Ms;
		double item5 = tuple.MaxMs;
		long statUploads = _statUploads;
		_statUploads = 0L;
		if (item == 0L && statUploads == 0L)
		{
			return;
		}
		int num = 0;
		RoomMaskBaker.Mask[] slotMask = _slotMask;
		for (int i = 0; i < slotMask.Length; i++)
		{
			if (slotMask[i] != null)
			{
				num++;
			}
		}
		logger.Notification("[SheyderMod] Room mask (5 s): {0} bakes ({1} with room air, {2} failed), worker {3:F1} ms, slowest {4:F2} ms; {5} chunk uploads; {6}/{7} chunks hold room air in {8} boxes, {9} waiting.", item, item2, item3, item4, item5, statUploads, num, 48, _boxes.Count, _pending.Count);
	}
}
