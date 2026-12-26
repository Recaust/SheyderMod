using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Core;
using SheyderMod.Core.Utils;
using SheyderMod.Features.WaterRipples;
using SheyderMod.Features.WaterShader.EnvCubemap;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.WaterShader;

public sealed class WaterSsrRenderer : IModFeature, IDisposable, IRenderPass
{
	private const string AssetDomain = "sheydermod";

	private const int EnvCubeUnit = 3;

	private readonly ICoreClientAPI _capi;

	private readonly Func<ConfigLoader> _getConfig;

	private readonly Provider _frame;

	private readonly WaterRippleFeature _ripples;

	private ClientPlatformWindows? _platform;

	private MeshRef? _screenQuad;

	private ShaderProgram? _genShader;

	private ShaderProgram? _compositeShader;

	private ShaderProgram? _blurShader;

	private ShaderProgram? _taaShader;

	private readonly WaterEnvCubemap _env;

	private FrameBufferRef? _ssrFb;

	private int _ssrTexId;

	private int _ssrW;

	private int _ssrH;

	private FrameBufferRef? _blurFb;

	private int _blurTexId;

	private FrameBufferRef? _histFbA;

	private FrameBufferRef? _histFbB;

	private int _histTexA;

	private int _histTexB;

	private bool _histWriteA = true;

	private bool _historyValid;

	private int _waterQuery;

	private bool _waterQueryPending;

	private bool _waterSeen = true;

	private int _waterHold;

	private const int WaterHoldFrames = 8;

	private readonly float[] _invProj = Mat4f.Create();

	private readonly float[] _invModelView = Mat4f.Create();

	private readonly float[] _viewProj = Mat4f.Create();

	private readonly float[] _prevViewProj = Mat4f.Create();

	private readonly Vec3f _playerPos = new Vec3f();

	private readonly Vec3f _prevPlayerPos = new Vec3f();

	private readonly Vec3f _camDelta = new Vec3f();

	private readonly Vec2f _texel = new Vec2f();

	private readonly Vec2f _blurDir = new Vec2f();

	private readonly Vec2f _gateRadius = new Vec2f();

	private readonly Vec3f _skyColor = new Vec3f();

	private readonly RenderStep[] _steps;

	public string Id => "waterssr";

	public GuiInterface? Page => null;

	public IReadOnlyList<RenderStep> Steps => _steps;

	public WaterSsrRenderer(ICoreClientAPI api, Func<ConfigLoader> getConfig, Provider frame, WaterRippleFeature ripples)
	{
		_capi = api;
		_getConfig = getConfig;
		_frame = frame;
		_ripples = ripples;
		_env = new WaterEnvCubemap(api);
		_capi.Event.ReloadShader += ReloadShaders;
		_steps = new RenderStep[1]
		{
			new RenderStep(EnumRenderStage.AfterOIT, 0.0, (float dt, RenderScope _) =>
			{
				RenderPass(dt);
			})
		};
	}

	public bool IsEnabled(ConfigLoader c)
	{
		return true;
	}

	public void Register(ModContext ctx)
	{
	}

