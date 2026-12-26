using System;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Common;

namespace SheyderMod.Features.DynamicShadows.Casting;

internal sealed class CubeTextures : IDisposable
{
	internal const int TierCount = 3;

	private const int StaticOnlyTier = 2;

	private const int SolidLayers = 6;

	private const int SolidFoliageLayers = 12;

	private const int SolidFoliageEntityLayers = 18;

	private readonly int[] _layersPerSlot = new int[3];

	private readonly ILogger _logger;

	private readonly int[] _tex = new int[3];

	private readonly int[] _fbo = new int[3];

	private readonly int[] _size = new int[3];

	private readonly int[] _slots = new int[3];

	private int _maxArrayLayers;

	internal bool AnyEntityLayers
	{
		get
		{
			for (int i = 0; i < 3; i++)
			{
				if (_slots[i] > 0 && HasEntityLayers(i))
				{
					return true;
				}
			}
			return false;
		}
	}

	internal bool Allocated => _tex[0] != 0;

	internal double MegabytesHeld
	{
		get
		{
			long num = 0L;
			for (int i = 0; i < 3; i++)
			{
				num += (long)_slots[i] * (long)_layersPerSlot[i] * _size[i] * _size[i] * 2;
			}
			return (double)num / 1048576.0;
		}
	}

	internal int LayersPerSlot(int tier)
	{
		return _layersPerSlot[tier];
	}

	internal bool HasFoliageLayers(int tier)
	{
		return _layersPerSlot[tier] >= 12;
	}

	internal bool HasEntityLayers(int tier)
	{
		return _layersPerSlot[tier] >= 18;
	}

	internal CubeTextures(ILogger logger)
	{
		_logger = logger;
	}

	internal int FaceSize(int tier)
	{
		return _size[tier];
	}

	internal int SlotCount(int tier)
	{
		return _slots[tier];
	}

	internal int ArrayTexture(int tier)
	{
		return _tex[tier];
	}

	internal bool EnsureTiers(int[] sizes, int[] slots, bool entityLayers, out bool rebuilt)
	{
		rebuilt = false;
		bool flag = _tex[0] != 0;
		for (int i = 0; (i < 3) & flag; i++)
		{
			int num = WantLayers(i, entityLayers);
			int num2 = TierSlots(i, slots[i], num);
			if (_slots[i] != num2)
			{
				flag = false;
			}
			else if (num2 > 0 && (_size[i] != NormaliseSize(sizes[i]) || _layersPerSlot[i] != num))
			{
				flag = false;
			}
		}
		if (flag)
		{
			return true;
		}
		Dispose();
		rebuilt = true;
		for (int j = 0; j < 3; j++)
		{
			int layersPerSlot = WantLayers(j, entityLayers);
			int num3 = TierSlots(j, slots[j], layersPerSlot);
			if (num3 > 0 && !BuildTier(j, NormaliseSize(sizes[j]), num3, layersPerSlot))
			{
				if (j == 0)
				{
					Dispose();
					return false;
				}
				_logger.Warning($"[SheyderMod] Dynamic shadow tier {j} unavailable; its lights fall to a finer tier.");
				_slots[j] = 0;
			}
		}
		return true;
	}

	private static int WantLayers(int tier, bool entityLayers)
	{
		if (tier == 2)
		{
			return 6;
		}
		if (!entityLayers)
		{
			return 12;
		}
		return 18;
	}

	private int TierSlots(int tier, int requested, int layersPerSlot)
	{
		return Math.Min((tier == 0) ? Math.Max(1, requested) : Math.Max(0, requested), MaxSlotsPerTier(layersPerSlot));
	}

	private int MaxSlotsPerTier(int layersPerSlot)
	{
		if (_maxArrayLayers == 0)
		{
			_maxArrayLayers = GL.GetInteger(GetPName.MaxArrayTextureLayers);
		}
		return Math.Max(1, (_maxArrayLayers - 1) / layersPerSlot);
	}

