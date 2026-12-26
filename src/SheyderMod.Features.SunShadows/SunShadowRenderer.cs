using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Core;
using SheyderMod.Core.Utils;
using SheyderMod.Features.SunShadows.Engine;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.SunShadows;

public sealed class SunShadowRenderer : IModFeature, IDisposable, IRenderPass
{
	private const int MaxConsecutiveFailures = 5;

	private readonly ICoreClientAPI _capi;

	private readonly Func<ConfigLoader> _getConfig;

	private ModContext? _ctx;

	private readonly ShadowTarget _farTarget = new ShadowTarget(EnumFrameBuffer.ShadowmapFar);

	private readonly ShadowTarget _nearTarget = new ShadowTarget(EnumFrameBuffer.ShadowmapNear);

	private readonly EngineTerrainShadowPass _engineTerrain = new EngineTerrainShadowPass();

	private readonly SunTerrainCaster _caster;

	private readonly ShadowLevel _farLevel = new ShadowLevel();

	private readonly ShadowLevel _nearLevel = new ShadowLevel();

	private readonly HeightfieldShadow _heightfield;

	private readonly ColoredGlassMap _glass;

	private bool _glassOn;

	private bool _glassAtNearDone;

	private bool _glassDrawn;

	private readonly ClientEventManager? _eventManager;

	private MeshDataPoolManager? _cullBatchEnd;

	private bool _active;

	private bool _nearActive;

	private bool _lowQualityNearStage;

	private bool _heightfieldActive;

	private double _lx;

	private double _ly;

	private double _lz;

	private bool _lightValid;

	private bool _stageStateOn;

	private int _failures;

	private bool _latchedOff;

	private string _status = "";

	private (int Near, int Far, int Distant, bool Glass) _onReported;

	private readonly RenderStep[] _steps;

	private double _nearRadius;

	private double _farRadius;

	private int _nearSize;

	private int _farSize;

	private float _biasNear = 0.0005f;

	private float _biasFar = 0.0009f;

	private const float NearBias = 0.0005f;

	private const float FarBias = 0.0009f;

	private const double ViewMarginDegrees = 10.0;

	private readonly double[] _invView = Mat4d.Create();

	private const double ViewReachRadii = 1.5;

	private const double GlassOrder = 0.99;

	private const double LowQualityNearStageOrder = 10.0;

	private const float MinShadowIntensity = 0.01f;

	private const double FarRingFadeStart = 0.85;

	private readonly Vec2f _texelFar = new Vec2f();

	private readonly Vec2f _texelNear = new Vec2f();

	private readonly Vec2f _planeFar = new Vec2f();

	private readonly Vec2f _planeNear = new Vec2f();

	private readonly Vec3f _hfCam = new Vec3f();

	private readonly Vec3f _lightDir = new Vec3f();

	private static readonly int[] NearSizes = new int[4] { 1024, 2048, 3072, 4096 };

	private static readonly int[] FarSizes = new int[4] { 2048, 3072, 4096, 5120 };

	private const int IdleNearSize = 256;

	private const float NoNearRange = 0.001f;

	private static int _maxTextureSize;

	public string Id => "sunshadows";

	public GuiInterface? Page => null;

	public IReadOnlyList<RenderStep> Steps => _steps;

	internal bool FactorActive
	{
		get
		{
			if (!_active)
			{
				return false;
			}
			DefaultShaderUniforms shaderUniforms = _capi.Render.ShaderUniforms;
			if (shaderUniforms.ToShadowMapSpaceMatrixFar != null)
			{
				if (ShaderProgramBase.shadowmapQuality >= 2)
				{
					return shaderUniforms.ToShadowMapSpaceMatrixNear != null;
				}
				return true;
			}
			return false;
		}
	}

	internal bool BeyondActive
	{
		get
		{
			if (_active && _heightfieldActive && _heightfield.Ready)
			{
				return _capi.Render.ShaderUniforms.DropShadowIntensity > 0.01f;
			}
			return false;
		}
	}

	private float PcfSpread => 1f + 0.5f * Math.Clamp(_getConfig().SunShadows.Softness, 0f, 3.5f);

