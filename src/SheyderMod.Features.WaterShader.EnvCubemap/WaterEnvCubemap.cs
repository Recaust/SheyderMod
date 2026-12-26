using System;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.WaterShader.EnvCubemap;

public sealed class WaterEnvCubemap : IDisposable
{
	private const string AssetDomain = "sheydermod";

	private const double TeleportDistSq = 4096.0;

	private static readonly Vec3f[] FaceZ = new Vec3f[6]
	{
		new Vec3f(1f, 0f, 0f),
		new Vec3f(-1f, 0f, 0f),
		new Vec3f(0f, 1f, 0f),
		new Vec3f(0f, -1f, 0f),
		new Vec3f(0f, 0f, 1f),
		new Vec3f(0f, 0f, -1f)
	};

	private static readonly Vec3f[] FaceS = new Vec3f[6]
	{
		new Vec3f(0f, 0f, -1f),
		new Vec3f(0f, 0f, 1f),
		new Vec3f(1f, 0f, 0f),
		new Vec3f(1f, 0f, 0f),
		new Vec3f(1f, 0f, 0f),
		new Vec3f(-1f, 0f, 0f)
	};

	private static readonly Vec3f[] FaceT = new Vec3f[6]
	{
		new Vec3f(0f, -1f, 0f),
		new Vec3f(0f, -1f, 0f),
		new Vec3f(0f, 0f, 1f),
		new Vec3f(0f, 0f, -1f),
		new Vec3f(0f, -1f, 0f),
		new Vec3f(0f, -1f, 0f)
	};

	private readonly ICoreClientAPI _capi;

	private ShaderProgram? _shader;

	private int _texId;

	private int _fboId;

	private int _size;

	private double _originX;

	private double _originY;

	private double _originZ;

	private bool _hasOrigin;

	private readonly Vec2f _linDepth = new Vec2f();

	private readonly float[] _clearSave = new float[4];

	public int TextureId => _texId;

	public WaterEnvCubemap(ICoreClientAPI capi)
	{
		_capi = capi;
	}

	public bool ReloadShader()
	{
		_shader?.Dispose();
		_shader = null;
		ShaderProgram shaderProgram = (ShaderProgram)_capi.Shader.NewShaderProgram();
		shaderProgram.AssetDomain = "sheydermod";
		_capi.Shader.RegisterFileShaderProgram("ssrenvcapture", shaderProgram);
		if (!shaderProgram.Compile())
		{
			_capi.Logger.Error("[SheyderMod] Water SSR shader 'ssrenvcapture' failed to compile.");
			return false;
		}
		_shader = shaderProgram;
		return true;
	}

