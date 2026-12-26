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

namespace SheyderMod.Features.Bloom;

public sealed class BloomRenderer : IModFeature, IDisposable, IUniformSource, IPostEffect
{
	private readonly ICoreClientAPI _capi;

	private readonly Func<ConfigLoader> _getConfig;

	private readonly PostStep[] _steps;

	private const int PostOrder = 200;

	private static readonly EnumShaderProgram[] NoTargets = Array.Empty<EnumShaderProgram>();

	private IShaderProgram? _finalChecked;

	private bool _finalHasComposite;

	private const string BrightShaderName = "bloom";

	private const string BlurShaderName = "bloom_blur";

	private const int BloomTextureUnit = 8;

	private const int DownsampleFactor = 4;

	private const int BlurIterations = 2;

	private readonly ModContext _ctx;

	private AccessTools.FieldRef<ClientPlatformWindows, bool>? _renderBloomRef;

	private bool _renderBloomGone;

	private ClientPlatformWindows? _platform;

	private MeshRef? _screenQuad;

	private FrameBufferRef? _brightFb;

	private FrameBufferRef? _blurFb;

	private int _brightTexId;

	private int _blurTexId;

	private int _width;

	private int _height;

	private bool _active;

	private bool _compositeBound;

	private float _intensity;

	private readonly Vec2f _blurDir = new Vec2f();

	private readonly Vec2f _srcTexel = new Vec2f();

	public IReadOnlyList<PostStep> Steps => _steps;

	public string Id => "bloom";

	public GuiInterface? Page => null;

	public EnumShaderProgram[] Targets => NoTargets;

	public BloomRenderer(ICoreClientAPI api, Func<ConfigLoader> getConfig, ModContext ctx)
	{
		_capi = api;
		_getConfig = getConfig;
		_ctx = ctx;
		_steps = new PostStep[2]
		{
			new PostStep(PostSlot.Postprocessing, 200, SuppressVanillaBloom),
			new PostStep(PostSlot.FinalComposition, 200, RenderBloomAndBindFinal)
		};
	}

	public bool IsEnabled(ConfigLoader c)
	{
		return c.Bloom.Enabled;
	}

	public void Register(ModContext ctx)
	{
		ctx.Post.Register(this, Id);
		ctx.Shaders.Preload("bloom");
		ctx.Shaders.Preload("bloom_blur");
	}

	public void WriteStatic(IShaderProgram prog, EnumShaderProgram which, Provider frame)
	{
	}

	public void WritePerFrame(IShaderProgram prog, EnumShaderProgram which, Provider frame, float envelope)
	{
	}

	public void PrepareFrame(float dt, Provider frame, float envelope)
	{
		BloomConfig bloom = _getConfig().Bloom;
		_active = (bloom.Enabled || envelope > 0f) && ClientSettings.Bloom && FinalHasComposite(_capi.Render.GetEngineShader(EnumShaderProgram.Final));
		_intensity = envelope * Math.Max(0f, bloom.Intensity);
	}

	private bool FinalHasComposite(IShaderProgram? finalProg)
	{
		if (finalProg == null)
		{
			return false;
		}
		if (finalProg != _finalChecked)
		{
			_finalChecked = finalProg;
			_finalHasComposite = finalProg.HasUniform("sm_bloomTex");
			if (!_finalHasComposite)
			{
				_capi.Logger.Warning("[SheyderMod] Bloom: the Final shader has no bloom composite (final.fsh replaced by another mod?), vanilla bloom stays.");
			}
		}
		return _finalHasComposite;
	}