	public SunShadowRenderer(ICoreClientAPI api, Func<ConfigLoader> getConfig)
	{
		_capi = api;
		_getConfig = getConfig;
		_caster = new SunTerrainCaster(api);
		_heightfield = new HeightfieldShadow();
		_glass = new ColoredGlassMap(api);
		_eventManager = (api.World as ClientMain)?.eventManager;
		if (_eventManager != null)
		{
			_eventManager.OnChunkLoaded += OnChunkLoaded;
		}
		api.Event.BlockChanged += OnBlockChanged;
		Action onBefore = OnBefore;
		Action endCullingBatch = EndCullingBatch;
		Action setupFar = () =>
		{
			Setup(far: true);
		};
		Action drawFar = () =>
		{
			DrawTerrain(far: true);
		};
		Action setupNear = () =>
		{
			Setup(far: false);
		};
		Action drawNear = () =>
		{
			DrawTerrain(far: false);
		};
		Action drawGlass = DrawGlass;
		_steps = new RenderStep[12]
		{
			new RenderStep(EnumRenderStage.Before, 0.01, (float dt, RenderScope _) =>
			{
				Guarded(onBefore);
			}),
			new RenderStep(EnumRenderStage.ShadowFar, -1.0, (float dt, RenderScope _) =>
			{
				Guarded(endCullingBatch);
			}),
			new RenderStep(EnumRenderStage.ShadowFar, 0.01, (float dt, RenderScope _) =>
			{
				Guarded(setupFar);
			}),
			new RenderStep(EnumRenderStage.ShadowFar, 0.37, (float dt, RenderScope _) =>
			{
				Guarded(drawFar);
			}),
			new RenderStep(EnumRenderStage.ShadowFarDone, 0.5, (float dt, RenderScope _) =>
			{
				EndStage();
			}),
			new RenderStep(EnumRenderStage.ShadowFarDone, 0.99, (float dt, RenderScope _) =>
			{
				if (!_glassAtNearDone)
				{
					Guarded(drawGlass);
				}
			}),
			new RenderStep(EnumRenderStage.ShadowFarDone, 10.0, (float dt, RenderScope _) =>
			{
				RunLowQualityNearStage(dt);
			}),
			new RenderStep(EnumRenderStage.ShadowNear, 0.01, (float dt, RenderScope _) =>
			{
				Guarded(setupNear);
			}),
			new RenderStep(EnumRenderStage.ShadowNear, 0.37, (float dt, RenderScope _) =>
			{
				Guarded(drawNear);
			}),
			new RenderStep(EnumRenderStage.ShadowNearDone, 0.5, (float dt, RenderScope _) =>
			{
				EndStage();
			}),
			new RenderStep(EnumRenderStage.ShadowNearDone, 0.99, (float dt, RenderScope _) =>
			{
				if (_glassAtNearDone)
				{
					Guarded(drawGlass);
				}
			}),
			new RenderStep(EnumRenderStage.Opaque, -1.0, (float dt, RenderScope _) =>
			{
				EndStage();
			})
		};
	}

	public bool IsEnabled(ConfigLoader c)
	{
		return true;
	}

	public void Register(ModContext ctx)
	{
		_ctx = ctx;
		ctx.Shaders.Preload("chunksunshadow");
		ctx.Shaders.Preload("chunksunshadowdepth");
		ctx.Shaders.Preload("chunksunshadowtint");
	}

	private void OnBefore()
	{
		_farTarget.FlushDeletes();
		_nearTarget.FlushDeletes();
		_active = false;
		_glassDrawn = false;
		SunShadowsConfig sunShadows = _getConfig().SunShadows;
		_glass.Track(sunShadows.Enabled && sunShadows.ColoredGlass);
		try
		{
			Activate();
		}
		catch
		{
			Deactivate();
			throw;
		}
	}