	public void Capture(ClientPlatformWindows platform, MeshRef quad, WaterEnvCubemapConfig cfg, float[] viewProj, float[] proj, int sceneColorTex, int sceneDepthTex)
	{
		if (_shader == null || !EnsureResources(Math.Clamp(cfg.Resolution, 32, 512)))
		{
			return;
		}
		DropOnTeleport();
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fboId);
		GL.Viewport(0, 0, _size, _size);
		GL.Disable(EnableCap.DepthTest);
		GL.Enable(EnableCap.Blend);
		GL.BlendFuncSeparate(BlendingFactorSrc.SrcAlpha, BlendingFactorDest.OneMinusSrcAlpha, BlendingFactorSrc.One, BlendingFactorDest.OneMinusSrcAlpha);
		_linDepth.X = proj[14];
		_linDepth.Y = proj[10];
		_shader.Use();
		try
		{
			_shader.BindTexture2D("sceneColor", sceneColorTex, 0);
			_shader.BindTexture2D("sceneDepth", sceneDepthTex, 1);
			_shader.UniformMatrix("env_viewProj", viewProj);
			_shader.Uniform("env_linDepth", _linDepth);
			_shader.Uniform("env_rate", Math.Clamp(cfg.UpdateRate, 0.01f, 1f));
			_shader.Uniform("env_nearCut", Math.Max(1f, cfg.MinDistance));
			for (int i = 0; i < 6; i++)
			{
				GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, (TextureTarget)(34069 + i), _texId, 0);
				_shader.Uniform("env_faceZ", FaceZ[i]);
				_shader.Uniform("env_faceS", FaceS[i]);
				_shader.Uniform("env_faceT", FaceT[i]);
				platform.RenderFullscreenTriangle(quad);
			}
		}
		finally
		{
			_shader.Stop();
		}
	}

	public void Release()
	{
		if (_fboId != 0)
		{
			GL.DeleteFramebuffer(_fboId);
			_fboId = 0;
		}
		if (_texId != 0)
		{
			GL.DeleteTexture(_texId);
			_texId = 0;
		}
		_size = 0;
		_hasOrigin = false;
	}

	public void Dispose()
	{
		_shader?.Dispose();
		_shader = null;
		Release();
	}

	private bool EnsureResources(int size)
	{
		if (_texId != 0 && _size == size)
		{
			return true;
		}
		Release();
		_texId = GL.GenTexture();
		GL.BindTexture(TextureTarget.TextureCubeMap, _texId);
		for (int i = 0; i < 6; i++)
		{
			GL.TexImage2D((TextureTarget)(34069 + i), 0, PixelInternalFormat.Rgba16f, size, size, 0, PixelFormat.Rgba, PixelType.Float, IntPtr.Zero);
		}
		GL.TexParameter(TextureTarget.TextureCubeMap, TextureParameterName.TextureMinFilter, 9729);
		GL.TexParameter(TextureTarget.TextureCubeMap, TextureParameterName.TextureMagFilter, 9729);
		GL.TexParameter(TextureTarget.TextureCubeMap, TextureParameterName.TextureWrapS, 33071);
		GL.TexParameter(TextureTarget.TextureCubeMap, TextureParameterName.TextureWrapT, 33071);
		GL.TexParameter(TextureTarget.TextureCubeMap, TextureParameterName.TextureWrapR, 33071);
		GL.BindTexture(TextureTarget.TextureCubeMap, 0);
		_fboId = GL.GenFramebuffer();
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fboId);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.TextureCubeMapPositiveX, _texId, 0);
		GL.DrawBuffer(DrawBufferMode.ColorAttachment0);
		FramebufferErrorCode framebufferErrorCode = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
		if (framebufferErrorCode != FramebufferErrorCode.FramebufferComplete)
		{
			_capi.Logger.Error($"[SheyderMod] Water SSR env cubemap FBO incomplete: {framebufferErrorCode}");
			Release();
			return false;
		}
		_size = size;
		ClearFaces();
		return true;
	}

	private void DropOnTeleport()
	{
		EntityPos entityPos = _capi.World?.Player?.Entity?.Pos;
		if (entityPos == null)
		{
			return;
		}
		if (_hasOrigin)
		{
			double num = entityPos.X - _originX;
			double num2 = entityPos.Y - _originY;
			double num3 = entityPos.Z - _originZ;
			if (num * num + num2 * num2 + num3 * num3 > 4096.0)
			{
				ClearFaces();
			}
		}
		_originX = entityPos.X;
		_originY = entityPos.Y;
		_originZ = entityPos.Z;
		_hasOrigin = true;
	}

	private void ClearFaces()
	{
		GL.GetFloat(GetPName.ColorClearValue, _clearSave);
		bool flag = GL.IsEnabled(EnableCap.ScissorTest);
		if (flag)
		{
			GL.Disable(EnableCap.ScissorTest);
		}
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fboId);
		GL.ClearColor(0f, 0f, 0f, 0f);
		for (int i = 0; i < 6; i++)
		{
			GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, (TextureTarget)(34069 + i), _texId, 0);
			GL.Clear(ClearBufferMask.ColorBufferBit);
		}
		GL.ClearColor(_clearSave[0], _clearSave[1], _clearSave[2], _clearSave[3]);
		if (flag)
		{
			GL.Enable(EnableCap.ScissorTest);
		}
		_hasOrigin = false;
	}
}
