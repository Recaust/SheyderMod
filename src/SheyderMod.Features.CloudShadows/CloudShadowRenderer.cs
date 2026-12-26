using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Core;
using SheyderMod.Core.Utils;
using SheyderMod.Features.SunShadows;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.CloudShadows;

public sealed class CloudShadowRenderer : IModFeature, IDisposable, IRenderPass
{
	internal const string MapShaderName = "cloudshadowmap";

	private const string BufferKey = "cloudshadow";

	private const int MaxMapSize = 512;

	private const int MaxTexelsPerTile = 20;

	private const int SizeStep = 32;

	private const double ReceiverMargin = 64.0;

	private const double ReceiverHeightSpread = 64.0;

	private const double MaxCoveredSlope = 4.0;

	private const float MinShadowIntensity = 0.01f;

	private const double MinLightY = 0.05;

	private const float HeightMargin = 0.25f;

	private const double SlabFadeBlocks = 24.0;

	private readonly ICoreClientAPI _capi;

	private readonly Func<ConfigLoader> _getConfig;

	private ModContext? _ctx;

	private MeshRef? _screenQuad;

	private readonly GlStateGuard _guard = new GlStateGuard();

	private readonly RenderStep[] _steps;

	private bool _active;

	private bool _liquidOn;

	private bool _liquidFailed;

	private int _mapTexture;

	private double _mapCornerX;

	private double _mapCornerZ;

	private double _mapSpan;

	private double _deckY;

	private double _slabBottom;

	private readonly Vec2f _shear = new Vec2f();

	private readonly Vec2f _origin = new Vec2f();

	private readonly Vec2f _offset = new Vec2f();

	private readonly Vec2f _heightFade = new Vec2f();

	private bool _failed;

	private string _status = "";

	private (int Size, int TexelsPerTile) _onReported;

	public string Id => "cloudshadows";

	public GuiInterface? Page => null;

	public IReadOnlyList<RenderStep> Steps => _steps;

	internal bool Active
	{
		get
		{
			if (_active)
			{
				return Wanted(_getConfig());
			}
			return false;
		}
	}

	public CloudShadowRenderer(ICoreClientAPI api, Func<ConfigLoader> getConfig)
	{
		_capi = api;
		_getConfig = getConfig;
		_steps = new RenderStep[2]
		{
			new RenderStep(EnumRenderStage.Before, 0.02, (float dt, RenderScope scope) =>
			{
				Render(scope);
			}),
			new RenderStep(EnumRenderStage.OIT, 0.365, (float dt, RenderScope _) =>
			{
				FeedLiquid();
			})
		};
	}

	public bool IsEnabled(ConfigLoader c)
	{
		return true;
	}

	private static bool Wanted(ConfigLoader c)
	{
		if (c.CloudShadows.Enabled)
		{
			return c.Deferred.Usable;
		}
		return false;
	}

	public void Register(ModContext ctx)
	{
		_ctx = ctx;
		ctx.Shaders.Preload("cloudshadowmap");
	}

	public void OnConfigChanged(ConfigLoader c)
	{
		if (!Wanted(c))
		{
			_active = false;
			_ctx?.Buffers.Release("cloudshadow");
		}
	}

	public void Dispose()
	{
		_ctx?.Buffers.Release("cloudshadow");
	}

	private void Render(RenderScope scope)
	{
		_active = false;
		try
		{
			_active = BuildMap(scope);
			_failed = false;
		}
		catch (Exception ex)
		{
			if (!_failed)
			{
				_capi.Logger.Error("[SheyderMod] Cloud shadows failed: " + ex.Message);
			}
			_failed = true;
		}
	}