	private void Activate()
	{
		ConfigLoader configLoader = _getConfig();
		string text = WhyOff(configLoader, out ClientMain game);
		if (text != null)
		{
			Deactivate();
			Report(text);
			return;
		}
		if (!_engineTerrain.Suppress(game))
		{
			Deactivate();
			Report("off (the engine's terrain shadow pass was not found on this game version)");
			return;
		}
		SunShadowsConfig sunShadows = configLoader.SunShadows;
		int num = Math.Clamp(ClientSettings.ShadowMapQuality, 1, 4);
		bool d = !sunShadows.HighPrecisionDepth;
		int viewDistance = ClientSettings.ViewDistance;
		List<FrameBufferRef> frameBuffers = _capi.Render.FrameBuffers;
		ComputeLevels(sunShadows, num, viewDistance, d);
		if (!_farTarget.Ensure(frameBuffers, _farSize, d, _capi.Logger))
		{
			Deactivate();
			Report("off (no far shadow target)");
			return;
		}
		_nearActive = sunShadows.DetailShadows;
		if (num < 2)
		{
			if (!_nearActive || !_nearTarget.Ensure(frameBuffers, _nearSize, d, _capi.Logger, takeEmpty: true))
			{
				_nearActive = false;
				_nearTarget.Restore(frameBuffers);
			}
		}
		else if (!_nearTarget.Ensure(frameBuffers, _nearActive ? _nearSize : 256, d, _capi.Logger))
		{
			Deactivate();
			Report("off (no near shadow target)");
			return;
		}
		_lowQualityNearStage = num < 2 && _nearActive;
		_glassOn = sunShadows.ColoredGlass && TintProgram() != null;
		_glassAtNearDone = num >= 2 || _lowQualityNearStage;
		if (_glassOn)
		{
			_glass.Plan(_nearActive);
		}
		else
		{
			_glass.Release();
		}
		_active = true;
		_lightValid = LightDirection(game, out _lx, out _ly, out _lz);
		_heightfieldActive = sunShadows.DistantShadows && (double)viewDistance > _farRadius;
		if (_heightfieldActive)
		{
			_heightfield.Update(game, viewDistance, Math.Clamp(sunShadows.DistantBuildBudgetMs, 0.1, 8.0));
			_heightfieldActive = _heightfield.Ready;
		}
		else
		{
			_heightfield.Release();
		}
		ReportOn(_nearActive ? _nearTarget.Size : 0, _farTarget.Size, _heightfieldActive ? _heightfield.Size : 0, _glassOn);
	}

	private void ComputeLevels(SunShadowsConfig cfg, int quality, int view, bool d16)
	{
		double baseRadius = FarRadius(cfg, view, quality, 0);
		_farRadius = FarRadius(cfg, view, quality, cfg.MidDistanceLevel);
		double baseRadius2 = NearRadius(cfg, quality, 0, _farRadius);
		_nearRadius = NearRadius(cfg, quality, cfg.DetailDistanceLevel, _farRadius);
		int baseSize = Resolution(FarSizes[quality - 1]);
		int baseSize2 = Resolution(NearSizes[quality - 1]);
		_farSize = LevelSize(baseSize, baseRadius, _farRadius, quality, d16);
		_nearSize = LevelSize(baseSize2, baseRadius2, _nearRadius, quality, d16);
		_biasFar = LevelBias(0.0009f, baseRadius, baseSize, _farRadius, _farSize, Math.Max(0, cfg.FarSunwardDepth));
		_biasNear = LevelBias(0.0005f, baseRadius2, baseSize2, _nearRadius, _nearSize, Math.Max(0, cfg.NearSunwardDepth));
	}

	internal static double FarRadius(SunShadowsConfig cfg, int view, int quality, int level)
	{
		return Math.Clamp(LevelRadius(cfg.FarRange, 32, FarTopReach(quality), level), 32.0, Math.Max(32, view));
	}

	internal static double NearRadius(SunShadowsConfig cfg, int quality, int level, double farRadius)
	{
		return Math.Clamp(LevelRadius(cfg.NearRange, 8, VanillaNearRange(quality), level), 8.0, Math.Max(8.0, farRadius));
	}

	private static double LevelRadius(int standard, int min, double vanilla, int level)
	{
		double num = Math.Max(standard, min);
		double num2 = Math.Max(num, vanilla);
		int num3 = Math.Clamp(level, 0, 2);
		return Math.Round(num + (num2 - num) * (double)num3 / 2.0);
	}

	private static double VanillaNearRange(int quality)
	{
		return 30 + 3 * (quality - 1);
	}

	private static double FarTopReach(int quality)
	{
		return (double)(150 + 120 * (Math.Max(2, quality) - 1)) / 2.0;
	}

	private static int LevelSize(int baseSize, double baseRadius, double radius, int quality, bool d16)
	{
		if (radius <= baseRadius)
		{
			return baseSize;
		}
		double val = (double)Math.Max(4, quality + 2) * 1024.0 * (d16 ? Math.Sqrt(2.0) : 1.0);
		return Resolution((int)Math.Max(baseSize, Math.Min((double)baseSize * radius / baseRadius, val)));
	}

