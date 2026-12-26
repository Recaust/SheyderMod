using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Core.Utils;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Core;

public sealed class FrameBufferPool : IDisposable
{
	private readonly ICoreClientAPI _capi;

	private readonly Dictionary<string, FrameBufferRef> _fbos = new Dictionary<string, FrameBufferRef>();

	private readonly Dictionary<string, PixelInternalFormat> _formats = new Dictionary<string, PixelInternalFormat>();

	private ClientPlatformWindows? _platform;

	private ClientPlatformWindows? Platform => _platform ?? (_platform = _capi.GetClientPlatformWindows());

	public FrameBufferPool(ICoreClientAPI capi)
	{
		_capi = capi;
	}

	public FrameBufferRef? GetOrCreate(string key, int width, int height, bool linear = true, PixelInternalFormat format = PixelInternalFormat.Rgba16f)
	{
		width = Math.Max(1, width);
		height = Math.Max(1, height);
		if (_fbos.TryGetValue(key, out FrameBufferRef value))
		{
			if (value.Width == width && value.Height == height && _formats[key] == format)
			{
				return value;
			}
			Release(key);
		}
		FrameBufferRef frameBufferRef = Create(width, height, linear, format);
		if (frameBufferRef != null)
		{
			_fbos[key] = frameBufferRef;
			_formats[key] = format;
		}
		return frameBufferRef;
	}

	public FrameBufferRef? Get(string key)
	{
		if (!_fbos.TryGetValue(key, out FrameBufferRef value))
		{
			return null;
		}
		return value;
	}

	private static PixelFormat UploadFormat(PixelInternalFormat format)
	{
		switch (format)
		{
		case PixelInternalFormat.R8:
		case PixelInternalFormat.R16f:
		case PixelInternalFormat.R32f:
			return PixelFormat.Red;
		case PixelInternalFormat.Rg8:
		case PixelInternalFormat.Rg16f:
		case PixelInternalFormat.Rg32f:
			return PixelFormat.Rg;
		case PixelInternalFormat.Rgb16f:
		case PixelInternalFormat.R11fG11fB10f:
			return PixelFormat.Rgb;
		default:
			return PixelFormat.Rgba;
		}
	}

	private FrameBufferRef? Create(int width, int height, bool linear, PixelInternalFormat format)
	{
		if (Platform == null)
		{
			return null;
		}
		int integer = GL.GetInteger(GetPName.DrawFramebufferBinding);
		FrameBufferRef frameBufferRef = new FrameBufferRef();
		frameBufferRef.FboId = GL.GenFramebuffer();
		frameBufferRef.Width = width;
		frameBufferRef.Height = height;
		frameBufferRef.ColorTextureIds = new int[1] { GL.GenTexture() };
		FrameBufferRef frameBufferRef2 = frameBufferRef;
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, frameBufferRef2.FboId);
		GL.BindTexture(TextureTarget.Texture2D, frameBufferRef2.ColorTextureIds[0]);
		GL.TexImage2D(TextureTarget.Texture2D, 0, format, width, height, 0, UploadFormat(format), PixelType.Float, IntPtr.Zero);
		int param = (linear ? 9729 : 9728);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, param);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, param);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, 33071);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, 33071);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, frameBufferRef2.ColorTextureIds[0], 0);
		GL.DrawBuffer(DrawBufferMode.ColorAttachment0);
		FramebufferErrorCode framebufferErrorCode = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
		GL.BindTexture(TextureTarget.Texture2D, 0);
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, integer);
		if (framebufferErrorCode != FramebufferErrorCode.FramebufferComplete)
		{
			_capi.Logger.Error($"[SheyderMod] framebuffer incomplete: {framebufferErrorCode}");
			try
			{
				Platform.DisposeFrameBuffer(frameBufferRef2);
			}
			catch
			{
			}
			return null;
		}
		return frameBufferRef2;
	}

	public void Release(string key)
	{
		if (!_fbos.Remove(key, out FrameBufferRef value))
		{
			return;
		}
		_formats.Remove(key);
		try
		{
			Platform?.DisposeFrameBuffer(value);
		}
		catch
		{
		}
	}

	public void Dispose()
	{
		foreach (FrameBufferRef value in _fbos.Values)
		{
			try
			{
				Platform?.DisposeFrameBuffer(value);
			}
			catch
			{
			}
		}
		_fbos.Clear();
		_formats.Clear();
	}
}
