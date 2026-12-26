using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace SheyderMod.Features.SunShadows;

internal sealed class HeightfieldShadow
{
	private const int ChunkSize = 32;

	private const int TopLevel = 5;

	private const long NoOwner = long.MinValue;

	private int _tex;

	private int _slots;

	private long[] _owner = Array.Empty<long>();

	private bool[] _hasData = Array.Empty<bool>();

	private int _centerX = int.MinValue;

	private int _centerZ = int.MinValue;

	private int _rangeChunks;

	private readonly Queue<long> _queue = new Queue<long>();

	private readonly HashSet<long> _queued = new HashSet<long>();

	private readonly List<(int Dist, long Key)> _sweep = new List<(int, long)>();

	private readonly ConcurrentQueue<long> _reported = new ConcurrentQueue<long>();

	private bool[] _casters = Array.Empty<bool>();

	private float[] _tops = Array.Empty<float>();

	private readonly float[][] _levels = new float[6][]
	{
		new float[1024],
		new float[256],
		new float[64],
		new float[16],
		new float[4],
		new float[1]
	};

	private readonly float[][] _zeros = new float[6][]
	{
		new float[1024],
		new float[256],
		new float[64],
		new float[16],
		new float[4],
		new float[1]
	};

	private ChunkDataLayer?[] _layers = new ChunkDataLayer[16];

	private bool[] _layerFetched = new bool[16];

	private int _bindingBefore = -1;

	private const int RecheckFrames = 120;

	private int _frame;

	internal float MaxHeight { get; private set; }

	internal bool Ready => _tex != 0;

	internal int TextureId => _tex;

	internal int Size => _slots * 32;

	internal void Update(ClientMain game, int viewDistance, double budgetMs)
	{
		int num = 2 * ((viewDistance + 32 - 1) / 32) + 4;
		if (_tex == 0 || num != _slots)
		{
			Allocate(num);
		}
		_rangeChunks = (viewDistance + 32 - 1) / 32 + 1;
		try
		{
			EntityPos pos = game.EntityPlayer.Pos;
			int num2 = (int)Math.Floor(pos.X / 32.0);
			int num3 = (int)Math.Floor(pos.Z / 32.0);
			if (num2 != _centerX || num3 != _centerZ)
			{
				Sweep(num2, num3);
			}
			long result;
			while (_reported.TryDequeue(out result))
			{
				int mx = (int)result;
				int mz = (int)(result >> 32);
				if (_owner[SlotIndex(mx, mz)] == result)
				{
					Enqueue(result);
				}
			}
			if (++_frame % 120 == 0)
			{
				RecheckUnloaded(game);
			}
			Drain(game, budgetMs);
		}
		finally
		{
			if (_bindingBefore >= 0)
			{
				GL.BindTexture(TextureTarget.Texture2D, _bindingBefore);
				_bindingBefore = -1;
			}
		}
	}

	private void RecheckUnloaded(ClientMain game)
	{
		ClientWorldMap worldMap = game.WorldMap;
		for (int i = 0; i < _owner.Length; i++)
		{
			if (_hasData[i])
			{
				long num = _owner[i];
				if (worldMap.GetMapChunk((int)num, (int)(num >> 32)) == null)
				{
					Enqueue(num);
				}
			}
		}
	}

	internal void OnChunkLoaded(int chunkX, int chunkZ)
	{
		_reported.Enqueue(Key(chunkX, chunkZ));
	}

	internal void OnBlockChanged(int blockX, int blockZ)
	{
		_reported.Enqueue(Key(FloorDiv(blockX, 32), FloorDiv(blockZ, 32)));
	}

	internal void Release()
	{
		if (_tex != 0)
		{
			GL.DeleteTexture(_tex);
		}
		_tex = 0;
		_slots = 0;
		_owner = Array.Empty<long>();
		_hasData = Array.Empty<bool>();
		_centerX = (_centerZ = int.MinValue);
		_queue.Clear();
		_queued.Clear();
		_reported.Clear();
		MaxHeight = 0f;
	}

	private void Sweep(int cx, int cz)
	{
		_centerX = cx;
		_centerZ = cz;
		_sweep.Clear();
		int rangeChunks = _rangeChunks;
		for (int i = cz - rangeChunks; i <= cz + rangeChunks; i++)
		{
			for (int j = cx - rangeChunks; j <= cx + rangeChunks; j++)
			{
				int num = SlotIndex(j, i);
				long num2 = Key(j, i);
				if (_owner[num] != num2)
				{
					if (_owner[num] != long.MinValue)
					{
						UploadTile(j, i, _zeros);
					}
					_owner[num] = num2;
					_hasData[num] = false;
					int num3 = j - cx;
					int num4 = i - cz;
					_sweep.Add((num3 * num3 + num4 * num4, num2));
				}
			}
		}
		_sweep.Sort(((int Dist, long Key) a, (int Dist, long Key) b) => a.Dist.CompareTo(b.Dist));
		for (int num5 = 0; num5 < _sweep.Count; num5++)
		{
			Enqueue(_sweep[num5].Key);
		}
	}