	private bool BuildTier(int tier, int size, int slots, int layersPerSlot)
	{
		_size[tier] = size;
		_slots[tier] = slots;
		_layersPerSlot[tier] = layersPerSlot;
		_tex[tier] = CreateArray(size, slots * layersPerSlot);
		_fbo[tier] = CreateFramebuffer(_tex[tier], out var status);
		if (status != FramebufferErrorCode.FramebufferComplete)
		{
			_logger.Warning($"[SheyderMod] Dynamic shadow tier {tier} FBO incomplete: {status}");
			DisposeTier(tier);
			return false;
		}
		return true;
	}

	internal void AttachAndClearSolid(int tier, int localLayer, int face)
	{
		AttachAndClear(_tex[tier], FirstLayer(tier, localLayer) + face);
	}

	internal void AttachAndClearFoliage(int tier, int localLayer, int face)
	{
		if (!HasFoliageLayers(tier))
		{
			throw new InvalidOperationException($"Dynamic shadow tier {tier} has no foliage store.");
		}
		AttachAndClear(_tex[tier], FirstLayer(tier, localLayer) + 6 + face);
	}

	internal void AttachAndClearEntity(int tier, int localLayer, int face)
	{
		if (!HasEntityLayers(tier))
		{
			throw new InvalidOperationException($"Dynamic shadow tier {tier} has no entity store.");
		}
		AttachAndClear(_tex[tier], FirstLayer(tier, localLayer) + 12 + face);
	}

	private int FirstLayer(int tier, int localLayer)
	{
		if ((uint)localLayer >= (uint)_slots[tier])
		{
			throw new InvalidOperationException($"Dynamic shadow slot {localLayer} outside tier {tier} ({_slots[tier]} slots).");
		}
		return localLayer * _layersPerSlot[tier];
	}

	private static void AttachAndClear(int texture, int layer)
	{
		GL.FramebufferTextureLayer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, texture, 0, layer);
		GL.DepthMask(flag: true);
		float value = 1f;
		GL.ClearBuffer(ClearBuffer.Depth, 0, ref value);
	}

	internal void BindTier(int tier)
	{
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo[tier]);
		GL.Viewport(0, 0, _size[tier], _size[tier]);
	}

	private static int NormaliseSize(int size)
	{
		size = Math.Clamp(size, 128, 1024);
		return 1 << (int)Math.Round(Math.Log2(size));
	}

	private static int CreateArray(int size, int layers)
	{
		int num = GL.GenTexture();
		GL.BindTexture(TextureTarget.Texture2DArray, num);
		GL.TexImage3D(TextureTarget.Texture2DArray, 0, PixelInternalFormat.DepthComponent16, size, size, layers, 0, PixelFormat.DepthComponent, PixelType.UnsignedShort, IntPtr.Zero);
		GL.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMinFilter, 9728);
		GL.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMagFilter, 9728);
		GL.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapS, 33071);
		GL.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapT, 33071);
		GL.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureCompareMode, 0);
		GL.BindTexture(TextureTarget.Texture2DArray, 0);
		return num;
	}

	private static int CreateFramebuffer(int texture, out FramebufferErrorCode status)
	{
		int integer = GL.GetInteger(GetPName.DrawFramebufferBinding);
		int num = GL.GenFramebuffer();
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, num);
		GL.FramebufferTextureLayer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, texture, 0, 0);
		GL.DrawBuffer(DrawBufferMode.None);
		GL.ReadBuffer(ReadBufferMode.None);
		status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, integer);
		return num;
	}

	private void DisposeTier(int tier)
	{
		if (_fbo[tier] != 0)
		{
			GL.DeleteFramebuffer(_fbo[tier]);
			_fbo[tier] = 0;
		}
		if (_tex[tier] != 0)
		{
			GL.DeleteTexture(_tex[tier]);
			_tex[tier] = 0;
		}
		_size[tier] = 0;
		_slots[tier] = 0;
		_layersPerSlot[tier] = 0;
	}

	public void Dispose()
	{
		for (int i = 0; i < 3; i++)
		{
			DisposeTier(i);
		}
	}
}