	private static float LevelBias(float bias0, double baseRadius, int baseSize, double radius, int size, double sunward)
	{
		double num = radius / (double)size / (baseRadius / (double)baseSize);
		double num2 = ShadowLevel.DepthRange(radius, sunward) / ShadowLevel.DepthRange(baseRadius, sunward);
		return (float)((double)bias0 * num / num2);
	}

	private void OnChunkLoaded(Vec3i chunkCoord)
	{
		if (_heightfieldActive)
		{
			_heightfield.OnChunkLoaded(chunkCoord.X, chunkCoord.Z);
		}
	}

	private void OnBlockChanged(BlockPos pos, Block oldBlock)
	{
		if (_heightfieldActive)
		{
			_heightfield.OnBlockChanged(pos.X, pos.Z);
		}
	}

	private string? WhyOff(ConfigLoader cfg, out ClientMain? game)
	{
		game = null;
		if (!cfg.SunShadows.Enabled)
		{
			_latchedOff = false;
			_failures = 0;
			return "off";
		}
		if (_latchedOff)
		{
			return "off (disabled after repeated failures)";
		}
		if (!cfg.Deferred.Usable || ClientSettings.SSAOQuality <= 0)
		{
			return "off (needs Deferred Lighting with engine SSAO on)";
		}
		if (ClientSettings.ShadowMapQuality <= 0)
		{
			return "off (shadows are off in the game settings)";
		}
		if (!TerrainPoolAccess.Available)
		{
			return "off (terrain pools unavailable on this game version)";
		}
		if (!(_capi.World is ClientMain { EntityPlayer: var entityPlayer } clientMain) || entityPlayer?.Pos == null)
		{
			return "waiting for the world";
		}
		if (TerrainPoolAccess.ChunkRenderer(clientMain)?.poolsByRenderPass == null)
		{
			return "waiting for the terrain";
		}
		if (DepthProgram() == null || CutoutProgram() == null)
		{
			return "off (shader failed to compile)";
		}
		game = clientMain;
		return null;
	}

	private void Deactivate()
	{
		EndStage();
		_active = (_nearActive = (_lowQualityNearStage = false));
		_heightfieldActive = false;
		_heightfield.Release();
		_glassOn = false;
		_glass.Release();
		_farLevel.ResetAnchor();
		_nearLevel.ResetAnchor();
		_engineTerrain.Restore();
		List<FrameBufferRef> buffers = _capi.Render?.FrameBuffers;
		_farTarget.Restore(buffers);
		_nearTarget.Restore(buffers);
	}

	private void EndCullingBatch()
	{
		if (_active && _capi.World is ClientMain { EntityPlayer: not null } clientMain)
		{
			if (_cullBatchEnd == null)
			{
				_cullBatchEnd = new MeshDataPoolManager(null, clientMain.frustumCuller, _capi, 0, 0, 0);
			}
			_cullBatchEnd.Render(clientMain.EntityPlayer.CameraPos, "origin", EnumFrustumCullMode.NoCull);
		}
	}

