using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Core;
using SheyderMod.Core.Utils;
using SheyderMod.Features.CloudShadows;
using SheyderMod.Features.DynamicShadows;
using SheyderMod.Features.SpecularMapping;
using SheyderMod.Features.SunShadows;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.Deferred;

public sealed class DeferredRenderer : IModFeature, IDisposable, IUniformSource, IRenderPass
{
	private readonly ICoreClientAPI _capi;

	private readonly Func<ConfigLoader> _getConfig;

	private const string AssetDomain = "sheydermod";

	private const string ShaderName = "deferredlighting";

	private const string ShadowShaderName = "deferredlightshadow";

	private const string ShadowBlurShaderName = "deferredlightshadowblur";

	private const string SunShadowShaderName = "deferredsunshadow";

	private static readonly EnumShaderProgram[] TerrainPrograms = new EnumShaderProgram[2]
	{
		EnumShaderProgram.Chunkopaque,
		EnumShaderProgram.Chunktopsoil
	};

	private ShaderProgram? _relightShader;

	private ShaderProgram? _shadowShader;

	private ShaderProgram? _shadowBlurShader;

	private ShaderProgram? _sunShadowShader;

	private ClientPlatformWindows? _platform;

	private MeshRef? _screenQuad;

	private FrameBufferRef? _gbuffer;

	private int _gW;

	private int _gH;

	private int _aliasedNormal;

	private int _aliasedDepth;

	private bool _loggedFormats;

	private FrameBufferRef? _halfBuffer;

	private int _hW;

	private int _hH;

	private FrameBufferRef? _halfBufferTmp;

	private readonly FrameBufferRef?[] _sunHistFb = new FrameBufferRef[2];

	private readonly int[] _sunHistTex = new int[2];

	private int _sunHistWrite;

	private int _sunFactorTex;

	private bool _sunHistValid;

	private readonly float[] _sunViewProj = Mat4f.Create();

	private readonly float[] _sunPrevViewProj = Mat4f.Create();

	private readonly Vec3d _sunPrevCam = new Vec3d();

	private readonly Vec3f _sunCamDelta = new Vec3f();

	private readonly Vec2f _shadowDir = new Vec2f();

	private readonly Vec2f _shadowTexel = new Vec2f();

	private int _mode;

	private int _debugBaked;

	private bool _boundThisFrame;

	private bool _deferredCompiled;

	private bool _deferredFailed;

	private bool _reloadPending;

	private readonly float[] _invProjection = Mat4f.Create();

	private readonly float[] _invModelView = Mat4f.Create();

	private readonly FeatureHost _host;

	private readonly SpecularFeature _specular;

	private readonly DynamicShadowRenderer _dynamicShadows;

	private readonly SunShadowRenderer _sunShadows;

	private readonly CloudShadowRenderer _cloudShadows;

	private readonly RenderStep[] _steps;

	private ShaderProgram? _outsideProgram;

	private int _outsideLoc = -1;

	private bool _sunFactorFailed;

	private static readonly DrawBuffersEnum[] DrawBuffers4 = new DrawBuffersEnum[4]
	{
		DrawBuffersEnum.ColorAttachment0,
		DrawBuffersEnum.ColorAttachment1,
		DrawBuffersEnum.ColorAttachment2,
		DrawBuffersEnum.ColorAttachment3
	};

	private static readonly DrawBuffersEnum[] DrawBuffersRelight = new DrawBuffersEnum[4]
	{
		DrawBuffersEnum.ColorAttachment0,
		DrawBuffersEnum.ColorAttachment1,
		DrawBuffersEnum.None,
		DrawBuffersEnum.ColorAttachment3
	};

	private static readonly float[] ClearZero = new float[4];

	private static readonly DrawBuffersEnum[] DrawBuffers1 = new DrawBuffersEnum[1] { DrawBuffersEnum.ColorAttachment0 };

	private static readonly DrawBuffersEnum[] DrawBuffers2 = new DrawBuffersEnum[2]
	{
		DrawBuffersEnum.ColorAttachment0,
		DrawBuffersEnum.ColorAttachment1
	};

	private static readonly DrawBuffersEnum[] DrawBuffersSecondOnly = new DrawBuffersEnum[2]
	{
		DrawBuffersEnum.None,
		DrawBuffersEnum.ColorAttachment1
	};

	public string Id => "deferred";

	public GuiInterface? Page => null;

	public EnumShaderProgram[] Targets => TerrainPrograms;

	private bool HasSunHistory
	{
		get
		{
			if (_sunHistFb[0] != null)
			{
				return _sunHistFb[1] != null;
			}
			return false;
		}
	}