	private void RenderPass(float deltaTime)
	{
		WaterConfig water = _getConfig().Water;
		if (!water.Enabled || _genShader == null || _compositeShader == null)
		{
			_historyValid = false;
			_waterSeen = true;
			_env.Release();
			return;
		}
		_frame.EnsureUpdated(deltaTime);
		if (_frame.CameraInWater)
		{
			_historyValid = false;
			_waterSeen = true;
			return;
		}
		if (_platform == null)
		{
			_platform = _capi.GetClientPlatformWindows();
		}
		if (_platform == null)
		{
			return;
		}
		if (_screenQuad == null)
		{
			_screenQuad = _platform.GetScreenQuad();
		}
		if (_screenQuad == null)
		{
			return;
		}
		List<FrameBufferRef> frameBuffers = _capi.Render.FrameBuffers;
		int num = 0;
		int num2 = 5;
		if (frameBuffers == null || num >= frameBuffers.Count || frameBuffers[num] == null)
		{
			return;
		}
		FrameBufferRef frameBufferRef = frameBuffers[num];
		int num3 = ((frameBufferRef.ColorTextureIds != null && frameBufferRef.ColorTextureIds.Length != 0) ? frameBufferRef.ColorTextureIds[0] : 0);
		int depthTextureId = frameBufferRef.DepthTextureId;
		int num4 = ((num2 < frameBuffers.Count && frameBuffers[num2] != null) ? frameBuffers[num2].DepthTextureId : 0);
		if (num3 <= 0 || depthTextureId <= 0 || num4 <= 0)
		{
			_historyValid = false;
		}
		else
		{
			if (!EnsureFramebuffer(frameBufferRef, Math.Clamp(water.Downsample, 1, 8)))
			{
				return;
			}
			float[] currentProjectionMatrix = _capi.Render.CurrentProjectionMatrix;
			float[] cameraMatrixOriginf = _capi.Render.CameraMatrixOriginf;
			Mat4f.Invert(_invProj, currentProjectionMatrix);
			Mat4f.Invert(_invModelView, cameraMatrixOriginf);
			Mat4f.Mul(_viewProj, currentProjectionMatrix, cameraMatrixOriginf);
			DefaultShaderUniforms shaderUniforms = _capi.Render.ShaderUniforms;
			Vec3f vec3f = shaderUniforms?.PlayerPosForFoam ?? shaderUniforms?.PlayerPos;
			if (vec3f != null)
			{
				_playerPos.Set(vec3f.X, vec3f.Y, vec3f.Z);
			}
			Vec4f vec4f = _capi.Ambient?.BlendedFogColor;
			if (vec4f != null)
			{
				_skyColor.Set(vec4f.X, vec4f.Y, vec4f.Z);
			}
			_camDelta.Set(_playerPos.X - _prevPlayerPos.X, _playerPos.Y - _prevPlayerPos.Y, _playerPos.Z - _prevPlayerPos.Z);
			bool flag = GL.IsEnabled(EnableCap.Blend);
			bool flag2 = GL.IsEnabled(EnableCap.DepthTest);
			bool flag3 = GL.IsEnabled(EnableCap.TextureCubeMapSeamless);
			int integer = GL.GetInteger(GetPName.BlendSrcRgb);
			int integer2 = GL.GetInteger(GetPName.BlendDstRgb);
			int integer3 = GL.GetInteger(GetPName.BlendSrcAlpha);
			int integer4 = GL.GetInteger(GetPName.BlendDstAlpha);
			int integer5 = GL.GetInteger(GetPName.ActiveTexture);
			try
			{
				if (!UpdateWaterGate())
				{
					_historyValid = false;
					GL.BindFramebuffer(FramebufferTarget.Framebuffer, _blurFb.FboId);
					GL.Viewport(0, 0, _ssrW, _ssrH);
					Composite(water, _ssrTexId, num4, depthTextureId, probe: true);
					return;
				}
				WaterEnvCubemapConfig cubemap = water.Cubemap;
				bool enabled = cubemap.Enabled;
				if (enabled)
				{
					_env.Capture(_platform, _screenQuad, cubemap, _viewProj, currentProjectionMatrix, num3, depthTextureId);
				}
				else
				{
					_env.Release();
				}
				GL.Enable(EnableCap.TextureCubeMapSeamless);
				float envStrength = ((enabled && _env.TextureId > 0) ? Math.Clamp(cubemap.Strength, 0f, 1f) : 0f);
				RenderGenPass(water, currentProjectionMatrix, cameraMatrixOriginf, num3, depthTextureId, num4, envStrength);
				bool num5 = water.Taa && _taaShader != null && _histFbA != null && _histFbB != null;
				int num6 = _ssrTexId;
				if (num5)
				{
					RenderTaaPass(num4);
					num6 = (_histWriteA ? _histTexA : _histTexB);
				}
				int srcTex = num6;
				if (_blurShader != null && _blurFb != null && water.Blur > 0.001f)
				{
					BlurPass(water, num6, _blurFb, 1f / (float)_ssrW, 0f);
					BlurPass(water, _blurTexId, _ssrFb, 0f, 1f / (float)_ssrH);
					srcTex = _ssrTexId;
				}
				_platform.LoadFrameBuffer(EnumFrameBuffer.Primary);
				Composite(water, srcTex, num4, depthTextureId);
				if (num5)
				{
					_historyValid = true;
					_histWriteA = !_histWriteA;
				}
				else
				{
					_historyValid = false;
				}
				Array.Copy(_viewProj, _prevViewProj, 16);
				_prevPlayerPos.Set(_playerPos.X, _playerPos.Y, _playerPos.Z);
			}
			catch (Exception ex)
			{
				_capi.Logger.Error("[SheyderMod] Water SSR pass failed: " + ex.Message);
				_historyValid = false;
			}
			finally
			{
				_platform.LoadFrameBuffer(EnumFrameBuffer.Primary);
				GL.BlendFuncSeparate((BlendingFactorSrc)integer, (BlendingFactorDest)integer2, (BlendingFactorSrc)integer3, (BlendingFactorDest)integer4);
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
				if (flag3)
				{
					GL.Enable(EnableCap.TextureCubeMapSeamless);
				}
				else
				{
					GL.Disable(EnableCap.TextureCubeMapSeamless);
				}
				GL.ActiveTexture(TextureUnit.Texture3);
				GL.BindTexture(TextureTarget.TextureCubeMap, 0);
				GL.ActiveTexture((TextureUnit)integer5);
				GL.BindTexture(TextureTarget.Texture2D, 0);
			}
		}
	}

