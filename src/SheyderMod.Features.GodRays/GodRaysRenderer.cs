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

namespace SheyderMod.Features.GodRays;

public sealed class GodRaysRenderer : IModFeature, IDisposable, IUniformSource, IPostEffect
{
	private readonly ICoreClientAPI _capi;

	private readonly Func<ConfigLoader> _getConfig;

	private readonly ModContext _ctx;

	private readonly PostStep[] _steps;

	private const int PostOrder = 250;

	private const string ShaderName = "godrays_pass";

	private const string BlurShaderName = "godrays_blur";

	private const float OffscreenFadeUV = 0.1f;

	private const float VanillaDecay = 0.9985f;

	private const int VanillaMaxSamples = 180;

	private const float VanillaWeightDiv = 34.5f;

	private const float VanillaShortStepDiv = 200f;

	private const float VanillaLongStepDiv = 64f;

	private const float VanillaSunClampNdc = 10f;

	private bool _active;

	private float _envelope;

	private float _p00 = 1f;

	private float _p11 = 1f;

	private bool _renderGodRaysGone;

	private AccessTools.FieldRef<ClientPlatformWindows, bool>? _renderGodRaysRef;

	private ClientPlatformWindows? _platform;

	private MeshRef? _screenQuad;

	private FrameBufferRef? _fbA;

	private FrameBufferRef? _fbB;

	private int _fbW;

	private int _fbH;

	private readonly Vec2f _sunUV = new Vec2f();

	private readonly Vec3f _sunView = new Vec3f();

	private readonly Vec2f _invProj = new Vec2f();

	private readonly Vec3f _hazeStep = new Vec3f();

	private readonly Vec2f _blurDir = new Vec2f();

	private static readonly EnumShaderProgram[] NoTargets = Array.Empty<EnumShaderProgram>();

	public string Id => "godrays";

	public GuiInterface? Page => null;

	public IReadOnlyList<PostStep> Steps => _steps;

	public EnumShaderProgram[] Targets => NoTargets;

	public GodRaysRenderer(ICoreClientAPI api, Func<ConfigLoader> getConfig, ModContext ctx)
	{
		_capi = api;
		_getConfig = getConfig;
		_ctx = ctx;
		_steps = new PostStep[2]
		{
			new PostStep(PostSlot.Postprocessing, 250, SuppressVanillaGodRays),
			new PostStep(PostSlot.FinalComposition, 250, RenderGodRays)
		};
	}

	public bool IsEnabled(ConfigLoader c)
	{
		return c.GodRays.Enabled;
	}

	public void Register(ModContext ctx)
	{
		ctx.Post.Register(this, Id);
		ctx.Shaders.Preload("godrays_pass");
		ctx.Shaders.Preload("godrays_blur");
	}

	public void Dispose()
	{
		DisposeFramebuffers();
	}

	public void WriteStatic(IShaderProgram prog, EnumShaderProgram which, Provider frame)
	{
	}

	public void WritePerFrame(IShaderProgram prog, EnumShaderProgram which, Provider frame, float envelope)
	{
	}

	public void PrepareFrame(float dt, Provider frame, float envelope)
	{
		_active = (_getConfig().GodRays.Enabled || envelope > 0f) && ClientSettings.GodRayQuality > 0;
		_envelope = GameMath.Clamp(envelope, 0f, 1f);
		float[] currentProjectionMatrix = _capi.Render.CurrentProjectionMatrix;
		if (currentProjectionMatrix != null && currentProjectionMatrix.Length >= 16 && currentProjectionMatrix[0] != 0f && currentProjectionMatrix[5] != 0f)
		{
			_p00 = currentProjectionMatrix[0];
			_p11 = currentProjectionMatrix[5];
		}
	}

	private bool ShadersReady()
	{
		if (_ctx.Shaders.IsReady("godrays_pass"))
		{
			return _ctx.Shaders.IsReady("godrays_blur");
		}
		return false;
	}