	public IReadOnlyList<RenderStep> Steps => _steps;

	private static bool SsaoOn => ClientSettings.SSAOQuality > 0;

	private bool HasLampSpecTarget
	{
		get
		{
			FrameBufferRef halfBuffer = _halfBuffer;
			if (halfBuffer != null)
			{
				int[] colorTextureIds = halfBuffer.ColorTextureIds;
				if (colorTextureIds != null)
				{
					return colorTextureIds.Length > 1;
				}
			}
			return false;
		}
	}

	public bool IsEnabled(ConfigLoader c)
	{
		return true;
	}

	public void Register(ModContext ctx)
	{
	}

	public void WriteStatic(IShaderProgram prog, EnumShaderProgram which, Provider frame)
	{
	}

	public DeferredRenderer(ICoreClientAPI api, Func<ConfigLoader> getConfig, FeatureHost host, SpecularFeature specular, DynamicShadowRenderer dynamicShadows, SunShadowRenderer sunShadows, CloudShadowRenderer cloudShadows)
	{
		_capi = api;
		_getConfig = getConfig;
		_host = host;
		_specular = specular;
		_dynamicShadows = dynamicShadows;
		_sunShadows = sunShadows;
		_cloudShadows = cloudShadows;
		_steps = new RenderStep[2]
		{
			new RenderStep(EnumRenderStage.Opaque, 0.0, (float dt, RenderScope _) =>
			{
				OnPrepare();
			}),
			new RenderStep(EnumRenderStage.Opaque, 1.0, (float dt, RenderScope _) =>
			{
				OnRelight();
			})
		};
		_capi.Event.ReloadShader += ReloadShaders;
		DeferredShaderPatch.InjectDefine = getConfig().Deferred.Usable && SsaoOn;
	}

	public void PrepareFrame(float deltaTime, Provider frame, float envelope)
	{
		DeferredConfig deferred = _getConfig().Deferred;
		if (!deferred.Enabled)
		{
			_deferredFailed = false;
		}
		bool flag = deferred.Usable && SsaoOn && !_deferredFailed;
		if (flag != DeferredShaderPatch.InjectDefine && !_reloadPending)
		{
			DeferredShaderPatch.InjectDefine = flag;
			_reloadPending = true;
			_capi.Event.EnqueueMainThreadTask(() =>
			{
				try
				{
					_capi.Shader.ReloadShaders();
				}
				catch (Exception ex)
				{
					_capi.Logger.Error("[SheyderMod] Deferred shader reload failed: " + ex.Message);
				}
				finally
				{
					_reloadPending = false;
				}
			}, "sheyder-deferred-reload");
		}
		bool flag2 = _deferredCompiled && SsaoOn && _relightShader != null;
		_mode = ((flag2 && EnsureGBuffer()) ? 1 : 0);
		if (_deferredCompiled && _mode == 0 && SsaoOn && !_deferredFailed)
		{
			_capi.Logger.Error("[SheyderMod] Deferred lighting cannot run (relight/G-buffer unavailable); reverting to vanilla forward.");
			_deferredFailed = true;
		}
		if (!flag2 && _gbuffer != null)
		{
			DisposeGBuffer();
		}
		_debugBaked = (deferred.DebugBakedBlockLight ? 1 : 0);
	}

	public void WritePerFrame(IShaderProgram prog, EnumShaderProgram which, Provider frame, float envelope)
	{
		prog.Uniform("sm_debugBakedBlock", _debugBaked);
	}

