using System;
using System.Collections.Generic;
using HarmonyLib;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Core;
using SheyderMod.Core.Utils;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.GTAO;

public sealed class GtaoRenderer : IModFeature, IDisposable, IUniformSource, IPostEffect
{
	private readonly ICoreClientAPI _capi;

	private readonly Func<ConfigLoader> _getConfig;

	private readonly PostStep[] _steps;

	private const int PostOrder = 100;

	private static readonly EnumShaderProgram[] NoTargets = Array.Empty<EnumShaderProgram>();

	private const string ShaderName = "gtao";

	private const string DepthShaderName = "gtao_depth";

	private const string BlurShaderName = "gtao_blur";

	private static readonly int SsaoRawIndex = 13;

	private static readonly int SsaoBlurHIndex = 15;

	private static readonly int SsaoBlurVIndex = 14;

	private AccessTools.FieldRef<ClientPlatformWindows, bool>? _renderSsaoRef;

	private readonly ModContext _ctx;

	private readonly GlStateGuard _guard = new GlStateGuard();

	private ClientPlatformWindows? _platform;

	private MeshRef? _screenQuad;

	private readonly Vec2f _blurDir = new Vec2f();

	private readonly Vec2f _texel = new Vec2f();

	private readonly Vec2f _fullSize = new Vec2f();

	private int _prepassFbo;

	private int _prepassDepthTex;

	private int _prepassCentreTex;

	private int _prepassW;

	private int _prepassH;

	private static readonly DrawBuffersEnum[] PrepassDrawBuffers = new DrawBuffersEnum[2]
	{
		DrawBuffersEnum.ColorAttachment0,
		DrawBuffersEnum.ColorAttachment1
	};

	private bool _active;

	private float _intensity;

	private float _projScale = 1f;

	private float _projScaleY = 1f;

	public IReadOnlyList<PostStep> Steps => _steps;

	public string Id => "gtao";

	public GuiInterface? Page => null;

	public EnumShaderProgram[] Targets => NoTargets;

	public GtaoRenderer(ICoreClientAPI api, Func<ConfigLoader> getConfig, ModContext ctx)
	{
		_capi = api;
		_getConfig = getConfig;
		_ctx = ctx;
		_steps = new PostStep[2]
		{
			new PostStep(PostSlot.Postprocessing, 100, RenderAndSuppress),
			new PostStep(PostSlot.FinalComposition, 100, RestoreSsao)
		};
	}

	public bool IsEnabled(ConfigLoader c)
	{
		if (c.Gtao.Enabled)
		{
			return ClientSettings.SSAOQuality > 0;
		}
		return false;
	}

	public void Register(ModContext ctx)
	{
		ctx.Post.Register(this, Id);
		ctx.Shaders.Preload("gtao");
		ctx.Shaders.Preload("gtao_depth");
		ctx.Shaders.Preload("gtao_blur");
	}

	public void WriteStatic(IShaderProgram prog, EnumShaderProgram which, Provider frame)
	{
	}

	public void WritePerFrame(IShaderProgram prog, EnumShaderProgram which, Provider frame, float envelope)
	{
	}

	public void PrepareFrame(float dt, Provider frame, float envelope)
	{
		GtaoConfig gtao = _getConfig().Gtao;
		bool flag = ClientSettings.SSAOQuality > 0;
		bool flag2 = gtao.Enabled & flag;
		_active = flag && (flag2 || envelope > 0f);
		_intensity = (flag ? (envelope * Math.Clamp(gtao.Intensity, 0f, 2f)) : 0f);
		float[] currentProjectionMatrix = _capi.Render.CurrentProjectionMatrix;
		_projScale = ((currentProjectionMatrix != null && currentProjectionMatrix.Length >= 1) ? currentProjectionMatrix[0] : 1f);
		_projScaleY = ((currentProjectionMatrix != null && currentProjectionMatrix.Length >= 6) ? currentProjectionMatrix[5] : _projScale);
	}

	private void RenderAndSuppress(RenderScope scope)
	{
		if (!_active)
		{
			ReleasePrepass();
			return;
		}
		ClientPlatformWindows platform = scope.Platform;
		if (platform == null)
		{
			return;
		}
		try
		{
			_platform = platform;
			if (RenderGtaoPass())
			{
				if (_renderSsaoRef == null)
				{
					_renderSsaoRef = AccessTools.FieldRefAccess<ClientPlatformWindows, bool>("RenderSSAO");
				}
				_renderSsaoRef(platform) = false;
			}
		}
		catch (Exception ex)
		{
			_capi.Logger.Error("[SheyderMod] GTAO pass failed: " + ex.Message);
			_active = false;
		}
	}