	private void RenderGenPass(WaterConfig cfg, float[] proj, float[] modelView, int sceneColorTex, int sceneDepthTex, int liquidDepthTex, float envStrength)
	{
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, _ssrFb.FboId);
		GL.Viewport(0, 0, _ssrW, _ssrH);
		GL.Disable(EnableCap.Blend);
		GL.Disable(EnableCap.DepthTest);
		_genShader.Use();
		_genShader.BindTexture2D("liquidDepth", liquidDepthTex, 0);
		_genShader.BindTexture2D("sceneDepth", sceneDepthTex, 1);
		_genShader.BindTexture2D("sceneColor", sceneColorTex, 2);
		_genShader.UniformMatrix("ssr_proj", proj);
		_genShader.UniformMatrix("ssr_invProj", _invProj);
		_genShader.UniformMatrix("ssr_modelView", modelView);
		_genShader.UniformMatrix("ssr_invModelView", _invModelView);
		_genShader.Uniform("ssr_steps", Math.Clamp(cfg.Steps, 2, 16));
		_genShader.Uniform("ssr_landSaturation", Math.Max(0f, cfg.LandSaturation));
		_genShader.Uniform("ssr_skyColor", _skyColor);
		_genShader.Uniform("ssr_envStrength", envStrength);
		UpdateGateRadius(cfg);
		_genShader.Uniform("ssr_gateRadius", _gateRadius);
		_genShader.BindTextureCube("ssr_envCube", _env.TextureId, 3);
		_platform.RenderFullscreenTriangle(_screenQuad);
		_genShader.Stop();
	}

	private void UpdateGateRadius(WaterConfig cfg)
	{
		float num = 4f * Math.Max(0f, cfg.Blur) + 1f + 1f;
		float num2 = 0.06f * Math.Max(0f, cfg.Distortion) + 0.01f;
		_gateRadius.X = Math.Min(0.25f, ((_ssrW > 0) ? (num / (float)_ssrW) : 0f) + num2);
		_gateRadius.Y = Math.Min(0.25f, ((_ssrH > 0) ? (num / (float)_ssrH) : 0f) + num2);
	}

	private void RenderTaaPass(int liquidDepthTex)
	{
		FrameBufferRef frameBufferRef = (_histWriteA ? _histFbA : _histFbB);
		int textureId = (_histWriteA ? _histTexB : _histTexA);
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, frameBufferRef.FboId);
		GL.Viewport(0, 0, frameBufferRef.Width, frameBufferRef.Height);
		GL.Disable(EnableCap.Blend);
		GL.Disable(EnableCap.DepthTest);
		_texel.X = ((_ssrW > 0) ? (1f / (float)_ssrW) : 0f);
		_texel.Y = ((_ssrH > 0) ? (1f / (float)_ssrH) : 0f);
		_taaShader.Use();
		_taaShader.BindTexture2D("ssrCurrent", _ssrTexId, 0);
		_taaShader.BindTexture2D("ssrHistory", textureId, 1);
		_taaShader.BindTexture2D("liquidDepth", liquidDepthTex, 2);
		_taaShader.UniformMatrix("ssr_invProj", _invProj);
		_taaShader.UniformMatrix("ssr_invModelView", _invModelView);
		_taaShader.UniformMatrix("ssr_prevViewProj", _prevViewProj);
		_taaShader.Uniform("ssr_camDelta", _camDelta);
		_taaShader.Uniform("ssr_texel", _texel);
		_taaShader.Uniform("ssr_historyValid", _historyValid ? 1f : 0f);
		_platform.RenderFullscreenTriangle(_screenQuad);
		_taaShader.Stop();
	}

	private void BlurPass(WaterConfig cfg, int srcTex, FrameBufferRef dst, float dirX, float dirY)
	{
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, dst.FboId);
		GL.Viewport(0, 0, dst.Width, dst.Height);
		GL.Disable(EnableCap.Blend);
		GL.Disable(EnableCap.DepthTest);
		_blurShader.Use();
		_blurShader.BindTexture2D("ssrTex", srcTex, 0);
		_blurDir.X = dirX;
		_blurDir.Y = dirY;
		_blurShader.Uniform("ssr_blurDir", _blurDir);
		_blurShader.Uniform("ssr_blurScale", Math.Max(0f, cfg.Blur));
		_platform.RenderFullscreenTriangle(_screenQuad);
		_blurShader.Stop();
	}

	private void Composite(WaterConfig cfg, int srcTex, int liquidDepthTex, int sceneDepthTex, bool probe = false)
	{
		GL.Disable(EnableCap.DepthTest);
		if (cfg.Debug | probe)
		{
			GL.Disable(EnableCap.Blend);
		}
		else
		{
			GL.Enable(EnableCap.Blend);
			GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
		}
		DefaultShaderUniforms shaderUniforms = _capi.Render.ShaderUniforms;
		IAmbientManager ambient = _capi.Ambient;
		_compositeShader.Use();
		_compositeShader.BindTexture2D("ssrTex", srcTex, 0);
		_compositeShader.BindTexture2D("liquidDepth", liquidDepthTex, 1);
		_compositeShader.BindTexture2D("sceneDepth", sceneDepthTex, 2);
		_compositeShader.UniformMatrix("ssr_invProj", _invProj);
		_compositeShader.UniformMatrix("ssr_invModelView", _invModelView);
		_compositeShader.Uniform("ssr_playerPos", _playerPos);
		_compositeShader.Uniform("ssr_waveCounter", shaderUniforms.WaterWaveCounter);
		_compositeShader.Uniform("ssr_windWaveCounter", shaderUniforms.WindWaveCounter);
		_compositeShader.Uniform("ssr_flowCounter", shaderUniforms.WaterFlowCounter);
		_compositeShader.Uniform("ssr_distort", Math.Max(0f, cfg.Distortion));
		_compositeShader.Uniform("ssr_strength", Math.Max(0f, cfg.Strength));
		_compositeShader.Uniform("ssr_grain", Math.Max(0f, cfg.Grain));
		_compositeShader.Uniform("ssr_debug", cfg.Debug ? 1f : 0f);
		_compositeShader.Uniform("ssr_fogDensity", ambient.BlendedFogDensity);
		_compositeShader.Uniform("ssr_fogMin", ambient.BlendedFogMin);
		_compositeShader.Uniform("ssr_flatFogDensity", shaderUniforms.FlagFogDensity);
		_compositeShader.Uniform("ssr_flatFogStart", shaderUniforms.FlatFogStartYPos - shaderUniforms.PlayerPos.Y);
		int ssrRippleCount = _ripples.SsrRippleCount;
		_compositeShader.Uniform("rp_count", ssrRippleCount);
		if (ssrRippleCount > 0)
		{
			_compositeShader.Uniforms4("rp_a", ssrRippleCount, _ripples.SsrRippleA);
			_compositeShader.Uniforms4("rp_b", ssrRippleCount, _ripples.SsrRippleB);
		}
		bool flag = !_waterQueryPending;
		if (flag)
		{
			if (_waterQuery == 0)
			{
				_waterQuery = GL.GenQuery();
			}
			GL.BeginQuery(QueryTarget.AnySamplesPassed, _waterQuery);
		}
		try
		{
			_platform.RenderFullscreenTriangle(_screenQuad);
		}
		finally
		{
			if (flag)
			{
				GL.EndQuery(QueryTarget.AnySamplesPassed);
				_waterQueryPending = true;
			}
		}
		_compositeShader.Stop();
	}

	private bool UpdateWaterGate()
	{
		if (_waterQueryPending)
		{
			GL.GetQueryObject(_waterQuery, GetQueryObjectParam.QueryResultAvailable, out int @params);
			if (@params != 0)
			{
				GL.GetQueryObject(_waterQuery, GetQueryObjectParam.QueryResult, out int params2);
				_waterQueryPending = false;
				_waterSeen = params2 != 0;
				if (_waterSeen)
				{
					_waterHold = 8;
				}
			}
		}
		if (_waterHold > 0)
		{
			_waterHold--;
		}
		if (!_waterSeen)
		{
			return _waterHold > 0;
		}
		return true;
	}

	private bool EnsureFramebuffer(FrameBufferRef primary, int downsample)
	{
		int num = Math.Max(1, primary.Width / downsample);
		int num2 = Math.Max(1, primary.Height / downsample);
		if (num <= 1 || num2 <= 1)
		{
			return false;
		}
		if (_ssrFb != null && _ssrW == num && _ssrH == num2)
		{
			return true;
		}
		DisposeFramebuffer();
		_ssrFb = CreateLowResFb(num, num2);
		_blurFb = CreateLowResFb(num, num2);
		_histFbA = CreateLowResFb(num, num2);
		_histFbB = CreateLowResFb(num, num2);
		if (_ssrFb == null || _blurFb == null || _histFbA == null || _histFbB == null)
		{
			DisposeFramebuffer();
			_platform?.LoadFrameBuffer(EnumFrameBuffer.Primary);
			GL.BindTexture(TextureTarget.Texture2D, 0);
			return false;
		}
		_ssrTexId = _ssrFb.ColorTextureIds[0];
		_blurTexId = _blurFb.ColorTextureIds[0];
		_histTexA = _histFbA.ColorTextureIds[0];
		_histTexB = _histFbB.ColorTextureIds[0];
		_ssrW = num;
		_ssrH = num2;
		_histWriteA = true;
		_historyValid = false;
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
		GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba16f, w, h, 0, PixelFormat.Rgba, PixelType.Float, IntPtr.Zero);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, 9729);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, 9729);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, 33071);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, 33071);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, frameBufferRef2.ColorTextureIds[0], 0);
		GL.DrawBuffer(DrawBufferMode.ColorAttachment0);
		FramebufferErrorCode framebufferErrorCode = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
		if (framebufferErrorCode != FramebufferErrorCode.FramebufferComplete)
		{
			_capi.Logger.Error($"[SheyderMod] Water SSR FBO incomplete: {framebufferErrorCode}");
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

	private bool ReloadShaders()
	{
		_genShader?.Dispose();
		_genShader = null;
		_taaShader?.Dispose();
		_taaShader = null;
		_compositeShader?.Dispose();
		_compositeShader = null;
		_blurShader?.Dispose();
		_blurShader = null;
		bool ok = true;
		_genShader = LoadProgram("ssr", ref ok);
		_taaShader = LoadProgram("ssrtaa", ref ok);
		_blurShader = LoadProgram("ssrblur", ref ok);
		_compositeShader = LoadProgram("ssrcomposite", ref ok);
		ok &= _env.ReloadShader();
		_historyValid = false;
		return ok;
	}

	private ShaderProgram? LoadProgram(string name, ref bool ok)
	{
		ShaderProgram shaderProgram = (ShaderProgram)_capi.Shader.NewShaderProgram();
		shaderProgram.AssetDomain = "sheydermod";
		_capi.Shader.RegisterFileShaderProgram(name, shaderProgram);
		if (!shaderProgram.Compile())
		{
			_capi.Logger.Error("[SheyderMod] Water SSR shader '" + name + "' failed to compile.");
			ok = false;
			return null;
		}
		return shaderProgram;
	}

	private void DisposeFramebuffer()
	{
		if (_ssrFb != null)
		{
			try
			{
				_platform?.DisposeFrameBuffer(_ssrFb);
			}
			catch
			{
			}
			_ssrFb = null;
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
		if (_histFbA != null)
		{
			try
			{
				_platform?.DisposeFrameBuffer(_histFbA);
			}
			catch
			{
			}
			_histFbA = null;
		}
		if (_histFbB != null)
		{
			try
			{
				_platform?.DisposeFrameBuffer(_histFbB);
			}
			catch
			{
			}
			_histFbB = null;
		}
		_ssrTexId = 0;
		_blurTexId = 0;
		_histTexA = 0;
		_histTexB = 0;
		_ssrW = 0;
		_ssrH = 0;
		_historyValid = false;
	}

	public void Dispose()
	{
		_capi.Event.ReloadShader -= ReloadShaders;
		_genShader?.Dispose();
		_genShader = null;
		_taaShader?.Dispose();
		_taaShader = null;
		_compositeShader?.Dispose();
		_compositeShader = null;
		_blurShader?.Dispose();
		_blurShader = null;
		_env.Dispose();
		DisposeFramebuffer();
		if (_waterQuery != 0)
		{
			GL.DeleteQuery(_waterQuery);
			_waterQuery = 0;
		}
		_waterQueryPending = false;
		GC.SuppressFinalize(this);
	}
}