	private static float SmoothStep(float edge0, float edge1, float x)
	{
		float num = GameMath.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
		return num * num * (3f - 2f * num);
	}

	private void SuppressVanillaGodRays(RenderScope scope)
	{
		if (!_active || _renderGodRaysGone)
		{
			return;
		}
		ClientPlatformWindows platform = scope.Platform;
		if (platform == null || !ShadersReady())
		{
			return;
		}
		try
		{
			if (_renderGodRaysRef == null)
			{
				_renderGodRaysRef = AccessTools.FieldRefAccess<ClientPlatformWindows, bool>("RenderGodRays");
			}
			_renderGodRaysRef(platform) = false;
		}
		catch
		{
			_renderGodRaysGone = true;
		}
	}

	private void RenderGodRays(RenderScope scope)
	{
		if (!_active || _renderGodRaysGone || !ShadersReady())
		{
			return;
		}
		IShaderProgram shaderProgram = _ctx.Shaders.Get("godrays_pass");
		IShaderProgram shaderProgram2 = _ctx.Shaders.Get("godrays_blur");
		if (_platform == null)
		{
			_platform = _capi.GetClientPlatformWindows();
		}
		if (_platform == null)
		{
			GiveUp("no platform");
			return;
		}
		if (_screenQuad == null)
		{
			_screenQuad = _platform.GetScreenQuad();
		}
		if (_screenQuad == null)
		{
			GiveUp("no screen quad");
			return;
		}
		List<FrameBufferRef> frameBuffers = _capi.Render.FrameBuffers;
		int num = 0;
		int num2 = 7;
		if (frameBuffers == null || num >= frameBuffers.Count || num2 >= frameBuffers.Count)
		{
			GiveUp("engine framebuffers missing");
			return;
		}
		FrameBufferRef frameBufferRef = frameBuffers[num];
		FrameBufferRef frameBufferRef2 = frameBuffers[num2];
		if (frameBufferRef?.ColorTextureIds == null || frameBufferRef.ColorTextureIds.Length < 2 || frameBufferRef2 == null)
		{
			GiveUp("engine framebuffers missing");
			return;
		}
		int num3 = frameBufferRef.ColorTextureIds[0];
		int num4 = frameBufferRef.ColorTextureIds[1];
		int depthTextureId = frameBufferRef.DepthTextureId;
		if (num3 <= 0 || num4 <= 0 || depthTextureId <= 0)
		{
			GiveUp("scene / glow / depth texture missing");
			return;
		}
		float[] cameraMatrixOriginf = _capi.Render.CameraMatrixOriginf;
		if (cameraMatrixOriginf == null || cameraMatrixOriginf.Length < 16)
		{
			GiveUp("camera matrix missing");
			return;
		}
		float num5 = Math.Max(0f, _getConfig().GodRays.Blur);
		bool flag = num5 > 0f;
		if (flag && !EnsureFramebuffers(frameBufferRef2.Width, frameBufferRef2.Height))
		{
			GiveUp("own framebuffers failed");
			return;
		}
		bool flag2 = GL.IsEnabled(EnableCap.Blend);
		bool flag3 = GL.IsEnabled(EnableCap.DepthTest);
		int integer = GL.GetInteger(GetPName.ActiveTexture);
		try
		{
			GL.Disable(EnableCap.Blend);
			GL.Disable(EnableCap.DepthTest);
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, flag ? _fbA.FboId : frameBufferRef2.FboId);
			GL.Viewport(0, 0, frameBufferRef2.Width, frameBufferRef2.Height);
			shaderProgram.Use();
			try
			{
				shaderProgram.BindTexture2D("scene", num3, 0);
				shaderProgram.BindTexture2D("glowTex", num4, 1);
				shaderProgram.BindTexture2D("depthTex", depthTextureId, 2);
				WritePassUniforms(shaderProgram, cameraMatrixOriginf, frameBufferRef);
				_platform.RenderFullscreenTriangle(_screenQuad);
			}
			finally
			{
				shaderProgram.Stop();
			}
			if (flag)
			{
				shaderProgram2.Use();
				try
				{
					shaderProgram2.Uniform("gr_blurScale", num5);
					BlurPass(shaderProgram2, _fbA.ColorTextureIds[0], _fbB.FboId, frameBufferRef2.Width, frameBufferRef2.Height, 1f / (float)frameBufferRef2.Width, 0f);
					BlurPass(shaderProgram2, _fbB.ColorTextureIds[0], frameBufferRef2.FboId, frameBufferRef2.Width, frameBufferRef2.Height, 0f, 1f / (float)frameBufferRef2.Height);
					return;
				}
				finally
				{
					shaderProgram2.Stop();
				}
			}
		}
		catch (Exception ex)
		{
			try
			{
				GL.BindFramebuffer(FramebufferTarget.Framebuffer, frameBufferRef2.FboId);
				GL.ClearColor(0f, 0f, 0f, 1f);
				GL.Clear(ClearBufferMask.ColorBufferBit);
			}
			catch
			{
			}
			GiveUp("pass failed: " + ex.Message);
		}
		finally
		{
			_platform.LoadFrameBuffer(EnumFrameBuffer.Primary);
			if (flag2)
			{
				GL.Enable(EnableCap.Blend);
			}
			else
			{
				GL.Disable(EnableCap.Blend);
			}
			if (flag3)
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

	private void WritePassUniforms(IShaderProgram prog, float[] view, FrameBufferRef primary)
	{
		GodRaysConfig godRays = _getConfig().GodRays;
		DefaultShaderUniforms shaderUniforms = _capi.Render.ShaderUniforms;
		int num = Math.Clamp(godRays.Samples, 1, 32);
		float num2 = GameMath.Clamp(godRays.LightSize, 0f, 1f);
		Vec3f sunPosition3D = shaderUniforms.SunPosition3D;
		float num3 = view[0] * sunPosition3D.X + view[4] * sunPosition3D.Y + view[8] * sunPosition3D.Z;
		float num4 = view[1] * sunPosition3D.X + view[5] * sunPosition3D.Y + view[9] * sunPosition3D.Z;
		float num5 = view[2] * sunPosition3D.X + view[6] * sunPosition3D.Y + view[10] * sunPosition3D.Z;
		float num6 = MathF.Sqrt(num3 * num3 + num4 * num4 + num5 * num5);
		if (num6 > 1E-06f)
		{
			num3 /= num6;
			num4 /= num6;
			num5 /= num6;
		}
		_sunView.Set(num3, num4, num5);
		float num7 = 0f - num5;
		if (Math.Abs(num7) < 0.0001f)
		{
			num7 = ((num7 < 0f) ? (-0.0001f) : 0.0001f);
		}
		_sunUV.X = GameMath.Clamp(num3 * _p00 / num7, -10f, 10f) * 0.5f + 0.5f;
		_sunUV.Y = GameMath.Clamp(num4 * _p11 / num7, -10f, 10f) * 0.5f + 0.5f;
		_invProj.X = 1f / _p00;
		_invProj.Y = 1f / _p11;
		float num8 = 0f - num5;
		float x = Math.Max(Math.Max(0f - _sunUV.X, _sunUV.X - 1f), Math.Max(0f - _sunUV.Y, _sunUV.Y - 1f));
		float num9 = ((num8 > 0f) ? (1f - SmoothStep(0f, 0.1f, x)) : 0f);
		float num10 = ((num2 > 0f) ? (num8 * num8 * num9 * SmoothStep(-0.02f, 0.08f, sunPosition3D.Y) * GameMath.Clamp(_ctx.Frame.SunVisibility, 0f, 1f) * _envelope) : 0f);
		float num11 = Math.Max(1f, (float)(1 - shaderUniforms.Dusk) * 2f * (1f - 6f * Math.Abs(sunPosition3D.Y - 0.1f)));
		float num12 = GameMath.Clamp((num8 + 1f) / 3f * num11, 0f, 0.8f);
		int num13 = (int)(180f * Math.Min(1f, num12 * 1.2f));
		float num14 = (float)num13 / (float)num;
		float value = ((num13 > 0) ? (num12 / 34.5f * num14 * Math.Max(0f, godRays.BlueTint) * _envelope) : 0f);
		_hazeStep.Set(num12 / 200f, num12 / 64f, (num13 > 0) ? (0.5f / (float)num13) : 0f);
		float num15 = Math.Max(0.0001f, num2 * (float)Math.PI * 0.5f);
		prog.Uniform("gr_sunUV", _sunUV);
		prog.Uniform("gr_sunView", _sunView);
		prog.Uniform("gr_invProj", _invProj);
		prog.Uniform("gr_cosMax", MathF.Cos(num15));
		prog.Uniform("gr_invAngle", 1f / num15);
		prog.Uniform("gr_samples", num);
		prog.Uniform("gr_rayNorm", Math.Max(0f, godRays.Exposure) * num10 / (float)(num * num));
		prog.Uniform("gr_aspect", (float)primary.Width / (float)Math.Max(1, primary.Height));
		prog.Uniform("gr_invRadius", 1f / Math.Max(0.05f, godRays.Radius));
		prog.Uniform("gr_skyGlow", Math.Max(0f, godRays.SkyGlow) * _envelope);
		prog.Uniform("gr_hazeScale", value);
		prog.Uniform("gr_hazeDecay", MathF.Pow(0.9985f, num14));
		prog.Uniform("gr_hazeKStep", num14);
		prog.Uniform("gr_hazeStep", _hazeStep);
		prog.Uniform("gr_marchSign", (num8 >= 0f) ? 1f : (-1f));
	}

	private void BlurPass(IShaderProgram blurProg, int srcTex, int dstFbo, int w, int h, float dirX, float dirY)
	{
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, dstFbo);
		GL.Viewport(0, 0, w, h);
		blurProg.BindTexture2D("srcTex", srcTex, 0);
		_blurDir.X = dirX;
		_blurDir.Y = dirY;
		blurProg.Uniform("gr_blurDir", _blurDir);
		_platform.RenderFullscreenTriangle(_screenQuad);
	}