	private void Setup(bool far)
	{
		if (!_active)
		{
			return;
		}
		if (!far && !_nearActive)
		{
			_capi.Render.ShaderUniforms.ShadowRangeNear = 0.001f;
		}
		else
		{
			if (!(_capi.World is ClientMain clientMain) || !_lightValid)
			{
				return;
			}
			SunShadowsConfig sunShadows = _getConfig().SunShadows;
			Vec3d cameraPos = clientMain.EntityPlayer.CameraPos;
			int viewDistance = ClientSettings.ViewDistance;
			double num = (far ? _farRadius : _nearRadius);
			int resolution = (far ? _farTarget.Size : _nearTarget.Size);
			double num2 = Math.Max(0, far ? sunShadows.FarSunwardDepth : sunShadows.NearSunwardDepth);
			double num3 = CasterReach(sunShadows, cameraPos, _ly, num, num2, viewDistance);
			GL.Enable(EnableCap.DepthClamp);
			_stageStateOn = true;
			ShadowLevel shadowLevel = (far ? _farLevel : _nearLevel);
			shadowLevel.Build(_lx, _ly, _lz, cameraPos, num, resolution, num2, num3);
			if (sunShadows.CullToView)
			{
				SetViewHull(shadowLevel);
			}
			IRenderAPI render = _capi.Render;
			Array.Copy(shadowLevel.Proj, render.PMatrix.Top, 16);
			Array.Copy(shadowLevel.View, render.MvMatrix.Top, 16);
			float[] currentShadowProjectionMatrix = render.CurrentShadowProjectionMatrix;
			Array.Copy(shadowLevel.Mvp, currentShadowProjectionMatrix, 16);
			ShaderProgramBase currentShaderProgram = ShaderProgramBase.CurrentShaderProgram;
			if (currentShaderProgram != null && currentShaderProgram.HasUniform("mvpMatrix"))
			{
				currentShaderProgram.UniformMatrix("mvpMatrix", currentShadowProjectionMatrix);
			}
			DefaultShaderUniforms shaderUniforms = render.ShaderUniforms;
			if (far)
			{
				if (shaderUniforms.ToShadowMapSpaceMatrixFar != null)
				{
					Array.Copy(shadowLevel.ToShadowSpace, shaderUniforms.ToShadowMapSpaceMatrixFar, 16);
				}
				shaderUniforms.ShadowRangeFar = (float)(2.0 * num);
			}
			else
			{
				if (shaderUniforms.ToShadowMapSpaceMatrixNear != null)
				{
					Array.Copy(shadowLevel.ToShadowSpace, shaderUniforms.ToShadowMapSpaceMatrixNear, 16);
				}
				shaderUniforms.ShadowRangeNear = (float)num;
			}
			FrustumCulling defaultFrustumCuller = render.DefaultFrustumCuller;
			defaultFrustumCuller.CalcFrustumEquations(clientMain.EntityPlayer.Pos.AsBlockPos, shadowLevel.ProjCull, shadowLevel.ViewAbs);
			defaultFrustumCuller.shadowRangeX = shadowLevel.HalfSize + num3;
			defaultFrustumCuller.shadowRangeZ = shadowLevel.HalfSize + num3;
		}
	}

	private double CasterReach(SunShadowsConfig cfg, Vec3d cam, double ly, double half, double sunward, int view)
	{
		double num = Math.Max(ly, 0.05);
		return Math.Clamp(((double)_capi.World.BlockAccessor.MapSizeY - (cam.Y - half)) / num - half, sunward, Math.Max(sunward, Math.Min((double)view + half, cfg.CasterReach)));
	}

	private void SetViewHull(ShadowLevel level)
	{
		IRenderAPI render = _capi.Render;
		double[] perspectiveProjectionMat = render.PerspectiveProjectionMat;
		double[] cameraMatrixOrigin = render.CameraMatrixOrigin;
		if (perspectiveProjectionMat != null && cameraMatrixOrigin != null && !(perspectiveProjectionMat[0] <= 1E-06) && !(perspectiveProjectionMat[5] <= 1E-06))
		{
			double num = Math.PI / 18.0;
			double num2 = Math.Atan(1.0 / perspectiveProjectionMat[0]) + num;
			double num3 = Math.Atan(1.0 / perspectiveProjectionMat[5]) + num;
			if (!(num2 >= Math.PI * 17.0 / 36.0) && !(num3 >= Math.PI * 17.0 / 36.0) && Mat4d.Invert(_invView, cameraMatrixOrigin) != null)
			{
				level.SetViewHull(_invView, Math.Tan(num2), Math.Tan(num3), 1.5 * level.HalfSize);
			}
		}
	}

	private void DrawTerrain(bool far)
	{
		if (_active && (far || _nearActive) && _capi.World is ClientMain game)
		{
			ChunkRenderer chunkRenderer = TerrainPoolAccess.ChunkRenderer(game);
			ShaderProgram shaderProgram = DepthProgram();
			ShaderProgram shaderProgram2 = CutoutProgram();
			if (chunkRenderer?.poolsByRenderPass != null && chunkRenderer.textureIds != null && shaderProgram != null && shaderProgram2 != null)
			{
				bool withDetail = !far || !_nearActive;
				_caster.Draw(game, chunkRenderer, far ? _farLevel : _nearLevel, withDetail, shaderProgram, shaderProgram2, _getConfig().SunShadows);
				_failures = 0;
			}
		}
	}

	private void EndStage()
	{
		if (_stageStateOn)
		{
			GL.Disable(EnableCap.DepthClamp);
			_stageStateOn = false;
		}
	}