	private void Enqueue(long key)
	{
		if (_queued.Add(key))
		{
			_queue.Enqueue(key);
		}
	}

	private void Drain(ClientMain game, double budgetMs)
	{
		if (_queue.Count == 0)
		{
			return;
		}
		EnsureCasters(game);
		long timestamp = Stopwatch.GetTimestamp();
		while (_queue.Count > 0)
		{
			long num = _queue.Dequeue();
			_queued.Remove(num);
			int mx = (int)num;
			int mz = (int)(num >> 32);
			int num2 = SlotIndex(mx, mz);
			if (_owner[num2] == num)
			{
				_hasData[num2] = Build(game, mx, mz);
				UploadTile(mx, mz, _levels);
				if (Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds >= budgetMs)
				{
					break;
				}
			}
		}
	}

	private bool Build(ClientMain game, int mx, int mz)
	{
		float[] array = _levels[0];
		Array.Clear(array);
		ClientWorldMap worldMap = game.WorldMap;
		bool flag = worldMap.GetMapChunk(mx, mz) != null;
		if (flag)
		{
			int num = (worldMap.MapSizeY + 32 - 1) / 32;
			if (_layers.Length < num)
			{
				_layers = new ChunkDataLayer[num];
				_layerFetched = new bool[num];
			}
			Array.Clear(_layers);
			Array.Clear(_layerFetched);
			int num2 = -1;
			int num3 = num - 1;
			while (num3 >= 0 && num2 < 0)
			{
				if (Layer(worldMap, mx, num3, mz) != null)
				{
					num2 = num3;
				}
				num3--;
			}
			bool[] casters = _casters;
			float[] tops = _tops;
			int num4 = 0;
			while (num2 >= 0 && num4 < 1024)
			{
				float num5 = 0f;
				int num6 = num2;
				while (num6 >= 0 && num5 <= 0f)
				{
					ChunkDataLayer chunkDataLayer = Layer(worldMap, mx, num6, mz);
					if (chunkDataLayer != null)
					{
						for (int num7 = 31; num7 >= 0; num7--)
						{
							int unsafe_PaletteCheck = chunkDataLayer.GetUnsafe_PaletteCheck((num7 << 10) | num4);
							if (unsafe_PaletteCheck > 0 && unsafe_PaletteCheck < casters.Length && casters[unsafe_PaletteCheck])
							{
								num5 = (float)(num6 * 32 + num7) + tops[unsafe_PaletteCheck];
								break;
							}
						}
					}
					num6--;
				}
				array[num4] = num5;
				num4++;
			}
		}
		for (int i = 1; i <= 5; i++)
		{
			float[] array2 = _levels[i - 1];
			float[] array3 = _levels[i];
			int num8 = 32 >> i;
			int num9 = num8 * 2;
			for (int j = 0; j < num8; j++)
			{
				for (int k = 0; k < num8; k++)
				{
					int num10 = j * 2 * num9 + k * 2;
					array3[j * num8 + k] = Math.Max(Math.Max(array2[num10], array2[num10 + 1]), Math.Max(array2[num10 + num9], array2[num10 + num9 + 1]));
				}
			}
		}
		if (_levels[5][0] > MaxHeight)
		{
			MaxHeight = _levels[5][0];
		}
		return flag;
	}

	private ChunkDataLayer? Layer(ClientWorldMap map, int mx, int cy, int mz)
	{
		if (_layerFetched[cy])
		{
			return _layers[cy];
		}
		_layerFetched[cy] = true;
		IWorldChunk chunk = map.GetChunk(mx, cy, mz);
		if (chunk == null || chunk.Disposed)
		{
			return null;
		}
		chunk.Unpack_ReadOnly();
		if (!(chunk.Data is ChunkData chunkData))
		{
			return null;
		}
		ChunkDataLayer blocksLayer = chunkData.blocksLayer;
		int[] array = blocksLayer?.palette;
		if (array == null)
		{
			return null;
		}
		int num = Math.Min(blocksLayer.paletteCount, array.Length);
		for (int i = 0; i < num; i++)
		{
			if (array[i] != 0)
			{
				return _layers[cy] = blocksLayer;
			}
		}
		return null;
	}