	private bool EnsureFramebuffers(int w, int h)
	{
		if (w <= 1 || h <= 1)
		{
			return false;
		}
		if (_fbA != null && _fbW == w && _fbH == h)
		{
			return true;
		}
		DisposeFramebuffers();
		_fbA = CreateFb(w, h);
		_fbB = CreateFb(w, h);
		_platform?.LoadFrameBuffer(EnumFrameBuffer.Primary);
		GL.BindTexture(TextureTarget.Texture2D, 0);
		if (_fbA == null || _fbB == null)
		{
			DisposeFramebuffers();
			return false;
		}
		_fbW = w;
		_fbH = h;
		return true;
	}

	private FrameBufferRef? CreateFb(int w, int h)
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
			_capi.Logger.Error($"[SheyderMod] GodRays FBO incomplete: {framebufferErrorCode}");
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
		if (_fbA != null)
		{
			try
			{
				_platform?.DisposeFrameBuffer(_fbA);
			}
			catch
			{
			}
			_fbA = null;
		}
		if (_fbB != null)
		{
			try
			{
				_platform?.DisposeFrameBuffer(_fbB);
			}
			catch
			{
			}
			_fbB = null;
		}
		_fbW = 0;
		_fbH = 0;
	}

	private void GiveUp(string reason)
	{
		if (!_renderGodRaysGone)
		{
			_renderGodRaysGone = true;
			_capi.Logger.Error("[SheyderMod] GodRays disabled, vanilla god rays restored: " + reason);
		}
	}
}