	private void DrawGlass()
	{
		if (!_active || !_glassOn || !_lightValid || !(_capi.World is ClientMain game))
		{
			return;
		}
		ChunkRenderer chunkRenderer = TerrainPoolAccess.ChunkRenderer(game);
		ShaderProgram shaderProgram = TintProgram();
		if (chunkRenderer?.poolsByRenderPass != null && chunkRenderer.textureIds != null && shaderProgram != null)
		{
			SunShadowsConfig sunShadows = _getConfig().SunShadows;
			bool flag = SheyderModSystem.Debug && sunShadows.DebugColoredGlassProfile;
			_glass.Render(game, chunkRenderer, shaderProgram, _farLevel, _farTarget.TextureId, !_nearActive, _nearActive ? _nearLevel : null, _nearTarget.TextureId, flag);
			_glassDrawn = true;
			if (flag)
			{
				_glass.ReportProfile(_capi.Logger);
			}
		}
	}

	private void RunLowQualityNearStage(float dt)
	{
		if (!_active || !_lowQualityNearStage)
		{
			return;
		}
		IClientWorldAccessor world = _capi.World;
		ClientMain game = world as ClientMain;
		if (game == null)
		{
			return;
		}
		Guarded(() =>
		{
			try
			{
				game.TriggerRenderStage(EnumRenderStage.ShadowNear, dt);
			}
			finally
			{
				game.TriggerRenderStage(EnumRenderStage.ShadowNearDone, dt);
			}
		});
	}

	internal void PushFactorUniforms(ShaderProgramBase s)
	{
		s.Uniform("ss_beyondFrom", (float)(0.85 * FarReceiverRadius()));
		int size = _heightfield.Size;
		s.BindTexture2D("ss_hf", _heightfield.TextureId);
		s.Uniform("ss_hfSize", size);
		Vec3d cameraPos = _capi.World.Player.Entity.CameraPos;
		_hfCam.X = (float)(cameraPos.X - (double)size * Math.Floor(cameraPos.X / (double)size));
		_hfCam.Y = (float)cameraPos.Y;
		_hfCam.Z = (float)(cameraPos.Z - (double)size * Math.Floor(cameraPos.Z / (double)size));
		s.Uniform("ss_hfCam", _hfCam);
		_lightDir.X = (float)_lx;
		_lightDir.Y = (float)_ly;
		_lightDir.Z = (float)_lz;
		s.Uniform("ss_lightDir", _lightDir);
		s.Uniform("ss_hfMaxH", _heightfield.MaxHeight);
		s.Uniform("ss_hfReach", (float)Math.Min((double)ClientSettings.ViewDistance * 1.5, 2048.0));
	}

	internal void PushRelightUniforms(ShaderProgramBase s)
	{
		DefaultShaderUniforms shaderUniforms = _capi.Render.ShaderUniforms;
		s.UniformMatrix("ss_toShadowFar", shaderUniforms.ToShadowMapSpaceMatrixFar);
		float num = 1f / (float)Math.Max(1, _farTarget.Size);
		_texelFar.X = num;
		_texelFar.Y = num;
		s.Uniform("ss_texelFar", _texelFar);
		double num2 = FarReceiverRadius();
		s.Uniform("ss_radiusFar", (float)num2);
		s.Uniform("ss_planeFar", PlaneScale(_planeFar, 1f, num, num2, _farLevel));
		s.Uniform("ss_biasFar", _biasFar);
		s.Uniform("ss_biasNear", _biasNear);
		float[] toShadowMapSpaceMatrixNear = shaderUniforms.ToShadowMapSpaceMatrixNear;
		bool flag = toShadowMapSpaceMatrixNear != null && (ShaderProgramBase.shadowmapQuality > 1 || _nearActive);
		s.UniformMatrix("ss_toShadowNear", flag ? toShadowMapSpaceMatrixNear : shaderUniforms.ToShadowMapSpaceMatrixFar);
		float num3 = (flag ? shaderUniforms.ShadowRangeNear : 0.001f);
		s.Uniform("ss_rangeNear", num3);
		float num4 = 1f / (float)Math.Max(1, _nearTarget.Size);
		_texelNear.X = num4;
		_texelNear.Y = num4;
		s.Uniform("ss_texelNear", _texelNear);
		float pcfSpread = PcfSpread;
		s.Uniform("ss_pcfSpread", pcfSpread);
		s.Uniform("ss_planeNear", PlaneScale(_planeNear, pcfSpread, num4, num3, _nearLevel));
		SunShadowsConfig sunShadows = _getConfig().SunShadows;
		_glass.PushRelightUniforms(s, _glassOn && _glassDrawn, SheyderModSystem.Debug && sunShadows.DebugColoredGlass, sunShadows);
	}

