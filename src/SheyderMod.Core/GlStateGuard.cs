using System;
using OpenTK.Graphics.OpenGL;

namespace SheyderMod.Core;

public sealed class GlStateGuard : IDisposable
{
	private readonly int[] _viewport = new int[4];

	private readonly float[] _clearColour = new float[4];

	private int _framebuffer;

	private int _activeTexture;

	private TriangleFace _cullMode;

	private bool _blend;

	private bool _depthTest;

	private bool _cullFace;

	private bool _scissor;

	private bool _depthMask;

	internal bool Held { get; private set; }

	internal void Capture()
	{
		if (!Held)
		{
			Held = true;
			_framebuffer = GL.GetInteger(GetPName.DrawFramebufferBinding);
			GL.GetInteger(GetPName.Viewport, _viewport);
			GL.GetFloat(GetPName.ColorClearValue, _clearColour);
			_blend = GL.IsEnabled(EnableCap.Blend);
			_depthTest = GL.IsEnabled(EnableCap.DepthTest);
			_cullFace = GL.IsEnabled(EnableCap.CullFace);
			_cullMode = (TriangleFace)GL.GetInteger(GetPName.CullFaceMode);
			_scissor = GL.IsEnabled(EnableCap.ScissorTest);
			GL.GetBoolean(GetPName.DepthWritemask, out _depthMask);
			_activeTexture = GL.GetInteger(GetPName.ActiveTexture);
		}
	}

	internal void Release()
	{
		if (Held)
		{
			Held = false;
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
			GL.Viewport(_viewport[0], _viewport[1], _viewport[2], _viewport[3]);
			GL.ClearColor(_clearColour[0], _clearColour[1], _clearColour[2], _clearColour[3]);
			GL.DepthMask(_depthMask);
			Toggle(EnableCap.Blend, _blend);
			Toggle(EnableCap.DepthTest, _depthTest);
			GL.CullFace(_cullMode);
			Toggle(EnableCap.CullFace, _cullFace);
			Toggle(EnableCap.ScissorTest, _scissor);
			GL.ActiveTexture((TextureUnit)_activeTexture);
		}
	}

	public void Dispose()
	{
		Release();
	}

	private static void Toggle(EnableCap cap, bool on)
	{
		if (on)
		{
			GL.Enable(cap);
		}
		else
		{
			GL.Disable(cap);
		}
	}
}