	internal void OnPrepare()
	{
		_boundThisFrame = false;
		if (_mode != 1 || _gbuffer == null)
		{
			return;
		}
		try
		{
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, _gbuffer.FboId);
			GL.Viewport(0, 0, _gW, _gH);
			GL.DrawBuffers(4, DrawBuffers4);
			GL.ClearBuffer(ClearBuffer.Color, 0, ClearZero);
			GL.ClearBuffer(ClearBuffer.Color, 1, ClearZero);
			GL.ClearBuffer(ClearBuffer.Color, 3, ClearZero);
			SetOutsideGBuffer(0);
			_boundThisFrame = true;
		}
		catch (Exception ex)
		{
			_capi.Logger.Error("[SheyderMod] Deferred prepare failed: " + ex.Message);
			_platform?.LoadFrameBuffer(EnumFrameBuffer.Primary);
		}
	}

	internal void OnRelight()
	{
		if (!_boundThisFrame)
		{
			return;
		}
		_boundThisFrame = false;
		if (_gbuffer == null || _platform == null || _relightShader == null)
		{
			return;
		}
		if (_screenQuad == null)
		{
			_screenQuad = _platform.GetScreenQuad();
		}
		if (_screenQuad == null)
		{
			_platform.LoadFrameBuffer(EnumFrameBuffer.Primary);
			return;
		}
		DefaultShaderUniforms shaderUniforms = _capi.Render.ShaderUniforms;
		Mat4f.Invert(_invProjection, _capi.Render.CurrentProjectionMatrix);
		Mat4f.Invert(_invModelView, _capi.Render.CameraMatrixOriginf);
		DynamicShadowsConfig dynamicShadows = _getConfig().DynamicShadows;
		bool flag = dynamicShadows.Enabled && _shadowShader != null && _dynamicShadows.ActiveLightCount > 0;
		bool factorActive = _sunShadows.FactorActive;
		bool flag2 = factorActive && _sunShadows.BeyondActive && _sunShadowShader != null;
		bool flag3 = (flag | flag2) && EnsureHalfBuffer();
		if (!flag3)
		{
			flag = (flag2 = false);
		}
		if (flag2 && !HasSunHistory)
		{
			flag2 = false;
		}
		if (!flag && !flag2)
		{
			flag3 = false;
		}
		float num = ((flag && HasLampSpecTarget) ? _specular.LampStrength : 0f);
		bool flag4 = GL.IsEnabled(EnableCap.Blend);
		bool flag5 = GL.IsEnabled(EnableCap.DepthTest);
		int integer = GL.GetInteger(GetPName.ActiveTexture);
		try
		{
			GL.Disable(EnableCap.Blend);
			GL.Disable(EnableCap.DepthTest);
			if (flag3)
			{
				if (flag)
				{
					RenderShadowFactorHalfRes(num);
				}
				if (flag2)
				{
					flag2 = TryRenderSunFactorHalfRes(flag);
				}
				float num2 = ((flag && !dynamicShadows.Debug) ? Math.Clamp(dynamicShadows.ShadowSoftness, 0f, 3.5f) : 0f);
				if (num2 > 0f && _shadowBlurShader != null && _halfBufferTmp != null)
				{
					BlurShadowFactorHalfRes(num2);
				}
			}
			if (!flag2)
			{
				_sunHistValid = false;
			}
			_platform.LoadFrameBuffer(EnumFrameBuffer.Primary);
			GL.DrawBuffers(4, DrawBuffersRelight);
			ShaderProgram relightShader = _relightShader;
			relightShader.Use();
			relightShader.BindTexture2D("gColor", _gbuffer.ColorTextureIds[0]);
			relightShader.BindTexture2D("gGlow", _gbuffer.ColorTextureIds[1]);
			relightShader.BindTexture2D("gPositionIn", _gbuffer.ColorTextureIds[2]);
			relightShader.BindTexture2D("gNormal", _aliasedNormal);
			relightShader.BindTexture2D("gDepth", _aliasedDepth);
			relightShader.UniformMatrix("invProjectionMatrix", _invProjection);
			relightShader.UniformMatrix("invModelViewMatrix", _invModelView);
			relightShader.Uniform("rgbaFog", _capi.Render.FogColor);
			relightShader.Uniform("uDebug", _getConfig().Deferred.Debug ? 1 : 0);
			relightShader.Uniform("uProfileFloor", _getConfig().Deferred.DebugRelightFloor ? 1 : 0);
			relightShader.Uniform("sunPosition", shaderUniforms.SunPosition3D);
			_host.PushUniforms("worldfog", relightShader);
			if (ShaderProgramBase.shadowmapQuality > 0)
			{
				_host.PushUniforms("subsurface", relightShader);
				if (factorActive)
				{
					relightShader.Uniform("tl_ShadowReach", _sunShadows.ShadowReach(flag2));
				}
			}
			_specular.PushDeferredUniforms(relightShader);
			_dynamicShadows.PushRelightUniforms(relightShader);
			if (!flag)
			{
				relightShader.Uniform("dl_count", 0);
			}
			relightShader.Uniform("ss_on", factorActive ? 1 : 0);
			relightShader.Uniform("ss_beyondOn", flag2 ? 1 : 0);
			if (factorActive)
			{
				_sunShadows.PushRelightUniforms(relightShader);
			}
			relightShader.BindTexture2D("dl_shadowTex", flag3 ? _halfBuffer.ColorTextureIds[0] : 0);
			relightShader.BindTexture2D("df_sunTex", flag2 ? _sunFactorTex : 0);
			relightShader.BindTexture2D("dl_specTex", (num > 0f) ? _halfBuffer.ColorTextureIds[1] : 0);
			relightShader.Uniform("dl_lampSpecular", num);
			if (ShaderProgramBase.shadowmapQuality > 0)
			{
				relightShader.Uniform("dl_lightFloor", BlockLightFloor());
			}
			_host.PushUniforms("overexposure", relightShader);
			_host.PushUniforms("shadowcolor", relightShader);
			_cloudShadows.PushRelightUniforms(relightShader);
			int fogSphereQuantity = shaderUniforms.FogSphereQuantity;
			relightShader.Uniform("fogSphereQuantity", fogSphereQuantity);
			if (fogSphereQuantity > 0)
			{
				relightShader.Uniform("fogSpheres", fogSphereQuantity * 8, shaderUniforms.FogSpheres);
			}
			int shadowmapQuality = ShaderProgramBase.shadowmapQuality;
			if (shadowmapQuality > 0)
			{
				relightShader.UniformMatrix("toShadowMapSpaceMatrixFar", shaderUniforms.ToShadowMapSpaceMatrixFar);
				relightShader.Uniform("shadowRangeFar", shaderUniforms.ShadowRangeFar);
				if (shadowmapQuality > 1)
				{
					relightShader.UniformMatrix("toShadowMapSpaceMatrixNear", shaderUniforms.ToShadowMapSpaceMatrixNear);
					relightShader.Uniform("shadowRangeNear", shaderUniforms.ShadowRangeNear);
				}
			}
			_platform.RenderFullscreenTriangle(_screenQuad);
			relightShader.Stop();
			GL.DrawBuffers(4, DrawBuffers4);
		}
		catch (Exception ex)
		{
			_capi.Logger.Error("[SheyderMod] Deferred relight failed: " + ex.Message);
		}
		finally
		{
			_platform.LoadFrameBuffer(EnumFrameBuffer.Primary);
			SetOutsideGBuffer(1);
			if (flag4)
			{
				GL.Enable(EnableCap.Blend);
			}
			else
			{
				GL.Disable(EnableCap.Blend);
			}
			if (flag5)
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
	}

	private void SetOutsideGBuffer(int value)
	{
		ShaderProgram chunkopaque = ShaderPrograms.Chunkopaque;
		if (chunkopaque != null && chunkopaque.ProgramId != 0)
		{
			if (chunkopaque != _outsideProgram)
			{
				_outsideProgram = chunkopaque;
				_outsideLoc = GL.GetUniformLocation(chunkopaque.ProgramId, "sm_outsideGBuffer");
			}
			if (_outsideLoc >= 0)
			{
				GL.UseProgram(chunkopaque.ProgramId);
				GL.Uniform1(_outsideLoc, value);
				GL.UseProgram(ShaderProgramBase.CurrentShaderProgram?.ProgramId ?? 0);
			}
		}
	}

	private void RenderShadowFactorHalfRes(float lampSpecular)
	{
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, _halfBuffer.FboId);
		GL.Viewport(0, 0, _hW, _hH);
		if (HasLampSpecTarget && lampSpecular > 0f)
		{
			GL.DrawBuffers(2, DrawBuffers2);
		}
		else
		{
			GL.DrawBuffers(1, DrawBuffers1);
		}
		ShaderProgram shadowShader = _shadowShader;
		shadowShader.Use();
		shadowShader.BindTexture2D("gNormal", _aliasedNormal);
		shadowShader.BindTexture2D("gDepth", _aliasedDepth);
		shadowShader.BindTexture2D("gPositionIn", _gbuffer.ColorTextureIds[2]);
		shadowShader.UniformMatrix("invProjectionMatrix", _invProjection);
		shadowShader.UniformMatrix("invModelViewMatrix", _invModelView);
		_dynamicShadows.PushFactorUniforms(shadowShader);
		shadowShader.Uniform("dl_lampSpecular", lampSpecular);
		_platform.RenderFullscreenTriangle(_screenQuad);
		shadowShader.Stop();
	}

	private bool TryRenderSunFactorHalfRes(bool historyOnly)
	{
		try
		{
			RenderSunFactorHalfRes(historyOnly);
			_sunFactorFailed = false;
			return true;
		}
		catch (Exception ex)
		{
			if (ShaderProgramBase.CurrentShaderProgram == _sunShadowShader)
			{
				_sunShadowShader?.Stop();
			}
			if (!_sunFactorFailed)
			{
				_capi.Logger.Error("[SheyderMod] Deferred sun-shadow factor pass failed: " + ex.Message);
			}
			_sunFactorFailed = true;
			_sunHistValid = false;
			return false;
		}
	}

	private void RenderSunFactorHalfRes(bool historyOnly)
	{
		bool sunHistValid = _sunHistValid;
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, _sunHistFb[_sunHistWrite].FboId);
		GL.Viewport(0, 0, _hW, _hH);
		if (historyOnly)
		{
			GL.DrawBuffers(2, DrawBuffersSecondOnly);
		}
		else
		{
			GL.DrawBuffers(2, DrawBuffers2);
		}
		Vec3d cameraPos = _capi.World.Player.Entity.CameraPos;
		_sunCamDelta.Set((float)(cameraPos.X - _sunPrevCam.X), (float)(cameraPos.Y - _sunPrevCam.Y), (float)(cameraPos.Z - _sunPrevCam.Z));
		Mat4f.Mul(_sunViewProj, _capi.Render.CurrentProjectionMatrix, _capi.Render.CameraMatrixOriginf);
		ShaderProgram sunShadowShader = _sunShadowShader;
		sunShadowShader.Use();
		sunShadowShader.BindTexture2D("gNormal", _aliasedNormal);
		sunShadowShader.BindTexture2D("gDepth", _aliasedDepth);
		sunShadowShader.BindTexture2D("gPositionIn", _gbuffer.ColorTextureIds[2]);
		sunShadowShader.UniformMatrix("invProjectionMatrix", _invProjection);
		sunShadowShader.UniformMatrix("invModelViewMatrix", _invModelView);
		sunShadowShader.BindTexture2D("ss_history", sunHistValid ? _sunHistTex[1 - _sunHistWrite] : 0);
		sunShadowShader.Uniform("ss_historyOn", sunHistValid ? 1 : 0);
		sunShadowShader.UniformMatrix("ss_prevViewProj", _sunPrevViewProj);
		sunShadowShader.Uniform("ss_camDelta", _sunCamDelta);
		_sunShadows.PushFactorUniforms(sunShadowShader);
		_platform.RenderFullscreenTriangle(_screenQuad);
		sunShadowShader.Stop();
		_sunFactorTex = _sunHistTex[_sunHistWrite];
		Array.Copy(_sunViewProj, _sunPrevViewProj, 16);
		_sunPrevCam.Set(cameraPos.X, cameraPos.Y, cameraPos.Z);
		_sunHistWrite = 1 - _sunHistWrite;
		_sunHistValid = true;
	}

	private float BlockLightFloor()
	{
		float[] array = _capi.GetClient().WorldMap?.BlockLightLevels;
		return Math.Max((array != null && array.Length > 0) ? array[0] : 0.062f, ClientSettings.Minbrightness);
	}

	private void BlurShadowFactorHalfRes(float sigma)
	{
		ShaderProgram shadowBlurShader = _shadowBlurShader;
		shadowBlurShader.Use();
		shadowBlurShader.Uniform("uSigma", sigma);
		shadowBlurShader.Uniform("uRadius", Math.Clamp((int)Math.Ceiling(3f * sigma), 1, 8));
		_shadowTexel.X = 1f / (float)Math.Max(1, _hW);
		_shadowTexel.Y = 1f / (float)Math.Max(1, _hH);
		shadowBlurShader.Uniform("uTexel", _shadowTexel);
		BlurShadowPass(shadowBlurShader, _halfBuffer.ColorTextureIds[0], _halfBufferTmp, 1f, 0f);
		BlurShadowPass(shadowBlurShader, _halfBufferTmp.ColorTextureIds[0], _halfBuffer, 0f, 1f);
		shadowBlurShader.Stop();
	}

	private void BlurShadowPass(IShaderProgram s, int srcTex, FrameBufferRef dst, float dirX, float dirY)
	{
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, dst.FboId);
		GL.Viewport(0, 0, dst.Width, dst.Height);
		GL.DrawBuffers(1, DrawBuffers1);
		s.BindTexture2D("shadowTex", srcTex, 0);
		_shadowDir.X = dirX;
		_shadowDir.Y = dirY;
		s.Uniform("uDir", _shadowDir);
		_platform.RenderFullscreenTriangle(_screenQuad);
	}

	private bool EnsureGBuffer()
	{
		List<FrameBufferRef> frameBuffers = _capi.Render.FrameBuffers;
		int num = 0;
		if (frameBuffers == null || num >= frameBuffers.Count || frameBuffers[num] == null)
		{
			return false;
		}
		FrameBufferRef frameBufferRef = frameBuffers[num];
		if (frameBufferRef.ColorTextureIds == null || frameBufferRef.ColorTextureIds.Length < 4)
		{
			return false;
		}
		int num2 = frameBufferRef.ColorTextureIds[2];
		int depthTextureId = frameBufferRef.DepthTextureId;
		if (num2 <= 0 || depthTextureId <= 0)
		{
			return false;
		}
		if (_gbuffer != null && _gW == frameBufferRef.Width && _gH == frameBufferRef.Height && _aliasedNormal == num2 && _aliasedDepth == depthTextureId)
		{
			return true;
		}
		if (_platform == null)
		{
			_platform = _capi.GetClientPlatformWindows();
		}
		if (_platform == null)
		{
			return false;
		}
		DisposeGBuffer();
		int width = frameBufferRef.Width;
		int height = frameBufferRef.Height;
		if (width <= 0 || height <= 0)
		{
			return false;
		}
		if (SheyderModSystem.Debug && !_loggedFormats)
		{
			LogAttachmentFormats(frameBufferRef);
			_loggedFormats = true;
		}
		FrameBufferRef frameBufferRef2 = new FrameBufferRef();
		frameBufferRef2.FboId = GL.GenFramebuffer();
		frameBufferRef2.Width = width;
		frameBufferRef2.Height = height;
		frameBufferRef2.ColorTextureIds = new int[3]
		{
			GL.GenTexture(),
			GL.GenTexture(),
			GL.GenTexture()
		};
		FrameBufferRef frameBufferRef3 = frameBufferRef2;
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, frameBufferRef3.FboId);
		SetupColorTexture(frameBufferRef3.ColorTextureIds[0], 0, width, height, PixelInternalFormat.Rgba8);
		SetupColorTexture(frameBufferRef3.ColorTextureIds[1], 1, width, height, PixelInternalFormat.Rgba16f);
		SetupColorTexture(frameBufferRef3.ColorTextureIds[2], 3, width, height, PixelInternalFormat.Rgba16f);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment2, TextureTarget.Texture2D, num2, 0);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, TextureTarget.Texture2D, depthTextureId, 0);
		GL.DrawBuffers(4, DrawBuffers4);
		FramebufferErrorCode framebufferErrorCode = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
		_platform.LoadFrameBuffer(EnumFrameBuffer.Primary);
		GL.BindTexture(TextureTarget.Texture2D, 0);
		if (framebufferErrorCode != FramebufferErrorCode.FramebufferComplete)
		{
			_capi.Logger.Error($"[SheyderMod] Deferred G-buffer incomplete: {framebufferErrorCode}");
			DisposeGBuffer();
			return false;
		}
		_gbuffer = frameBufferRef3;
		_gW = width;
		_gH = height;
		_aliasedNormal = num2;
		_aliasedDepth = depthTextureId;
		return true;
	}

	private void LogAttachmentFormats(FrameBufferRef primary)
	{
		try
		{
			int[] colorTextureIds = primary.ColorTextureIds;
			if (SheyderModSystem.Debug)
			{
				_capi.Logger.Notification("[SheyderMod] Deferred Primary formats: color0={0} color1={1} normal2={2} pos3={3} (depth={4})", Fmt(colorTextureIds[0]), Fmt(colorTextureIds[1]), Fmt(colorTextureIds[2]), Fmt(colorTextureIds[3]), (primary.DepthTextureId > 0) ? "tex" : "none");
			}
			GL.BindTexture(TextureTarget.Texture2D, 0);
		}
		catch (Exception ex)
		{
			_capi.Logger.Warning("[SheyderMod] Deferred format probe failed: " + ex.Message);
		}
		static string Fmt(int tex)
		{
			if (tex <= 0)
			{
				return "none";
			}
			GL.BindTexture(TextureTarget.Texture2D, tex);
			GL.GetTexLevelParameter(TextureTarget.Texture2D, 0, GetTextureParameter.TextureComponents, out int @params);
			return @params switch
			{
				32856 => "RGBA8", 
				34842 => "RGBA16F", 
				34843 => "RGB16F", 
				35898 => "R11F_G11F_B10F", 
				32857 => "RGB10_A2", 
				35907 => "SRGB8_ALPHA8", 
				_ => "0x" + @params.ToString("X"), 
			};
		}
	}

	private static void SetupColorTexture(int texId, int attachment, int w, int h, PixelInternalFormat internalFormat)
	{
		GL.BindTexture(TextureTarget.Texture2D, texId);
		GL.TexImage2D(TextureTarget.Texture2D, 0, internalFormat, w, h, 0, PixelFormat.Rgba, PixelType.Float, IntPtr.Zero);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, 9728);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, 9728);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, 33071);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, 33071);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, (FramebufferAttachment)(36064 + attachment), TextureTarget.Texture2D, texId, 0);
	}

	private void DisposeGBuffer()
	{
		if (_gbuffer != null)
		{
			try
			{
				_platform?.DisposeFrameBuffer(_gbuffer);
			}
			catch
			{
			}
			_gbuffer = null;
		}
		_gW = (_gH = 0);
		_aliasedNormal = (_aliasedDepth = 0);
		DisposeHalfBuffer();
	}

	private bool EnsureHalfBuffer()
	{
		int num = Math.Max(1, (_gW + 1) / 2);
		int num2 = Math.Max(1, (_gH + 1) / 2);
		if (_halfBuffer != null && _hW == num && _hH == num2)
		{
			return true;
		}
		if (_platform == null)
		{
			_platform = _capi.GetClientPlatformWindows();
		}
		if (_platform == null)
		{
			return false;
		}
		DisposeHalfBuffer();
		_halfBuffer = CreateHalfFactorTarget(num, num2, withLampSpec: true);
		if (_halfBuffer == null)
		{
			return false;
		}
		_halfBufferTmp = CreateHalfFactorTarget(num, num2, withLampSpec: false);
		CreateSunHistory(num, num2);
		_hW = num;
		_hH = num2;
		return true;
	}

	private void CreateSunHistory(int w, int h)
	{
		_sunHistValid = false;
		_sunHistWrite = 0;
		for (int i = 0; i < 2; i++)
		{
			int num = GL.GenTexture();
			FrameBufferRef frameBufferRef = new FrameBufferRef();
			frameBufferRef.FboId = GL.GenFramebuffer();
			frameBufferRef.Width = w;
			frameBufferRef.Height = h;
			frameBufferRef.ColorTextureIds = new int[1] { num };
			FrameBufferRef frameBufferRef2 = frameBufferRef;
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, frameBufferRef2.FboId);
			GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _halfBuffer.ColorTextureIds[0], 0);
			AttachHalfTexture(num, 1, w, h, PixelInternalFormat.Rg16f, PixelFormat.Rg, TextureMinFilter.Nearest);
			GL.DrawBuffers(2, DrawBuffers2);
			FramebufferErrorCode framebufferErrorCode = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
			_platform.LoadFrameBuffer(EnumFrameBuffer.Primary);
			GL.BindTexture(TextureTarget.Texture2D, 0);
			_sunHistFb[i] = frameBufferRef2;
			_sunHistTex[i] = num;
			if (framebufferErrorCode != FramebufferErrorCode.FramebufferComplete)
			{
				_capi.Logger.Error($"[SheyderMod] Deferred sun-shadow history incomplete: {framebufferErrorCode}");
				DisposeSunHistory();
				break;
			}
		}
	}

	private void DisposeSunHistory()
	{
		for (int i = 0; i < 2; i++)
		{
			if (_sunHistFb[i] != null)
			{
				try
				{
					_platform?.DisposeFrameBuffer(_sunHistFb[i]);
				}
				catch
				{
				}
				_sunHistFb[i] = null;
			}
			_sunHistTex[i] = 0;
		}
		_sunFactorTex = 0;
		_sunHistValid = false;
	}

	private FrameBufferRef? CreateHalfFactorTarget(int w, int h, bool withLampSpec)
	{
		FrameBufferRef frameBufferRef = new FrameBufferRef();
		frameBufferRef.FboId = GL.GenFramebuffer();
		frameBufferRef.Width = w;
		frameBufferRef.Height = h;
		frameBufferRef.ColorTextureIds = ((!withLampSpec) ? new int[1] { GL.GenTexture() } : new int[2]
		{
			GL.GenTexture(),
			GL.GenTexture()
		});
		FrameBufferRef frameBufferRef2 = frameBufferRef;
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, frameBufferRef2.FboId);
		AttachHalfTexture(frameBufferRef2.ColorTextureIds[0], 0, w, h, PixelInternalFormat.Rg16f, PixelFormat.Rg, TextureMinFilter.Nearest);
		if (withLampSpec)
		{
			AttachHalfTexture(frameBufferRef2.ColorTextureIds[1], 1, w, h, PixelInternalFormat.R16f, PixelFormat.Red, TextureMinFilter.Linear);
		}
		GL.DrawBuffers(1, DrawBuffers1);
		FramebufferErrorCode framebufferErrorCode = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
		_platform.LoadFrameBuffer(EnumFrameBuffer.Primary);
		GL.BindTexture(TextureTarget.Texture2D, 0);
		if (framebufferErrorCode != FramebufferErrorCode.FramebufferComplete)
		{
			_capi.Logger.Error($"[SheyderMod] Deferred half-res shadow buffer incomplete: {framebufferErrorCode}");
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

	private static void AttachHalfTexture(int tex, int attachment, int w, int h, PixelInternalFormat internalFormat, PixelFormat format, TextureMinFilter filter)
	{
		GL.BindTexture(TextureTarget.Texture2D, tex);
		GL.TexImage2D(TextureTarget.Texture2D, 0, internalFormat, w, h, 0, format, PixelType.Float, IntPtr.Zero);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)filter);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)filter);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, 33071);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, 33071);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, (FramebufferAttachment)(36064 + attachment), TextureTarget.Texture2D, tex, 0);
	}

	private void DisposeHalfBuffer()
	{
		DisposeSunHistory();
		if (_halfBuffer != null)
		{
			try
			{
				_platform?.DisposeFrameBuffer(_halfBuffer);
			}
			catch
			{
			}
			_halfBuffer = null;
		}
		if (_halfBufferTmp != null)
		{
			try
			{
				_platform?.DisposeFrameBuffer(_halfBufferTmp);
			}
			catch
			{
			}
			_halfBufferTmp = null;
		}
		_hW = (_hH = 0);
	}

	private bool ReloadShaders()
	{
		_relightShader?.Dispose();
		_relightShader = null;
		_shadowShader?.Dispose();
		_shadowShader = null;
		_shadowBlurShader?.Dispose();
		_shadowBlurShader = null;
		_sunShadowShader?.Dispose();
		_sunShadowShader = null;
		_outsideProgram = null;
		_outsideLoc = -1;
		_deferredCompiled = DeferredShaderPatch.InjectDefine && SsaoOn;
		ShaderProgram shaderProgram = (ShaderProgram)_capi.Shader.NewShaderProgram();
		shaderProgram.AssetDomain = "sheydermod";
		_capi.Shader.RegisterFileShaderProgram("deferredlighting", shaderProgram);
		if (!shaderProgram.Compile())
		{
			_capi.Logger.Error("[SheyderMod] Deferred shader 'deferredlighting' failed to compile.");
			if (_deferredCompiled)
			{
				_deferredFailed = true;
			}
			return false;
		}
		_relightShader = shaderProgram;
		ShaderProgram shaderProgram2 = (ShaderProgram)_capi.Shader.NewShaderProgram();
		shaderProgram2.AssetDomain = "sheydermod";
		_capi.Shader.RegisterFileShaderProgram("deferredlightshadow", shaderProgram2);
		if (shaderProgram2.Compile())
		{
			_shadowShader = shaderProgram2;
		}
		else
		{
			_capi.Logger.Error("[SheyderMod] Deferred shadow-factor shader 'deferredlightshadow' failed to compile; using full-res dynamic shadows.");
			shaderProgram2.Dispose();
		}
		ShaderProgram shaderProgram3 = (ShaderProgram)_capi.Shader.NewShaderProgram();
		shaderProgram3.AssetDomain = "sheydermod";
		_capi.Shader.RegisterFileShaderProgram("deferredlightshadowblur", shaderProgram3);
		if (shaderProgram3.Compile())
		{
			_shadowBlurShader = shaderProgram3;
		}
		else
		{
			_capi.Logger.Error("[SheyderMod] Deferred shadow-blur shader 'deferredlightshadowblur' failed to compile; dynamic shadows stay hard-edged.");
			shaderProgram3.Dispose();
		}
		ShaderProgram shaderProgram4 = (ShaderProgram)_capi.Shader.NewShaderProgram();
		shaderProgram4.AssetDomain = "sheydermod";
		_capi.Shader.RegisterFileShaderProgram("deferredsunshadow", shaderProgram4);
		if (shaderProgram4.Compile())
		{
			_sunShadowShader = shaderProgram4;
		}
		else
		{
			_capi.Logger.Error("[SheyderMod] Deferred sun-shadow factor shader 'deferredsunshadow' failed to compile; no distant sun shadows.");
			shaderProgram4.Dispose();
		}
		return true;
	}

	public void Dispose()
	{
		_capi.Event.ReloadShader -= ReloadShaders;
		_relightShader?.Dispose();
		_relightShader = null;
		_shadowShader?.Dispose();
		_shadowShader = null;
		_shadowBlurShader?.Dispose();
		_shadowBlurShader = null;
		_sunShadowShader?.Dispose();
		_sunShadowShader = null;
		DisposeGBuffer();
		DeferredShaderPatch.InjectDefine = false;
	}
}