	internal bool PushFogUniforms(IShaderProgram s, int unit, bool standard, bool room, float saturation)
	{
		return _glass.PushFogUniforms(s, unit, _active && _glassOn && _glassDrawn, standard, room, saturation);
	}

	private static Vec2f PlaneScale(Vec2f v, float spacing, float texel, double halfSize, ShadowLevel level)
	{
		double num = 2.0 * halfSize;
		v.X = (float)(((double)spacing + 1.0) * (double)texel * num * num);
		v.Y = (float)Math.Max(1.0, level.DepthSpan);
		return v;
	}

	internal float ShadowReach(bool beyond)
	{
		if (!beyond)
		{
			return (float)(0.85 * FarReceiverRadius());
		}
		return ClientSettings.ViewDistance;
	}

	private double FarReceiverRadius()
	{
		if (!(_farLevel.HalfSize > 0.0))
		{
			return _farRadius;
		}
		return _farLevel.HalfSize;
	}

	internal static bool LightDirection(ClientMain game, out double x, out double y, out double z)
	{
		IClientGameCalendar calendar = game.Calendar;
		Vec3f vec3f = ((calendar.MoonLightStrength > calendar.SunLightStrength) ? calendar.MoonPosition : calendar.SunPosition);
		double num = Math.Sqrt((double)vec3f.X * (double)vec3f.X + (double)vec3f.Y * (double)vec3f.Y + (double)vec3f.Z * (double)vec3f.Z);
		if (num < 1E-09)
		{
			x = (y = (z = 0.0));
			return false;
		}
		x = (double)vec3f.X / num;
		y = (double)vec3f.Y / num;
		z = (double)vec3f.Z / num;
		return true;
	}

	private static int Resolution(int size)
	{
		return Math.Clamp(size, 256, MaxTextureSize()) & -2;
	}

	private static int MaxTextureSize()
	{
		if (_maxTextureSize <= 0)
		{
			_maxTextureSize = Math.Max(1024, GL.GetInteger(GetPName.MaxTextureSize));
		}
		return _maxTextureSize;
	}

	private ShaderProgram? DepthProgram()
	{
		return _ctx?.Shaders.Get("chunksunshadowdepth") as ShaderProgram;
	}

	private ShaderProgram? CutoutProgram()
	{
		return _ctx?.Shaders.Get("chunksunshadow") as ShaderProgram;
	}

	private ShaderProgram? TintProgram()
	{
		return _ctx?.Shaders.Get("chunksunshadowtint") as ShaderProgram;
	}

	private void Guarded(Action step)
	{
		try
		{
			step();
		}
		catch (Exception ex)
		{
			EndStage();
			_capi.Logger.Warning("[SheyderMod] Sun shadows failed: " + ex.Message);
			if (++_failures >= 5 && !_latchedOff)
			{
				_latchedOff = true;
				_capi.Logger.Error("[SheyderMod] Sun shadows disabled after repeated failures; the engine's shadows are back.");
			}
		}
	}

	private void Report(string status)
	{
		_onReported = default;
		if (!(status == _status))
		{
			_status = status;
			if (SheyderModSystem.Debug)
			{
				_capi.Logger.Notification("[SheyderMod] Sun shadows: " + status);
			}
		}
	}

	private void ReportOn(int near, int far, int distant, bool glass)
	{
		(int, int, int, bool) onReported = _onReported;
		bool flag = glass;
		if (onReported.Item1 != near || onReported.Item2 != far || onReported.Item3 != distant || onReported.Item4 != flag)
		{
			Report(((near > 0) ? $"on (near {near}, far {far}" : $"on (far {far}") + ((distant > 0) ? $", distant {distant}" : "") + (glass ? ", colored glass)" : ")"));
			_onReported = (Near: near, Far: far, Distant: distant, Glass: glass);
		}
	}

	public void Dispose()
	{
		if (_eventManager != null)
		{
			_eventManager.OnChunkLoaded -= OnChunkLoaded;
		}
		_capi.Event.BlockChanged -= OnBlockChanged;
		try
		{
			Deactivate();
			_glass.Dispose();
			_farTarget.FlushDeletes();
			_nearTarget.FlushDeletes();
		}
		catch (Exception ex)
		{
			_capi.Logger.Error("[SheyderMod] Sun shadows: restoring the engine's targets failed: " + ex.Message);
		}
	}
}