	private bool BuildMap(RenderScope scope)
	{
		if (!Wanted(scope.Config))
		{
			return Report("off");
		}
		if (ShaderProgramBase.shadowmapQuality <= 0 || ClientSettings.SSAOQuality <= 0)
		{
			return Report("off (needs shadows and Deferred Lighting with engine SSAO on)");
		}
		Provider frame = scope.Frame;
		if (frame.DropShadowIntensity <= 0.01f)
		{
			return Report("idle (no direct light)");
		}
		if (!(_capi.World is ClientMain { EntityPlayer: var entityPlayer } clientMain) || entityPlayer?.CameraPos == null)
		{
			return Report("waiting for the world");
		}
		if (!frame.TryGetCloudMap(out var state))
		{
			return Report("off (no cloud map: the cloud renderer is not 'volumetric')");
		}
		if (!state.AnyCloud)
		{
			return Report("idle (no clouds)");
		}
		if (!SunShadowRenderer.LightDirection(clientMain, out var x, out var y, out var z) || y < 0.05)
		{
			return Report("idle (light at the horizon)");
		}
		if (!(scope.Shaders.Get("cloudshadowmap") is ShaderProgram shaderProgram))
		{
			return Report("off (shader failed to compile)");
		}
		ClientPlatformWindows platform = scope.Platform;
		if (platform == null)
		{
			return Report("waiting for the platform");
		}
		if (_screenQuad == null)
		{
			_screenQuad = platform.GetScreenQuad();
		}
		if (_screenQuad == null)
		{
			return Report("waiting for the platform");
		}
		int tileSize = state.TileSize;
		double num = x / y;
		double num2 = z / y;
		double num3 = Math.Min(Math.Sqrt(num * num + num2 * num2), 4.0);
		double num4 = (double)ClientSettings.ViewDistance + 64.0;
		double num5 = num4 + 256.0;
		int num6 = Math.Clamp((int)Math.Floor(512.0 * (double)tileSize / (2.0 * num5)), 1, 20);
		int num7 = (int)Math.Ceiling(2.0 * (num4 + num3 * 64.0) * (double)num6 / (double)tileSize);
		num7 = Math.Clamp((num7 + 32 - 1) / 32 * 32, 32, 512);
		FrameBufferRef orCreate = scope.Buffers.GetOrCreate("cloudshadow", num7, num7, linear: true, PixelInternalFormat.R16f);
		if (orCreate == null)
		{
			return Report("off (no map target)");
		}
		Vec3d cameraPos = clientMain.EntityPlayer.CameraPos;
		double num8 = (cameraPos.X + num * (state.DeckY - cameraPos.Y) - state.GridOriginX) / (double)tileSize;
		double num9 = (cameraPos.Z + num2 * (state.DeckY - cameraPos.Y) - state.GridOriginZ) / (double)tileSize;
		double num10 = (Math.Floor(num8 * (double)num6) - (double)(num7 / 2)) / (double)num6;
		double num11 = (Math.Floor(num9 * (double)num6) - (double)(num7 / 2)) / (double)num6;
		double num12 = (double)num7 / (double)num6;
		float num13 = state.LoMin - 0.25f;
		float value = state.HiMax + 0.25f;
		_guard.Capture();
		try
		{
			GL.BindFramebuffer(FramebufferTarget.Framebuffer, orCreate.FboId);
			GL.Viewport(0, 0, num7, num7);
			GL.Disable(EnableCap.Blend);
			GL.Disable(EnableCap.DepthTest);
			GL.Disable(EnableCap.ScissorTest);
			shaderProgram.Use();
			try
			{
				shaderProgram.BindTexture2D("cs_cloudMap", state.TextureId);
				_origin.X = (float)num10;
				_origin.Y = (float)num11;
				shaderProgram.Uniform("cs_origin", _origin);
				shaderProgram.Uniform("cs_span", (float)num12);
				_shear.X = (float)num;
				_shear.Y = (float)num2;
				shaderProgram.Uniform("cs_shear", _shear);
				shaderProgram.Uniform("cs_invLy", (float)(1.0 / y));
				shaderProgram.Uniform("cs_yMin", num13);
				shaderProgram.Uniform("cs_yMax", value);
				platform.RenderFullscreenTriangle(_screenQuad);
				shaderProgram.BindTexture2D("cs_cloudMap", 0);
			}
			finally
			{
				shaderProgram.Stop();
			}
		}
		finally
		{
			_guard.Release();
		}
		_mapTexture = orCreate.ColorTextureIds[0];
		_mapCornerX = state.GridOriginX + num10 * (double)tileSize;
		_mapCornerZ = state.GridOriginZ + num11 * (double)tileSize;
		_mapSpan = num12 * (double)tileSize;
		_deckY = state.DeckY;
		_slabBottom = state.DeckY + (double)num13 * (double)tileSize;
		ReportOn(num7, num6);
		return true;
	}

	internal void PushRelightUniforms(ShaderProgramBase s)
	{
		bool active = Active;
		s.Uniform("cs_debug", (active && _getConfig().CloudShadows.Debug) ? 1 : 0);
		PushReceiverUniforms(s, active);
	}

	private void FeedLiquid()
	{
		bool active = Active;
		if ((!active && !_liquidOn) || !(_capi.Render.GetEngineShader(EnumShaderProgram.Chunkliquid) is ShaderProgramBase shaderProgramBase) || !shaderProgramBase.HasUniform("cs_on"))
		{
			return;
		}
		int integer = GL.GetInteger(GetPName.ActiveTexture);
		try
		{
			shaderProgramBase.Use();
			try
			{
				PushReceiverUniforms(shaderProgramBase, active);
				_liquidOn = active;
			}
			finally
			{
				shaderProgramBase.Stop();
			}
			_liquidFailed = false;
		}
		catch (Exception ex)
		{
			if (!_liquidFailed)
			{
				_capi.Logger.Error("[SheyderMod] Cloud shadows on water failed: " + ex.Message);
			}
			_liquidFailed = true;
		}
		finally
		{
			GL.ActiveTexture((TextureUnit)integer);
		}
	}

	private void PushReceiverUniforms(ShaderProgramBase s, bool on)
	{
		s.Uniform("cs_on", on ? 1 : 0);
		s.Uniform("cs_strength", on ? Math.Clamp(_getConfig().CloudShadows.Strength, 0f, 1f) : 0f);
		if (on)
		{
			Vec3d cameraPos = _capi.World.Player.Entity.CameraPos;
			s.BindTexture2D("cs_map", _mapTexture);
			s.Uniform("cs_shear", _shear);
			s.Uniform("cs_deckRel", (float)(_deckY - cameraPos.Y));
			s.Uniform("cs_scale", (float)(1.0 / _mapSpan));
			_offset.X = (float)((cameraPos.X - _mapCornerX) / _mapSpan);
			_offset.Y = (float)((cameraPos.Z - _mapCornerZ) / _mapSpan);
			s.Uniform("cs_offset", _offset);
			_heightFade.X = (float)(_slabBottom - 24.0 - cameraPos.Y);
			_heightFade.Y = (float)(_slabBottom - cameraPos.Y);
			s.Uniform("cs_heightFade", _heightFade);
		}
	}

	private bool Report(string status)
	{
		_onReported = default;
		if (status != _status)
		{
			_status = status;
			if (SheyderModSystem.Debug)
			{
				_capi.Logger.Notification("[SheyderMod] Cloud shadows: " + status);
			}
		}
		return false;
	}

	private void ReportOn(int size, int texelsPerTile)
	{
		(int, int) onReported = _onReported;
		if (onReported.Item1 != size || onReported.Item2 != texelsPerTile)
		{
			Report($"on (map {size}^2, {texelsPerTile} texels per tile)");
			_onReported = (Size: size, TexelsPerTile: texelsPerTile);
		}
	}
}