	private void UploadTile(int mx, int mz, float[][] levels)
	{
		if (_bindingBefore < 0)
		{
			_bindingBefore = GL.GetInteger(GetPName.TextureBinding2D);
			GL.BindTexture(TextureTarget.Texture2D, _tex);
		}
		int num = Mod(mx, _slots);
		int num2 = Mod(mz, _slots);
		for (int i = 0; i <= 5; i++)
		{
			int num3 = 32 >> i;
			GL.TexSubImage2D(TextureTarget.Texture2D, i, num * num3, num2 * num3, num3, num3, PixelFormat.Red, PixelType.Float, levels[i]);
		}
	}

	private void Allocate(int slots)
	{
		Release();
		_slots = slots;
		int num = slots * 32;
		int integer = GL.GetInteger(GetPName.TextureBinding2D);
		int integer2 = GL.GetInteger(GetPName.DrawFramebufferBinding);
		bool flag = GL.IsEnabled(EnableCap.ScissorTest);
		try
		{
			_tex = GL.GenTexture();
			GL.BindTexture(TextureTarget.Texture2D, _tex);
			for (int i = 0; i <= 5; i++)
			{
				GL.TexImage2D(TextureTarget.Texture2D, i, PixelInternalFormat.R16f, num >> i, num >> i, 0, PixelFormat.Red, PixelType.Float, IntPtr.Zero);
			}
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureBaseLevel, 0);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMaxLevel, 5);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, 9984);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, 9728);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, 10497);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, 10497);
			GL.Disable(EnableCap.ScissorTest);
			int num2 = GL.GenFramebuffer();
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, num2);
			float[] value = new float[4];
			for (int j = 0; j <= 5; j++)
			{
				GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _tex, j);
				GL.DrawBuffer(DrawBufferMode.ColorAttachment0);
				if (GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer) == FramebufferErrorCode.FramebufferComplete)
				{
					GL.ClearBuffer(ClearBuffer.Color, 0, value);
				}
			}
			GL.DeleteFramebuffer(num2);
		}
		finally
		{
			if (flag)
			{
				GL.Enable(EnableCap.ScissorTest);
			}
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, integer2);
			GL.BindTexture(TextureTarget.Texture2D, integer);
		}
		_owner = new long[slots * slots];
		Array.Fill(_owner, long.MinValue);
		_hasData = new bool[slots * slots];
		_centerX = (_centerZ = int.MinValue);
	}

	private void EnsureCasters(ClientMain game)
	{
		IList<Block> blocks = game.Blocks;
		if (_casters.Length == blocks.Count)
		{
			return;
		}
		bool[] array = new bool[blocks.Count];
		float[] array2 = new float[blocks.Count];
		for (int i = 1; i < array.Length; i++)
		{
			Block block = blocks[i];
			if (block == null || block.Id == 0 || block.IsLiquid())
			{
				continue;
			}
			EnumChunkRenderPass renderPass = block.RenderPass;
			if (((uint)(renderPass - 3) > 1u && renderPass != EnumChunkRenderPass.Meta) || 1 == 0)
			{
				EnumBlockMaterial blockMaterial = block.BlockMaterial;
				if ((blockMaterial != EnumBlockMaterial.Air && blockMaterial != EnumBlockMaterial.Plant) || 1 == 0)
				{
					array[i] = true;
					array2[i] = TopOf(block);
				}
			}
		}
		_casters = array;
		_tops = array2;
	}

	private static float TopOf(Block block)
	{
		Cuboidf[] selectionBoxes = block.SelectionBoxes;
		Cuboidf[] array = ((selectionBoxes != null && selectionBoxes.Length > 0) ? selectionBoxes : block.CollisionBoxes);
		if (array == null || array.Length == 0)
		{
			return 1f;
		}
		float num = 0f;
		for (int i = 0; i < array.Length; i++)
		{
			if (array[i] != null)
			{
				num = Math.Max(num, array[i].Y2);
			}
		}
		if (!(num <= 0f))
		{
			return Math.Min(num, 1f);
		}
		return 1f;
	}

	private int SlotIndex(int mx, int mz)
	{
		return Mod(mz, _slots) * _slots + Mod(mx, _slots);
	}

	private static int Mod(int v, int m)
	{
		return (v % m + m) % m;
	}

	private static int FloorDiv(int v, int d)
	{
		if (v < 0)
		{
			return -((-v + d - 1) / d);
		}
		return v / d;
	}

	private static long Key(int mx, int mz)
	{
		return ((long)mz << 32) | (uint)mx;
	}
}
