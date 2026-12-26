using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace SheyderMod.Features.SunShadows.Engine;

internal sealed class ShadowTarget
{
	private readonly int _index;

	private readonly string _name;

	private readonly List<int> _deadFbos = new List<int>();

	private readonly List<int> _deadTextures = new List<int>();

	private FrameBufferRef? _entry;

	private int _fbo;

	private int _tex;

	private int _size;

	private bool _d16;

	private int _origW;

	private int _origH;

	private bool _origEmpty;

	private int _origFbo;

	internal int Size => _size;

	internal int TextureId
	{
		get
		{
			if (_entry == null)
			{
				return 0;
			}
			return _tex;
		}
	}

	internal ShadowTarget(EnumFrameBuffer which)
	{
		_index = (int)which;
		_name = which.ToString();
	}

	internal bool Ensure(List<FrameBufferRef> buffers, int size, bool d16, ILogger log, bool takeEmpty = false)
	{
		FrameBufferRef frameBufferRef = ((_index < buffers.Count) ? buffers[_index] : null);
		if (_entry != null && _entry != frameBufferRef)
		{
			ForgetOrigFbo();
			_entry = null;
			_fbo = (_tex = 0);
		}
		if (_entry != null && (_entry.FboId != _fbo || _entry.DepthTextureId != _tex))
		{
			log.Warning("[SheyderMod] Sun shadows: the engine's {0} target was replaced by someone else; leaving it alone.", _name);
			RetireOurs();
			ForgetOrigFbo();
			_entry = null;
			return false;
		}
		if (_entry != null && _size == size && _d16 == d16)
		{
			return true;
		}
		if (frameBufferRef == null || frameBufferRef.Disposed || frameBufferRef.FboId == 0)
		{
			return false;
		}
		if (frameBufferRef.DepthTextureId == 0 && _entry == null && !takeEmpty)
		{
			return false;
		}
		int integer = GL.GetInteger(GetPName.DrawFramebufferBinding);
		int integer2 = GL.GetInteger(GetPName.TextureBinding2D);
		try
		{
			if (!CreateTarget(size, d16, out var fbo, out var tex))
			{
				log.Warning("[SheyderMod] Sun shadows: could not build a {0}-texel {1} target.", size, _name);
				return false;
			}
			if (_entry == null)
			{
				_origW = frameBufferRef.Width;
				_origH = frameBufferRef.Height;
				_origEmpty = frameBufferRef.DepthTextureId == 0;
				if (_origEmpty)
				{
					_origFbo = frameBufferRef.FboId;
				}
				else
				{
					_deadFbos.Add(frameBufferRef.FboId);
					_deadTextures.Add(frameBufferRef.DepthTextureId);
				}
				_entry = frameBufferRef;
			}
			else
			{
				RetireOurs();
			}
			_fbo = fbo;
			_tex = tex;
			_size = size;
			_d16 = d16;
			frameBufferRef.FboId = fbo;
			frameBufferRef.DepthTextureId = tex;
			frameBufferRef.Width = size;
			frameBufferRef.Height = size;
			return true;
		}
		finally
		{
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, integer);
			GL.BindTexture(TextureTarget.Texture2D, integer2);
		}
	}

	internal void Restore(List<FrameBufferRef>? buffers)
	{
		if (_entry == null)
		{
			return;
		}
		FrameBufferRef entry = _entry;
		bool num = buffers != null && _index < buffers.Count && buffers[_index] == entry && entry.FboId == _fbo && entry.DepthTextureId == _tex;
		_entry = null;
		if (!num)
		{
			ForgetOrigFbo();
			_fbo = (_tex = 0);
			return;
		}
		if (_origEmpty)
		{
			entry.FboId = _origFbo;
			entry.DepthTextureId = 0;
			entry.Width = _origW;
			entry.Height = _origH;
			_origFbo = 0;
			_origEmpty = false;
			RetireOurs();
			return;
		}
		int integer = GL.GetInteger(GetPName.DrawFramebufferBinding);
		int integer2 = GL.GetInteger(GetPName.TextureBinding2D);
		try
		{
			if (CreateTarget(_origW, d16: false, out var fbo, out var tex, _origH))
			{
				entry.FboId = fbo;
				entry.DepthTextureId = tex;
				entry.Width = _origW;
				entry.Height = _origH;
				RetireOurs();
			}
			else
			{
				_fbo = (_tex = 0);
			}
		}
		finally
		{
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, integer);
			GL.BindTexture(TextureTarget.Texture2D, integer2);
		}
	}

	internal void FlushDeletes()
	{
		for (int i = 0; i < _deadFbos.Count; i++)
		{
			GL.DeleteFramebuffer(_deadFbos[i]);
		}
		for (int j = 0; j < _deadTextures.Count; j++)
		{
			GL.DeleteTexture(_deadTextures[j]);
		}
		_deadFbos.Clear();
		_deadTextures.Clear();
	}

	private void RetireOurs()
	{
		if (_fbo != 0)
		{
			_deadFbos.Add(_fbo);
		}
		if (_tex != 0)
		{
			_deadTextures.Add(_tex);
		}
		_fbo = (_tex = 0);
	}

	private void ForgetOrigFbo()
	{
		if (_origEmpty && _origFbo != 0)
		{
			_deadFbos.Add(_origFbo);
		}
		_origFbo = 0;
		_origEmpty = false;
	}

	private static bool CreateTarget(int width, bool d16, out int fbo, out int tex, int height = -1)
	{
		if (height <= 0)
		{
			height = width;
		}
		tex = GL.GenTexture();
		GL.BindTexture(TextureTarget.Texture2D, tex);
		GL.TexImage2D(TextureTarget.Texture2D, 0, d16 ? PixelInternalFormat.DepthComponent16 : PixelInternalFormat.DepthComponent32, width, height, 0, PixelFormat.DepthComponent, d16 ? PixelType.UnsignedShort : PixelType.Float, IntPtr.Zero);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, 9729);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, 9729);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureCompareMode, 34894);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureCompareFunc, 515);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureBorderColor, new float[4] { 1f, 1f, 1f, 1f });
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, 33069);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, 33069);
		fbo = GL.GenFramebuffer();
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, TextureTarget.Texture2D, tex, 0);
		GL.DrawBuffer(DrawBufferMode.None);
		GL.ReadBuffer(ReadBufferMode.None);
		if (GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer) == FramebufferErrorCode.FramebufferComplete)
		{
			return true;
		}
		GL.DeleteFramebuffer(fbo);
		GL.DeleteTexture(tex);
		fbo = (tex = 0);
		return false;
	}
}