	private void RestoreSsao(RenderScope scope)
	{
		if (!_active)
		{
			return;
		}
		ClientPlatformWindows platform = scope.Platform;
		if (platform == null)
		{
			return;
		}
		try
		{
			List<FrameBufferRef> frameBuffers = _capi.Render.FrameBuffers;
			if (frameBuffers != null && SsaoBlurVIndex < frameBuffers.Count && frameBuffers[SsaoBlurVIndex] != null)
			{
				if (_renderSsaoRef == null)
				{
					_renderSsaoRef = AccessTools.FieldRefAccess<ClientPlatformWindows, bool>("RenderSSAO");
				}
				_renderSsaoRef(platform) = true;
			}
		}
		catch
		{
		}
	}

	private bool RenderGtaoPass()
	{
		if (_platform == null)
		{
			return false;
		}
		if (_screenQuad == null)
		{
			_screenQuad = _platform.GetScreenQuad();
		}
		if (_screenQuad == null)
		{
			return false;
		}
		IShaderProgram shaderProgram = _ctx.Shaders.Get("gtao");
		if (shaderProgram == null)
		{
			return false;
		}
		IShaderProgram shaderProgram2 = _ctx.Shaders.Get("gtao_depth");
		if (shaderProgram2 == null)
		{
			return false;
		}
		IShaderProgram shaderProgram3 = _ctx.Shaders.Get("gtao_blur");
		List<FrameBufferRef> frameBuffers = _capi.Render.FrameBuffers;
		int num = 0;
		if (frameBuffers == null || num >= frameBuffers.Count || SsaoBlurVIndex >= frameBuffers.Count)
		{
			return false;
		}
		FrameBufferRef frameBufferRef = frameBuffers[num];
		FrameBufferRef frameBufferRef2 = frameBuffers[SsaoBlurVIndex];
		if (frameBufferRef?.ColorTextureIds == null || frameBufferRef.ColorTextureIds.Length < 4 || frameBufferRef2 == null)
		{
			return false;
		}
		int num2 = frameBufferRef.ColorTextureIds[2];
		int num3 = frameBufferRef.ColorTextureIds[3];
		if (num2 <= 0 || num3 <= 0)
		{
			return false;
		}
		int num4 = 1;
		int num5 = 0;
		if (num4 < frameBuffers.Count)
		{
			FrameBufferRef frameBufferRef3 = frameBuffers[num4];
			if (frameBufferRef3?.ColorTextureIds != null && frameBufferRef3.ColorTextureIds.Length > 1)
			{
				num5 = frameBufferRef3.ColorTextureIds[1];
			}
		}
		bool flag = shaderProgram3 != null && SsaoRawIndex < frameBuffers.Count && frameBuffers[SsaoRawIndex] != null && SsaoBlurHIndex < frameBuffers.Count && frameBuffers[SsaoBlurHIndex] != null;
		FrameBufferRef frameBufferRef4 = (flag ? frameBuffers[SsaoRawIndex] : frameBufferRef2);
		GtaoConfig gtao = _getConfig().Gtao;
		_guard.Capture();
		try
		{
			if (!EnsurePrepass(frameBufferRef4.Width, frameBufferRef4.Height))
			{
				return false;
			}
			GL.Disable(EnableCap.Blend);
			GL.Disable(EnableCap.DepthTest);
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, _prepassFbo);
			GL.Viewport(0, 0, _prepassW, _prepassH);
			shaderProgram2.Use();
			try
			{
				shaderProgram2.BindTexture2D("gPosition", num3, 0);
				shaderProgram2.BindTexture2D("gNormal", num2, 1);
				_platform.RenderFullscreenTriangle(_screenQuad);
			}
			finally
			{
				shaderProgram2.Stop();
			}
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, frameBufferRef4.FboId);
			GL.Viewport(0, 0, frameBufferRef4.Width, frameBufferRef4.Height);
			shaderProgram.Use();
			try
			{
				shaderProgram.BindTexture2D("gDepth", _prepassDepthTex, 0);
				shaderProgram.BindTexture2D("gCentre", _prepassCentreTex, 1);
				shaderProgram.BindTexture2D("revealage", (num5 > 0) ? num5 : _prepassCentreTex, 2);
				shaderProgram.Uniform("uRevealAtn", (num5 > 0) ? 0.75f : 0f);
				_fullSize.X = frameBufferRef.Width;
				_fullSize.Y = frameBufferRef.Height;
				shaderProgram.Uniform("uFullSize", _fullSize);
				shaderProgram.Uniform("uProjScale", _projScale);
				shaderProgram.Uniform("uProjScaleY", _projScaleY);
				shaderProgram.Uniform("uRadius", Math.Max(0.05f, gtao.Radius));
				shaderProgram.Uniform("uIntensity", _intensity);
				shaderProgram.Uniform("uPower", Math.Max(0.1f, gtao.Power));
				shaderProgram.Uniform("g_base_damp", Math.Clamp(gtao.FoliageBaseDamp, 0f, 1f));
				shaderProgram.Uniform("g_foliage_intensity", Math.Clamp(gtao.FoliageIntensity, 0f, 2f));
				shaderProgram.Uniform("uSlices", Math.Clamp(gtao.Slices, 1, 4));
				shaderProgram.Uniform("uSteps", Math.Clamp(gtao.Steps, 1, 8));
				_platform.RenderFullscreenTriangle(_screenQuad);
			}
			finally
			{
				shaderProgram.Stop();
			}
			if (flag)
			{
				FrameBufferRef frameBufferRef5 = frameBuffers[SsaoBlurHIndex];
				_texel.X = 1f / (float)Math.Max(1, frameBufferRef4.Width);
				_texel.Y = 1f / (float)Math.Max(1, frameBufferRef4.Height);
				shaderProgram3.Use();
				BlurPass(shaderProgram3, frameBuffers[SsaoRawIndex].ColorTextureIds[0], frameBufferRef5, 1f, 0f);
				BlurPass(shaderProgram3, frameBufferRef5.ColorTextureIds[0], frameBufferRef2, 0f, 1f);
				shaderProgram3.Stop();
			}
		}
		finally
		{
			_guard.Release();
			_platform.LoadFrameBuffer(EnumFrameBuffer.Primary);
			GL.BindTexture(TextureTarget.Texture2D, 0);
		}
		return true;
	}

	private void BlurPass(IShaderProgram blurShader, int srcTex, FrameBufferRef dst, float dirX, float dirY)
	{
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, dst.FboId);
		GL.Viewport(0, 0, dst.Width, dst.Height);
		blurShader.BindTexture2D("aoTex", srcTex, 0);
		_blurDir.X = dirX;
		_blurDir.Y = dirY;
		blurShader.Uniform("uDir", _blurDir);
		blurShader.Uniform("uTexel", _texel);
		_platform.RenderFullscreenTriangle(_screenQuad);
	}

	private bool EnsurePrepass(int w, int h)
	{
		if (_prepassFbo != 0 && _prepassW == w && _prepassH == h)
		{
			return true;
		}
		ReleasePrepass();
		if (w <= 0 || h <= 0)
		{
			return false;
		}
		_prepassDepthTex = CreatePrepassTexture(w, h, PixelInternalFormat.Rgba8);
		_prepassCentreTex = CreatePrepassTexture(w, h, PixelInternalFormat.Rgba16f);
		_prepassFbo = GL.GenFramebuffer();
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, _prepassFbo);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _prepassDepthTex, 0);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment1, TextureTarget.Texture2D, _prepassCentreTex, 0);
		GL.DrawBuffers(2, PrepassDrawBuffers);
		FramebufferErrorCode framebufferErrorCode = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
		if (framebufferErrorCode != FramebufferErrorCode.FramebufferComplete)
		{
			_capi.Logger.Error($"[SheyderMod] GTAO pre-pass framebuffer incomplete: {framebufferErrorCode}");
			ReleasePrepass();
			return false;
		}
		_prepassW = w;
		_prepassH = h;
		return true;
	}

	private static int CreatePrepassTexture(int w, int h, PixelInternalFormat format)
	{
		int num = GL.GenTexture();
		GL.BindTexture(TextureTarget.Texture2D, num);
		GL.TexImage2D(TextureTarget.Texture2D, 0, format, w, h, 0, PixelFormat.Rgba, PixelType.Float, IntPtr.Zero);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, 9728);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, 9728);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, 33071);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, 33071);
		return num;
	}

	private void ReleasePrepass()
	{
		if (_prepassFbo != 0)
		{
			GL.DeleteFramebuffer(_prepassFbo);
			_prepassFbo = 0;
		}
		if (_prepassDepthTex != 0)
		{
			GL.DeleteTexture(_prepassDepthTex);
			_prepassDepthTex = 0;
		}
		if (_prepassCentreTex != 0)
		{
			GL.DeleteTexture(_prepassCentreTex);
			_prepassCentreTex = 0;
		}
		_prepassW = (_prepassH = 0);
	}

	public void Dispose()
	{
		ReleasePrepass();
	}
}