	private void SuppressVanillaBloom(RenderScope scope)
	{
		if (!_active || _renderBloomGone)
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
			if (_renderBloomRef == null)
			{
				_renderBloomRef = AccessTools.FieldRefAccess<ClientPlatformWindows, bool>("RenderBloom");
			}
			_renderBloomRef(platform) = false;
		}
		catch
		{
			_renderBloomGone = true;
		}
	}

	private void RenderBloomAndBindFinal(RenderScope scope)
	{
		if (!_active && !_compositeBound)
		{
			return;
		}
		try
		{
			IShaderProgram engineShader = _capi.Render.GetEngineShader(EnumShaderProgram.Final);
			if (engineShader == null)
			{
				return;
			}
			IShaderProgram shaderProgram = _ctx.Shaders.Get("bloom");
			IShaderProgram shaderProgram2 = _ctx.Shaders.Get("bloom_blur");
			if (!_active || shaderProgram == null || shaderProgram2 == null)
			{
				if (!_compositeBound)
				{
					return;
				}
				_compositeBound = false;
				if (FinalHasComposite(engineShader))
				{
					engineShader.Use();
					try
					{
						engineShader.Uniform("sm_bloomEnabled", 0f);
						engineShader.Uniform("sm_bloomOverride", 0f);
						return;
					}
					finally
					{
						engineShader.Stop();
					}
				}
				return;
			}
			bool flag = RenderBloomPasses(shaderProgram, shaderProgram2);
			engineShader.Use();
			try
			{
				if (flag)
				{
					engineShader.BindTexture2D("sm_bloomTex", _brightTexId, 8);
					GL.ActiveTexture(TextureUnit.Texture0);
					engineShader.Uniform("sm_bloomEnabled", 1f);
					engineShader.Uniform("sm_bloomOverride", 1f);
					engineShader.Uniform("sm_bloomIntensity", _intensity);
					_compositeBound = true;
				}
				else
				{
					engineShader.Uniform("sm_bloomEnabled", 0f);
					engineShader.Uniform("sm_bloomOverride", 0f);
					_compositeBound = false;
				}
			}
			finally
			{
				engineShader.Stop();
			}
		}
		catch (Exception ex)
		{
			_capi.Logger.Error("[SheyderMod] Bloom pass failed: " + ex.Message);
			_active = false;
		}
	}

	private bool RenderBloomPasses(IShaderProgram brightShader, IShaderProgram blurShader)
	{
		if (_platform == null)
		{
			_platform = _capi.GetClientPlatformWindows();
		}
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
		List<FrameBufferRef> frameBuffers = _capi.Render.FrameBuffers;
		int num = 0;
		if (frameBuffers == null || num >= frameBuffers.Count || frameBuffers[num] == null)
		{
			return false;
		}
		FrameBufferRef frameBufferRef = frameBuffers[num];
		int num2 = ((frameBufferRef.ColorTextureIds != null && frameBufferRef.ColorTextureIds.Length != 0) ? frameBufferRef.ColorTextureIds[0] : 0);
		if (num2 <= 0)
		{
			return false;
		}
		int num3 = ((frameBufferRef.ColorTextureIds != null && frameBufferRef.ColorTextureIds.Length > 1) ? frameBufferRef.ColorTextureIds[1] : 0);
		if (num3 <= 0)
		{
			return false;
		}
		if (!EnsureFramebuffers(frameBufferRef))
		{
			return false;
		}
		BloomConfig bloom = _getConfig().Bloom;
		float value = Math.Max(0f, bloom.Threshold);
		float radius = Math.Max(0f, bloom.Radius);
		bool flag = GL.IsEnabled(EnableCap.Blend);
		bool flag2 = GL.IsEnabled(EnableCap.DepthTest);
		int integer = GL.GetInteger(GetPName.ActiveTexture);
		try
		{
			GL.Disable(EnableCap.Blend);
			GL.Disable(EnableCap.DepthTest);
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, _brightFb.FboId);
			GL.Viewport(0, 0, _width, _height);
			_srcTexel.X = 1f / (float)Math.Max(1, frameBufferRef.Width);
			_srcTexel.Y = 1f / (float)Math.Max(1, frameBufferRef.Height);
			brightShader.Use();
			try
			{
				brightShader.BindTexture2D("scene", num2, 0);
				brightShader.BindTexture2D("bloomMaskTex", num3, 1);
				brightShader.Uniform("sm_srcTexel", _srcTexel);
				brightShader.Uniform("sm_threshold", value);
				_platform.RenderFullscreenTriangle(_screenQuad);
			}
			finally
			{
				brightShader.Stop();
			}
			blurShader.Use();
			try
			{
				for (int i = 0; i < 2; i++)
				{
					BlurPass(blurShader, _brightTexId, _blurFb, 1f / (float)_width, 0f, radius);
					BlurPass(blurShader, _blurTexId, _brightFb, 0f, 1f / (float)_height, radius);
				}
			}
			finally
			{
				blurShader.Stop();
			}
		}
		finally
		{
			_platform.LoadFrameBuffer(EnumFrameBuffer.Primary);
			if (flag)
			{
				GL.Enable(EnableCap.Blend);
			}
			else
			{
				GL.Disable(EnableCap.Blend);
			}
			if (flag2)
			{
				GL.Enable(EnableCap.DepthTest);
			}
			else
			{
				GL.Disable(EnableCap.DepthTest);
			}
			GL.ActiveTexture((TextureUnit)integer);
			GL.BindTexture(TextureTarget.Texture2D, 0);
		}
		return true;
	}

	private void BlurPass(IShaderProgram blurShader, int srcTex, FrameBufferRef dst, float dirX, float dirY, float radius)
	{
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, dst.FboId);
		GL.Viewport(0, 0, dst.Width, dst.Height);
		blurShader.BindTexture2D("bloomTex", srcTex, 0);
		_blurDir.X = dirX;
		_blurDir.Y = dirY;
		blurShader.Uniform("sm_blurDir", _blurDir);
		blurShader.Uniform("sm_blurScale", radius);
		_platform.RenderFullscreenTriangle(_screenQuad);
	}

	private bool EnsureFramebuffers(FrameBufferRef primary)
	{
		int num = Math.Max(1, primary.Width / 4);
		int num2 = Math.Max(1, primary.Height / 4);
		if (num <= 1 || num2 <= 1)
		{
			return false;
		}
		if (_brightFb != null && _width == num && _height == num2)
		{
			return true;
		}
		DisposeFramebuffers();
		_brightFb = CreateLowResFb(num, num2);
		_blurFb = CreateLowResFb(num, num2);
		if (_brightFb == null || _blurFb == null)
		{
			DisposeFramebuffers();
			_platform?.LoadFrameBuffer(EnumFrameBuffer.Primary);
			GL.BindTexture(TextureTarget.Texture2D, 0);
			return false;
		}
		_brightTexId = _brightFb.ColorTextureIds[0];
		_blurTexId = _blurFb.ColorTextureIds[0];
		_width = num;
		_height = num2;
		_platform?.LoadFrameBuffer(EnumFrameBuffer.Primary);
		GL.BindTexture(TextureTarget.Texture2D, 0);
		return true;
	}

	private FrameBufferRef? CreateLowResFb(int w, int h)
	{
		FrameBufferRef frameBufferRef = new FrameBufferRef();
		frameBufferRef.FboId = GL.GenFramebuffer();
		frameBufferRef.Width = w;
		frameBufferRef.Height = h;
		frameBufferRef.ColorTextureIds = new int[1] { GL.GenTexture() };
		FrameBufferRef frameBufferRef2 = frameBufferRef;
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, frameBufferRef2.FboId);
		GL.BindTexture(TextureTarget.Texture2D, frameBufferRef2.ColorTextureIds[0]);
		GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.R11fG11fB10f, w, h, 0, PixelFormat.Rgb, PixelType.Float, IntPtr.Zero);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, 9729);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, 9729);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, 33071);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, 33071);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, frameBufferRef2.ColorTextureIds[0], 0);
		GL.DrawBuffer(DrawBufferMode.ColorAttachment0);
		FramebufferErrorCode framebufferErrorCode = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
		if (framebufferErrorCode != FramebufferErrorCode.FramebufferComplete)
		{
			_capi.Logger.Error($"[SheyderMod] Bloom FBO incomplete: {framebufferErrorCode}");
			try
			{
				_platform?.DisposeFrameBuffer(frameBufferRef2);
			}
			catch
			{
			}
			return null;
		}
		return frameBufferRef2;
	}

	private void DisposeFramebuffers()
	{
		if (_brightFb != null)
		{
			try
			{
				_platform?.DisposeFrameBuffer(_brightFb);
			}
			catch
			{
			}
			_brightFb = null;
		}
		if (_blurFb != null)
		{
			try
			{
				_platform?.DisposeFrameBuffer(_blurFb);
			}
			catch
			{
			}
			_blurFb = null;
		}
		_brightTexId = 0;
		_blurTexId = 0;
		_width = 0;
		_height = 0;
	}

	public void Dispose()
	{
		DisposeFramebuffers();
	}
}
