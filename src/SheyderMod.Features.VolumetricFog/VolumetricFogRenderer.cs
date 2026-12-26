using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Core;
using SheyderMod.Core.Utils;
using SheyderMod.Features.SunShadows;
using SheyderMod.Features.VolumetricFog.Rooms;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

namespace SheyderMod.Features.VolumetricFog;

public sealed class VolumetricFogRenderer : IModFeature, IDisposable, IUniformSource, IPostEffect
{
	private readonly ICoreClientAPI _capi;

	private readonly Func<ConfigLoader> _getConfig;

	private readonly Provider _frame;

	private readonly PostStep[] _steps;

	private const int PostOrder = 300;

	private static readonly EnumShaderProgram[] NoTargets = Array.Empty<EnumShaderProgram>();

	private const string ScatterShaderName = "vfscatter";

	private readonly ModContext _ctx;

	private ClientPlatformWindows? _platform;

	private FrameBufferRef? _scatterFb;

	private int _scatterTexId;

	private int _scatterDepthTexId;

	private const int DepthMipTextureUnit = 10;

	private static readonly DrawBuffersEnum[] ScatterDrawBuffers = new DrawBuffersEnum[2]
	{
		DrawBuffersEnum.ColorAttachment0,
		DrawBuffersEnum.ColorAttachment1
	};

	private int _scatterWidth;

	private int _scatterHeight;

	private MeshRef? _screenQuad;

	private SystemTemporalStability? _stormSys;

	private bool _stormSysResolved;

	private float _stormTint;

	private readonly float[] _invProj = Mat4f.Create();

	private readonly float[] _invModelView = Mat4f.Create();

	private readonly float[] _invViewProj = Mat4f.Create();

	private readonly Vec4f _camWorld = new Vec4f();

	private readonly Vec4f _shadowRayVec = new Vec4f();

	private readonly Vec3f _shadowRayStart = new Vec3f();

	private readonly Vec3f _camWorldVec3 = new Vec3f();

	private readonly Vec3f _sunColor = new Vec3f(1f, 0.85f, 0.6f);

	private readonly Vec3f _skyColor = new Vec3f(0.4f, 0.55f, 0.9f);

	private readonly Vec3f _sunLight = new Vec3f();

	private readonly Vec3f _ambientLight = new Vec3f();

	private readonly Vec4f _phase = new Vec4f();

	private static readonly Vec3f StormRust = new Vec3f(1.55f, 0.42f, 0.22f);

	private const float StormFadeSeconds = 3f;

	private const float SunFadeFullSinY = 0.25f;

	private const float CloudFloor = 0.4f;

	private const float MieWeight = 0.5f;

	private const float DevaFadeWeight = 0.15f;

	private int _liquidDepthTexId;

	private float[]? _toShadowFar;

	private float _shadowRangeFar;

	private float _renderRange = 512f;

	private float _passedIntensity;

	private float _fade;

	private bool _outdoorOn;

	private float _roomFade;

	private const float RoomFadeFromDsi = 0.05f;

	private const float RoomFadeFullDsi = 0.25f;

	private readonly Vec3f _roomSunLight = new Vec3f();

	private readonly Vec3f _roomAmbientLight = new Vec3f();

	private float _cloudLight = 1f;

	private float _timeDensity;

	private float _roomDensity;

	private const float NoonFromRel = 0.4f;

	private const float NoonToRel = 0.85f;

	private const float FogReach = 64f;

	private const float FogLayerTop = 128f;

	private const float FogLayerFalloff = 4f;

	private const float Log2E = 1.442695f;

	private IShaderProgram? _constantsWrittenTo;

	private float _pushedPhaseG = -1f;

	private float _pushedFogStart = -1f;

	private int _pushedSteps = -1;

	private int _pushedRoomSteps = -1;

	private float _sunPeakSinY = 1f;

	private bool _sunRising = true;

	private long _sunArcMs = long.MinValue;

	private readonly Vec3d _sunProbePos = new Vec3d();

	private const long SunArcRefreshMs = 1000L;

	private const int SunArcSamples = 48;

	private string _timeState = "";

	private double _camAbsX;

	private double _camAbsY;

	private double _camAbsZ;

	private const int ClimateTexels = 32;

	private const int ClimateCellBlocks = 32;

	private const float ClimateSizeBlocks = 1024f;

	private const int ClimateMoveBlocks = 64;

	private const long ClimateRefreshMs = 2000L;

	private int _climateTexId;

	private readonly float[] _climateData = new float[2048];

	private int _climateCenterX;

	private int _climateCenterZ;

	private long _climateBuiltMs = long.MinValue;

	private bool _climateValid;

	private readonly Vec2f _climateOffset = new Vec2f();

	private const int NoiseTexSize = 256;

	private const int NoiseSeed = 1337;

	private int _noiseTexId;

	private const double NoiseDriftX = 0.3;

	private const double NoiseDriftY = 0.03;

	private const double NoiseDriftZ = 0.2;

	private double _noiseOX;

	private double _noiseOY;

	private double _noiseOZ;

	private double _noisePrevX;

	private double _noisePrevY;

	private double _noisePrevZ;

	private double _noisePrevSecs;

	private double _noisePrevSize = -1.0;

	private readonly Vec3f _noiseOrigin = new Vec3f();

	private const float NoiseForestLo = 0.15f;

	private const float NoiseForestHi = 0.4f;

	private readonly RoomMaskVolume _rooms = new RoomMaskVolume();

	private const int GlassTextureUnit = 6;

	private const int RoomTextureUnit = 5;

	private bool _debugRooms;

	private int _depthTexId;

	private int _shadowFarTexId;

	private bool _active;

	private bool _compositeBound;

	private IShaderProgram? _finalChecked;

	private bool _finalHasComposite;

	private readonly Vec2f _blurTexel = new Vec2f();

	private readonly Vec2f _scatterSize = new Vec2f();

	private const int UndergroundSunLightThreshold = 2;

	private readonly BlockPos _camBlockPos = new BlockPos(0, 0, 0);

	private int _probeX = int.MinValue;

	private int _probeY;

	private int _probeZ;

	private long _probeMs;

	private bool _probeUnderground;

	private const long UndergroundProbeMs = 500L;

	public IReadOnlyList<PostStep> Steps => _steps;

	public string Id => "volumetricfog";

	public GuiInterface? Page => null;

	public EnumShaderProgram[] Targets => NoTargets;

	internal SunShadowRenderer? SunShadows { get; set; }

	public VolumetricFogRenderer(ICoreClientAPI api, Func<ConfigLoader> getConfig, ModContext ctx)
	{
		_capi = api;
		_getConfig = getConfig;
		_ctx = ctx;
		_frame = ctx.Frame;
		_steps = new PostStep[1]
		{
			new PostStep(PostSlot.FinalComposition, 300, RenderScatterAndBindFinal)
		};
		_capi.Event.BlockChanged += OnBlockChanged;
		_capi.Event.ChunkDirty += OnChunkDirty;
	}

	public bool IsEnabled(ConfigLoader c)
	{
		return c.VolumetricFog.Enabled;
	}

	public void Register(ModContext ctx)
	{
		ctx.Post.Register(this, Id);
		ctx.Shaders.Preload("vfscatter");
	}

	public void WriteStatic(IShaderProgram prog, EnumShaderProgram which, Provider frame)
	{
	}

	public void WritePerFrame(IShaderProgram prog, EnumShaderProgram which, Provider frame, float envelope)
	{
	}

	private static float Lerp(float a, float b, float t)
	{
		return a + (b - a) * t;
	}

	private static float SmoothStep(float edge0, float edge1, float x)
	{
		float num = GameMath.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
		return num * num * (3f - 2f * num);
	}

	private void ReportTimeOfDay(string state)
	{
		if (!(state == _timeState))
		{
			_timeState = state;
			if (SheyderModSystem.Debug)
			{
				_capi.Logger.Notification("[SheyderMod] VolumetricFog time of day: " + state);
			}
		}
	}

	private static double WrapNoiseCell(double cells)
	{
		double num = cells % 256.0;
		if (!(num < 0.0))
		{
			return num;
		}
		return num + 256.0;
	}

	private void AdvanceNoiseOrigin(double size, double secs, Vec3f sun, float k)
	{
		if (size != _noisePrevSize)
		{
			_noiseOX = WrapNoiseCell(_camAbsX / size);
			_noiseOY = WrapNoiseCell(_camAbsY / size);
			_noiseOZ = WrapNoiseCell(_camAbsZ / size);
		}
		else
		{
			double num = secs - _noisePrevSecs;
			double num2 = _camAbsX - _noisePrevX - 0.3 * num;
			double num3 = _camAbsY - _noisePrevY - 0.03 * num;
			double num4 = _camAbsZ - _noisePrevZ - 0.2 * num;
			double num5 = (double)k * (num2 * (double)sun.X + num3 * (double)sun.Y + num4 * (double)sun.Z);
			_noiseOX = WrapNoiseCell(_noiseOX + (num2 + num5 * (double)sun.X) / size);
			_noiseOY = WrapNoiseCell(_noiseOY + (num3 + num5 * (double)sun.Y) / size);
			_noiseOZ = WrapNoiseCell(_noiseOZ + (num4 + num5 * (double)sun.Z) / size);
		}
		_noisePrevX = _camAbsX;
		_noisePrevY = _camAbsY;
		_noisePrevZ = _camAbsZ;
		_noisePrevSecs = secs;
		_noisePrevSize = size;
	}

	private float CoverAt(double x, double z)
	{
		if (!_climateValid)
		{
			return 1f;
		}
		double num = GameMath.Clamp((x - ((double)_climateCenterX - 512.0)) / 32.0 - 0.5, 0.0, 31.0);
		double num2 = GameMath.Clamp((z - ((double)_climateCenterZ - 512.0)) / 32.0 - 0.5, 0.0, 31.0);
		int num3 = (int)num;
		int num4 = (int)num2;
		int num5 = Math.Min(num3 + 1, 31);
		int num6 = Math.Min(num4 + 1, 31);
		float t = (float)(num - (double)num3);
		float t2 = (float)(num2 - (double)num4);
		float a = _climateData[(num4 * 32 + num3) * 2];
		float b = _climateData[(num4 * 32 + num5) * 2];
		float a2 = _climateData[(num6 * 32 + num3) * 2];
		return Lerp(b: Lerp(a2, _climateData[(num6 * 32 + num5) * 2], t), a: Lerp(a, b, t), t: t2);
	}

	private void UpdateRooms(VolumetricFogConfig vf)
	{
		if (!vf.Enabled || !vf.RoomsEnabled)
		{
			_rooms.Release();
		}
		else if (_capi.World is ClientMain { EntityPlayer: var entityPlayer } clientMain)
		{
			Vec3d vec3d = entityPlayer?.CameraPos;
			if (!(vec3d == null))
			{
				_rooms.Update(clientMain, vec3d, _capi.Logger, SheyderModSystem.Debug);
			}
		}
	}

	private void OnBlockChanged(BlockPos pos, Block oldBlock)
	{
		if (pos.dimension == 0)
		{
			_rooms.RecordBlock(pos.X, pos.Y, pos.Z, oldBlock?.Id ?? (-1));
		}
	}

	private void OnChunkDirty(Vec3i chunkCoord, IWorldChunk chunk, EnumChunkDirtyReason reason)
	{
		_rooms.RecordChunk(chunkCoord.X, chunkCoord.Y, chunkCoord.Z, reason != EnumChunkDirtyReason.MarkedDirty);
	}

	public void PrepareFrame(float deltaTime, Provider frame, float envelope)
	{
		VolumetricFogConfig volumetricFog = _getConfig().VolumetricFog;
		UpdateRooms(volumetricFog);
		_debugRooms = SheyderModSystem.Debug && volumetricFog.DebugRoomMask && volumetricFog.RoomsEnabled;
		bool flag = ShaderProgramBase.shadowmapQuality > 0;
		float num = 0f;
		float num2 = 0f;
		try
		{
			IClientGameCalendar clientGameCalendar = _capi.World?.Calendar;
			if (clientGameCalendar != null)
			{
				num = clientGameCalendar.SunLightStrength;
				num2 = clientGameCalendar.MoonLightStrength;
			}
		}
		catch
		{
		}
		if (!flag || (num < 0.02f && !_debugRooms))
		{
			_active = false;
			_passedIntensity = 0f;
			return;
		}
		_frame.EnsureUpdated(deltaTime);
		float sunElevationSin = _frame.SunElevationSin;
		float num3 = GameMath.Clamp(sunElevationSin / 0.25f, 0f, 1f);
		num3 = num3 * num3 * (3f - 2f * num3);
		UpdateSunArc();
		float x = ((_sunPeakSinY > 0.02f) ? GameMath.Clamp(sunElevationSin / _sunPeakSinY, 0f, 1f) : 0f);
		float num4 = SmoothStep(0.4f, 0.85f, x);
		float a = (_sunRising ? volumetricFog.Density : volumetricFog.EveningDensity);
		_timeDensity = Math.Max(0f, Lerp(a, volumetricFog.NoonDensity, num4));
		float a2 = (_sunRising ? volumetricFog.RoomDensity : volumetricFog.RoomEveningDensity);
		_roomDensity = Math.Max(0f, Lerp(a2, volumetricFog.RoomNoonDensity, num4));
		string state;
		if (num4 >= 0.99f)
		{
			state = "noon";
		}
		else if (num4 <= 0.01f)
		{
			state = (_sunRising ? "morning" : "evening");
		}
		else
		{
			state = (_sunRising ? "morning -> noon" : "noon -> evening");
		}
		ReportTimeOfDay(state);
		_cloudLight = 0.4f + 0.6f * _frame.SunVisibility;
		float num5 = DevastationFade();
		float num6 = _capi.Ambient?.BlendedFlatFogDensity ?? 0f;
		float num7 = GameMath.Clamp((0.03f - num6) * 50f, 0f, 1f);
		_fade = envelope * num3 * num5 * num7;
		_passedIntensity = Math.Max(1f, volumetricFog.Brightness) * _fade;
		_outdoorOn = volumetricFog.StandardFogEnabled && _fade > 0.001f && _timeDensity > 0f;
		_roomFade = 0f;
		if (volumetricFog.RoomsEnabled && _roomDensity > 0f && _rooms.HasRooms)
		{
			float x2 = _capi.Render.ShaderUniforms?.DropShadowIntensity ?? 0f;
			_roomFade = envelope * SmoothStep(0.05f, 0.25f, x2) * num5 * num7;
		}
		if (!_outdoorOn && _roomFade <= 0.001f && !_debugRooms)
		{
			_active = false;
			_passedIntensity = 0f;
			_fade = 0f;
			return;
		}
		if (!_outdoorOn)
		{
			_passedIntensity = 0f;
			_fade = 0f;
		}
		if ((_frame.CameraInWater || IsCameraUnderground()) && !_debugRooms)
		{
			_active = false;
			_passedIntensity = 0f;
			return;
		}
		Vec3d vec3d = (_capi.World as ClientMain)?.EntityPlayer?.CameraPos;
		if (vec3d != null)
		{
			_camAbsX = vec3d.X;
			_camAbsY = vec3d.Y;
			_camAbsZ = vec3d.Z;
		}
		Mat4f.Invert(_invProj, _capi.Render.CurrentProjectionMatrix);
		Mat4f.Invert(_invModelView, _capi.Render.CameraMatrixOriginf);
		Mat4f.Mul(_invViewProj, _invModelView, _invProj);
		float[] currentProjectionMatrix = _capi.Render.CurrentProjectionMatrix;
		float num8 = 0f;
		if (currentProjectionMatrix != null && currentProjectionMatrix.Length >= 16)
		{
			float num9 = currentProjectionMatrix[10] + 1f;
			if (Math.Abs(num9) > 1E-06f)
			{
				num8 = currentProjectionMatrix[14] / num9;
			}
		}
		if (!(num8 > 1f) || float.IsNaN(num8) || float.IsInfinity(num8))
		{
			num8 = _capi.Settings.Int.Get("viewDistance", 512);
		}
		_renderRange = Math.Min(num8, 1024f);
		_camWorld.Set(_invModelView[12], _invModelView[13], _invModelView[14], _invModelView[15]);
		_camWorldVec3.Set(_invModelView[12], _invModelView[13], _invModelView[14]);
		ReadShadowSpace();
		float num10 = GameMath.Clamp(sunElevationSin * 1.5f, 0f, 1f);
		float t = GameMath.Clamp(num10 * num10 * (float)Math.Sqrt(num10) * 5f, 0f, 1f);
		float num11 = Math.Min(num * num, 1f) * 1.2f;
		Vec3f vec3f = _capi.World?.Calendar?.SunColor;
		float num12 = (vec3f?.X ?? 1f) * num11;
		float num13 = (vec3f?.Y ?? 1f) * num11;
		float num14 = (vec3f?.Z ?? 1f) * num11;
		float num15 = Lerp(0.75f, 0.4f, t);
		float num16 = Lerp(0.075f, 0.6f, t);
		float num17 = Lerp(0.225f, 1f, t);
		num15 *= num11;
		num16 *= num11;
		num17 *= num11;
		if (num > 0.15f)
		{
			_sunColor.Set(num12, num13, num14);
			_skyColor.Set(num15, num16, num17);
		}
		else
		{
			float num18 = 0.2f * num2;
			float num19 = 0.4f * num2;
			float num20 = 0.7f * num2;
			if (num > 0.05f)
			{
				float t2 = (num - 0.05f) / 0.1f;
				_sunColor.Set(Lerp(num18, num12, t2), Lerp(num19, num13, t2), Lerp(num20, num14, t2));
				_skyColor.Set(Lerp(num18, num15, t2), Lerp(num19, num16, t2), Lerp(num20, num17, t2));
			}
			else
			{
				_sunColor.Set(num18, num19, num20);
				_skyColor.Set(num18, num19, num20);
			}
		}
		float num21 = GameMath.Clamp(_frame.SkyCoverage, 0f, 1f);
		if (num21 > 0f)
		{
			float b = 0.299f * _skyColor.X + 0.587f * _skyColor.Y + 0.114f * _skyColor.Z;
			_skyColor.Set(Lerp(_skyColor.X, b, num21), Lerp(_skyColor.Y, b, num21), Lerp(_skyColor.Z, b, num21));
		}
		AdvanceStormTint(deltaTime, volumetricFog);
		if (_stormTint > 0.001f)
		{
			TintTowardRust(_sunColor, _stormTint);
			TintTowardRust(_skyColor, _stormTint);
		}
		float num22 = _passedIntensity * _cloudLight;
		float passedIntensity = _passedIntensity;
		_sunLight.Set(_sunColor.X * num22, _sunColor.Y * num22, _sunColor.Z * num22);
		_ambientLight.Set(_skyColor.X * passedIntensity, _skyColor.Y * passedIntensity, _skyColor.Z * passedIntensity);
		float num23 = Math.Max(1f, volumetricFog.RoomBrightness) * _roomFade;
		float num24 = num23 * _cloudLight;
		_roomSunLight.Set(_sunColor.X * num24, _sunColor.Y * num24, _sunColor.Z * num24);
		_roomAmbientLight.Set(_skyColor.X * num23, _skyColor.Y * num23, _skyColor.Z * num23);
		_depthTexId = 0;
		_shadowFarTexId = 0;
		_liquidDepthTexId = 0;
		List<FrameBufferRef> frameBuffers = _capi.Render.FrameBuffers;
		if (frameBuffers != null)
		{
			int num25 = 0;
			int num26 = 11;
			int num27 = 5;
			if (num25 < frameBuffers.Count && frameBuffers[num25] != null)
			{
				_depthTexId = frameBuffers[num25].DepthTextureId;
			}
			if (num26 < frameBuffers.Count && frameBuffers[num26] != null)
			{
				_shadowFarTexId = frameBuffers[num26].DepthTextureId;
			}
			if (num27 < frameBuffers.Count && frameBuffers[num27] != null)
			{
				_liquidDepthTexId = frameBuffers[num27].DepthTextureId;
			}
		}
		_active = _toShadowFar != null && _depthTexId > 0 && _shadowFarTexId > 0;
	}

	public void PrepareAfterShadows(Provider frame)
	{
		if (_active)
		{
			ReadShadowSpace();
		}
	}

	private void ReadShadowSpace()
	{
		DefaultShaderUniforms shaderUniforms = _capi.Render.ShaderUniforms;
		_toShadowFar = shaderUniforms?.ToShadowMapSpaceMatrixFar;
		_shadowRangeFar = shaderUniforms?.ShadowRangeFar ?? 0f;
		if (_toShadowFar != null)
		{
			Mat4f.MulWithVec4(_toShadowFar, _camWorld, _shadowRayVec);
			_shadowRayStart.Set(_shadowRayVec.X, _shadowRayVec.Y, _shadowRayVec.Z);
		}
	}

	private void AdvanceStormTint(float deltaTime, VolumetricFogConfig vf)
	{
		float num = 0f;
		if (vf.StormTintStrength > 0f)
		{
			if (!_stormSysResolved)
			{
				_stormSysResolved = true;
				try
				{
					_stormSys = _capi.ModLoader.GetModSystem<SystemTemporalStability>();
				}
				catch
				{
					_stormSys = null;
				}
			}
			if (_stormSys != null)
			{
				num = GameMath.Clamp(_stormSys.StormStrength, 0f, 1f) * GameMath.Clamp(vf.StormTintStrength, 0f, 1f);
			}
		}
		_stormTint += (num - _stormTint) * GameMath.Clamp(deltaTime / 3f, 0f, 1f);
		if (num <= 0f && _stormTint < 0.0005f)
		{
			_stormTint = 0f;
		}
	}

	private static void TintTowardRust(Vec3f c, float t)
	{
		float num = 0.299f * c.X + 0.587f * c.Y + 0.114f * c.Z;
		c.X = Lerp(c.X, num * StormRust.X, t);
		c.Y = Lerp(c.Y, num * StormRust.Y, t);
		c.Z = Lerp(c.Z, num * StormRust.Z, t);
	}

	private void ApplyScatterUniforms(IShaderProgram prog)
	{
		VolumetricFogConfig volumetricFog = _getConfig().VolumetricFog;
		prog.UniformMatrix("vf_InvViewProj", _invViewProj);
		if (_toShadowFar != null)
		{
			prog.UniformMatrix("vf_ToShadowSpaceFar", _toShadowFar);
		}
		prog.Uniform("vf_ShadowRayStart", _shadowRayStart);
		prog.Uniform("vf_CameraWorldPos", _camWorldVec3);
		prog.Uniform("vf_SunDir", _frame.SunDirNormalized);
		prog.Uniform("vf_SunLight", _sunLight);
		prog.Uniform("vf_AmbientLight", _ambientLight);
		prog.Uniform("vf_Fade", _fade);
		bool flag = prog != _constantsWrittenTo;
		if (flag)
		{
			prog.Uniform("vf_InvReachLog2", 0.02254211f);
			prog.Uniform("vf_LayerFalloffLog2", 0.36067376f);
			prog.Uniform("vf_ClimateInvSize", 1f / 1024f);
			_constantsWrittenTo = prog;
		}
		float num = GameMath.Clamp(volumetricFog.ForwardScattering, 0f, 0.9f);
		if (flag || num != _pushedPhaseG)
		{
			_phase.Set(0.5f * (1f - num * num), 1f + num * num, 2f * num, 0.5f);
			prog.Uniform("vf_Phase", _phase);
			_pushedPhaseG = num;
		}
		float num2 = Math.Max(0f, volumetricFog.FogStart);
		if (flag || num2 != _pushedFogStart)
		{
			prog.Uniform("vf_FogStart", num2);
			_pushedFogStart = num2;
		}
		int num3 = Math.Clamp(volumetricFog.StepCount, 1, 64);
		int num4 = Math.Clamp(volumetricFog.RoomStepCount, 2, 64);
		if (flag || num3 != _pushedSteps || num4 != _pushedRoomSteps)
		{
			prog.Uniform("vf_StepCount", num3);
			prog.Uniform("vf_InvSteps", 1f / (float)num3);
			prog.Uniform("vf_RoomSteps", num4);
			prog.Uniform("vf_RoomInvSteps", 1f / (float)num4);
			_pushedSteps = num3;
			_pushedRoomSteps = num4;
		}
		float value = ((_shadowRangeFar > 1f) ? _shadowRangeFar : 128f);
		prog.Uniform("vf_MaxRange", value);
		prog.Uniform("vf_RenderRange", _renderRange);
		float num5 = GameMath.Clamp(volumetricFog.OpenLandFog, 0f, 1f);
		prog.Uniform("vf_LandBase", _timeDensity * num5);
		prog.Uniform("vf_LandForest", _timeDensity * (1f - num5));
		int num6 = _capi.World?.SeaLevel ?? 110;
		float num7 = (float)(_camAbsY - (double)num6 - 128.0);
		prog.Uniform("vf_CamAboveTop", num7);
		float num8 = _timeDensity * Math.Max(0f, volumetricFog.MaxFogDepth);
		if (num8 > 1E-05f)
		{
			float num9 = 0.5f * num8;
			prog.Uniform("vf_TauKnee", num9);
			prog.Uniform("vf_TauSpan", num9);
			prog.Uniform("vf_TauSpanInvLog2", 1.442695f / num9);
		}
		else
		{
			prog.Uniform("vf_TauKnee", 1E+09f);
			prog.Uniform("vf_TauSpan", 1f);
			prog.Uniform("vf_TauSpanInvLog2", 1.442695f);
		}
		prog.Uniform("vf_HasClimate", _climateValid ? 1f : 0f);
		_climateOffset.X = (float)((_camAbsX - (double)_climateCenterX) / 1024.0 + 0.5);
		_climateOffset.Y = (float)((_camAbsZ - (double)_climateCenterZ) / 1024.0 + 0.5);
		prog.Uniform("vf_ClimateOffset", _climateOffset);
		float num10 = 0f;
		float num11 = 1f;
		if (_outdoorOn)
		{
			num11 = CoverAt(_camAbsX, _camAbsZ);
			float num12 = (float)Math.Exp((0f - Math.Max(num7, 0f)) / 4f);
			num10 = _timeDensity * (num5 + (1f - num5) * num11) * num12;
		}
		prog.Uniform("vf_FogAtPlayer", num10);
		float num13 = 0f;
		float num14 = 0f;
		if (volumetricFog.NoiseEnabled && _noiseTexId > 0 && _outdoorOn)
		{
			float num15 = SmoothStep(0.15f, 0.4f, num11);
			num13 = num10 * Math.Max(0f, volumetricFog.NoiseStrength) * num15;
			num14 = Math.Max(0f, volumetricFog.NoiseDensity) * num15;
		}
		prog.Uniform("vf_NoiseModAmp", num13);
		prog.Uniform("vf_NoiseSpotDensity", num14);
		if (num13 > 0f || num14 > 0f)
		{
			double num16 = Math.Max(0.25f, volumetricFog.NoiseSize);
			float num17 = 1f / GameMath.Clamp(volumetricFog.NoiseSunStretch, 1f, 8f) - 1f;
			Vec3f sunDirNormalized = _frame.SunDirNormalized;
			AdvanceNoiseOrigin(num16, (double)_capi.ElapsedMilliseconds / 1000.0, sunDirNormalized, num17);
			_noiseOrigin.Set((float)_noiseOX, (float)_noiseOY, (float)_noiseOZ);
			prog.Uniform("vf_NoiseOrigin", _noiseOrigin);
			prog.Uniform("vf_NoiseStretchDir", sunDirNormalized);
			prog.Uniform("vf_NoiseStretchK", num17);
			prog.Uniform("vf_NoiseInvSize", (float)(1.0 / num16));
			prog.Uniform("vf_NoiseRadius", Math.Max(0.5f, volumetricFog.NoiseRadius));
			prog.Uniform("vf_NoiseHeight", Math.Max(1f, volumetricFog.NoiseHeight));
			int num18 = Math.Clamp(volumetricFog.NoiseStepCount, 2, 64);
			prog.Uniform("vf_NoiseSteps", num18);
			prog.Uniform("vf_NoiseInvSteps", 1f / (float)num18);
		}
		prog.Uniform("vf_DebugLand", (SheyderModSystem.Debug && volumetricFog.DebugLandMap) ? 1f : 0f);
		prog.Uniform("vf_DebugRooms", _debugRooms ? 1f : 0f);
		prog.Uniform("vf_OutdoorOn", _outdoorOn ? 1f : 0f);
		prog.Uniform("vf_RoomDensity", _roomDensity);
		prog.Uniform("vf_RoomSunLight", _roomSunLight);
		prog.Uniform("vf_RoomAmbientLight", _roomAmbientLight);
		prog.Uniform("vf_RoomFade", _roomFade);
		prog.Uniform("vf_ShadowBias", 0.0009f * GameMath.Clamp(_frame.SunDirNormalized.Y, 0f, 1f));
		prog.Uniform("vf_HasWaterDepth", (_liquidDepthTexId > 0) ? 1f : 0f);
	}

	private void RenderScatterAndBindFinal(RenderScope scope)
	{
		try
		{
			IShaderProgram engineShader = _capi.Render.GetEngineShader(EnumShaderProgram.Final);
			if (engineShader == null)
			{
				return;
			}
			IShaderProgram shaderProgram = _ctx.Shaders.Get("vfscatter");
			bool flag = FinalHasComposite(engineShader);
			if (!_active || shaderProgram == null || !flag)
			{
				if (!_compositeBound)
				{
					return;
				}
				_compositeBound = false;
				if (flag)
				{
					engineShader.Use();
					try
					{
						engineShader.Uniform("vf_Enabled", 0f);
						return;
					}
					finally
					{
						engineShader.Stop();
					}
				}
				return;
			}
			bool flag2 = RenderScatterPass(shaderProgram);
			engineShader.Use();
			try
			{
				if (flag2)
				{
					engineShader.BindTexture2D("vfScatterTex", _scatterTexId, 6);
					engineShader.BindTexture2D("vfDepthTex", _depthTexId, 7);
					engineShader.BindTexture2D("vfDepthMipTex", _scatterDepthTexId, 10);
					GL.BindSampler(6, 0);
					GL.BindSampler(7, 0);
					GL.BindSampler(10, 0);
					GL.ActiveTexture(TextureUnit.Texture0);
					engineShader.Uniform("vf_Enabled", 1f);
					PushBlurUniforms(engineShader);
					_compositeBound = true;
				}
				else
				{
					engineShader.Uniform("vf_Enabled", 0f);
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
			_capi.Logger.Error("[SheyderMod] VolumetricFog scatter pass failed: " + ex.Message);
			_active = false;
		}
	}

	private bool FinalHasComposite(IShaderProgram finalProg)
	{
		if (finalProg != _finalChecked)
		{
			_finalChecked = finalProg;
			_finalHasComposite = finalProg.HasUniform("vfScatterTex");
			if (!_finalHasComposite)
			{
				_capi.Logger.Warning("[SheyderMod] VolumetricFog: the Final shader has no fog composite (final.fsh replaced by another mod?), staying off.");
			}
		}
		return _finalHasComposite;
	}

	private void PushBlurUniforms(IShaderProgram finalProg)
	{
		float num = GameMath.Clamp(_getConfig().VolumetricFog.Smoothing, 0f, 8f);
		float num2 = (float)Math.Log2(Math.Max(num, 1f));
		double num3 = (double)num + 1.5 * Math.Pow(2.0, Math.Floor(num2) + 1.0);
		float value = (float)Math.Ceiling(Math.Log2(2.0 * num3));
		_blurTexel.X = num / (float)_scatterWidth;
		_blurTexel.Y = num / (float)_scatterHeight;
		_scatterSize.X = _scatterWidth;
		_scatterSize.Y = _scatterHeight;
		finalProg.Uniform("vf_BlurRadius", num);
		finalProg.Uniform("vf_BlurTexel", _blurTexel);
		finalProg.Uniform("vf_BlurLod", num2);
		finalProg.Uniform("vf_BlurEnvLod", value);
		finalProg.Uniform("vf_ScatterSize", _scatterSize);
	}

	private bool RenderScatterPass(IShaderProgram scatterShader)
	{
		EnsureScatterFramebuffer();
		if (_scatterFb == null || _platform == null || _scatterTexId <= 0)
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
		bool flag = GL.IsEnabled(EnableCap.Blend);
		if (_outdoorOn || (SheyderModSystem.Debug && _getConfig().VolumetricFog.DebugLandMap))
		{
			EnsureClimateField();
			EnsureNoiseTexture();
		}
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, _scatterFb.FboId);
		GL.Viewport(0, 0, _scatterWidth, _scatterHeight);
		GL.Disable(EnableCap.Blend);
		scatterShader.Use();
		try
		{
			scatterShader.BindTexture2D("depthTexture", _depthTexId, 0);
			scatterShader.BindTexture2D("shadowMapFar", _shadowFarTexId, 1);
			if (_liquidDepthTexId > 0)
			{
				scatterShader.BindTexture2D("vf_LiquidDepth", _liquidDepthTexId, 2);
			}
			if (_climateTexId > 0)
			{
				scatterShader.BindTexture2D("vf_ClimateTex", _climateTexId, 3);
			}
			if (_noiseTexId > 0)
			{
				scatterShader.BindTexture2D("vf_NoiseTex", _noiseTexId, 4);
			}
			ApplyScatterUniforms(scatterShader);
			VolumetricFogConfig volumetricFog = _getConfig().VolumetricFog;
			bool standard = volumetricFog.StandardColoredGlass && _outdoorOn;
			bool room = volumetricFog.RoomColoredGlass && volumetricFog.RoomsEnabled;
			if (SunShadows != null)
			{
				SunShadows.PushFogUniforms(scatterShader, 6, standard, room, volumetricFog.ColoredGlassSaturation);
			}
			else
			{
				scatterShader.BindTexture2D("vf_GlassTex", 0, 6);
				scatterShader.Uniform("vf_GlassStandard", 0f);
				scatterShader.Uniform("vf_GlassRoom", 0f);
			}
			if (scatterShader is ShaderProgram s)
			{
				_rooms.Push(s, 5, _roomFade > 0.001f && !_debugRooms);
			}
			GL.ActiveTexture(TextureUnit.Texture0);
			_platform.RenderFullscreenTriangle(_screenQuad);
		}
		finally
		{
			scatterShader.Stop();
			_platform.LoadFrameBuffer(EnumFrameBuffer.Primary);
		}
		GL.BindTexture(TextureTarget.Texture2D, _scatterTexId);
		GL.GenerateMipmap(GenerateMipmapTarget.Texture2D);
		GL.BindTexture(TextureTarget.Texture2D, _scatterDepthTexId);
		GL.GenerateMipmap(GenerateMipmapTarget.Texture2D);
		GL.BindTexture(TextureTarget.Texture2D, 0);
		if (flag)
		{
			GL.Enable(EnableCap.Blend);
		}
		return true;
	}

	private void EnsureScatterFramebuffer()
	{
		if (_platform == null)
		{
			_platform = _capi.GetClientPlatformWindows();
		}
		if (_platform == null)
		{
			return;
		}
		List<FrameBufferRef> frameBuffers = _platform.FrameBuffers;
		int num = 0;
		if (frameBuffers == null || num >= frameBuffers.Count || frameBuffers[num] == null)
		{
			return;
		}
		FrameBufferRef frameBufferRef = frameBuffers[num];
		int num2 = Math.Max(1, frameBufferRef.Width / 2);
		int num3 = Math.Max(1, frameBufferRef.Height / 2);
		if (num2 <= 1 || num3 <= 1 || (_scatterFb != null && _scatterWidth == num2 && _scatterHeight == num3))
		{
			return;
		}
		DisposeScatterFramebuffer();
		FrameBufferRef frameBufferRef2 = new FrameBufferRef();
		frameBufferRef2.FboId = GL.GenFramebuffer();
		frameBufferRef2.Width = num2;
		frameBufferRef2.Height = num3;
		frameBufferRef2.ColorTextureIds = new int[2]
		{
			GL.GenTexture(),
			GL.GenTexture()
		};
		FrameBufferRef frameBufferRef3 = frameBufferRef2;
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, frameBufferRef3.FboId);
		AttachMipmappedTarget(frameBufferRef3.ColorTextureIds[0], 0, num2, num3, PixelInternalFormat.Rgba16f, PixelFormat.Rgba);
		AttachMipmappedTarget(frameBufferRef3.ColorTextureIds[1], 1, num2, num3, PixelInternalFormat.R32f, PixelFormat.Red);
		GL.DrawBuffers(2, ScatterDrawBuffers);
		FramebufferErrorCode framebufferErrorCode = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
		if (framebufferErrorCode != FramebufferErrorCode.FramebufferComplete)
		{
			_capi.Logger.Error($"[SheyderMod] VolumetricFog scatter FBO incomplete: {framebufferErrorCode}");
			try
			{
				_platform.DisposeFrameBuffer(frameBufferRef3);
			}
			catch
			{
			}
			_platform.LoadFrameBuffer(EnumFrameBuffer.Primary);
			GL.BindTexture(TextureTarget.Texture2D, 0);
		}
		else
		{
			_scatterFb = frameBufferRef3;
			_scatterTexId = frameBufferRef3.ColorTextureIds[0];
			_scatterDepthTexId = frameBufferRef3.ColorTextureIds[1];
			_scatterWidth = num2;
			_scatterHeight = num3;
			_platform.LoadFrameBuffer(EnumFrameBuffer.Primary);
			GL.BindTexture(TextureTarget.Texture2D, 0);
		}
	}

	private void DisposeScatterFramebuffer()
	{
		if (_scatterFb != null)
		{
			try
			{
				_platform?.DisposeFrameBuffer(_scatterFb);
			}
			catch
			{
			}
			_scatterFb = null;
			_scatterTexId = 0;
			_scatterDepthTexId = 0;
			_scatterWidth = 0;
			_scatterHeight = 0;
		}
	}

	private static void AttachMipmappedTarget(int tex, int attachment, int w, int h, PixelInternalFormat internalFormat, PixelFormat format)
	{
		GL.BindTexture(TextureTarget.Texture2D, tex);
		GL.TexImage2D(TextureTarget.Texture2D, 0, internalFormat, w, h, 0, format, PixelType.Float, IntPtr.Zero);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, 9987);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, 9729);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, 33071);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, 33071);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, (FramebufferAttachment)(36064 + attachment), TextureTarget.Texture2D, tex, 0);
	}

	private float DevastationFade()
	{
		try
		{
			DefaultShaderUniforms defaultShaderUniforms = _capi.Render?.ShaderUniforms;
			if (defaultShaderUniforms == null || defaultShaderUniforms.FogSphereQuantity <= 0)
			{
				return 1f;
			}
			float[] fogSpheres = defaultShaderUniforms.FogSpheres;
			if (fogSpheres == null || fogSpheres.Length < 8)
			{
				return 1f;
			}
			float num = fogSpheres[3] / 1.6f;
			if (!(num > 1f))
			{
				return 1f;
			}
			float num2 = fogSpheres[0];
			float num3 = fogSpheres[1] + 300f;
			float num4 = fogSpheres[2];
			float num5 = (float)Math.Sqrt(num2 * num2 + num3 * num3 + num4 * num4);
			float num6 = GameMath.Clamp(GameMath.Clamp(1f - (num5 - num * 0.5f) / num, 0f, 1f) / 0.15f, 0f, 1f);
			num6 = num6 * num6 * (3f - 2f * num6);
			return 1f - num6;
		}
		catch
		{
			return 1f;
		}
	}

	private bool IsCameraUnderground()
	{
		try
		{
			if (!(_capi.World is ClientMain { EntityPlayer: var entityPlayer }))
			{
				return false;
			}
			Vec3d vec3d = entityPlayer?.CameraPos;
			if (vec3d == null)
			{
				return false;
			}
			int num = (int)vec3d.X;
			int num2 = (int)vec3d.Y;
			int num3 = (int)vec3d.Z;
			long elapsedMilliseconds = _capi.ElapsedMilliseconds;
			if (num == _probeX && num2 == _probeY && num3 == _probeZ && elapsedMilliseconds - _probeMs < 500)
			{
				return _probeUnderground;
			}
			_camBlockPos.Set(num, num2, num3);
			int lightLevel = _capi.World.BlockAccessor.GetLightLevel(_camBlockPos, EnumLightLevelType.OnlySunLight);
			_probeX = num;
			_probeY = num2;
			_probeZ = num3;
			_probeMs = elapsedMilliseconds;
			_probeUnderground = lightLevel < 2;
			return _probeUnderground;
		}
		catch
		{
			return false;
		}
	}

	private void UpdateSunArc()
	{
		long elapsedMilliseconds = _capi.ElapsedMilliseconds;
		if (_sunArcMs != long.MinValue && elapsedMilliseconds - _sunArcMs < 1000)
		{
			return;
		}
		_sunArcMs = elapsedMilliseconds;
		IClientGameCalendar clientGameCalendar = _capi.World?.Calendar;
		EntityPos entityPos = _capi.World?.Player?.Entity?.Pos;
		if (clientGameCalendar == null || entityPos == null)
		{
			return;
		}
		_sunProbePos.Set(entityPos.X, entityPos.Y, entityPos.Z);
		double totalDays = clientGameCalendar.TotalDays;
		float num = -1f;
		for (int i = 0; i <= 48; i++)
		{
			float y = clientGameCalendar.GetSunPosition(_sunProbePos, totalDays - 0.5 + (double)i / 48.0).Y;
			if (y > num)
			{
				num = y;
			}
		}
		_sunPeakSinY = num;
		double num2 = 0.25 / (double)Math.Max(1f, clientGameCalendar.HoursPerDay);
		_sunRising = clientGameCalendar.GetSunPosition(_sunProbePos, totalDays + num2).Y >= clientGameCalendar.GetSunPosition(_sunProbePos, totalDays - num2).Y;
	}

	private void EnsureClimateField()
	{
		long elapsedMilliseconds = _capi.ElapsedMilliseconds;
		int num = (int)Math.Floor(_camAbsX / 32.0) * 32;
		int num2 = (int)Math.Floor(_camAbsZ / 32.0) * 32;
		bool flag = Math.Abs(num - _climateCenterX) >= 64 || Math.Abs(num2 - _climateCenterZ) >= 64;
		if (_climateTexId <= 0 || flag || elapsedMilliseconds - _climateBuiltMs >= 2000)
		{
			_climateCenterX = num;
			_climateCenterZ = num2;
			_climateBuiltMs = elapsedMilliseconds;
			_climateValid = BuildClimateData(num, num2);
			if (_climateTexId <= 0)
			{
				_climateTexId = GL.GenTexture();
				GL.BindTexture(TextureTarget.Texture2D, _climateTexId);
				GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rg16f, 32, 32, 0, PixelFormat.Rg, PixelType.Float, _climateData);
				GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, 9729);
				GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, 9729);
				GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, 33071);
				GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, 33071);
			}
			else
			{
				GL.BindTexture(TextureTarget.Texture2D, _climateTexId);
				GL.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, 32, 32, PixelFormat.Rg, PixelType.Float, _climateData);
			}
			GL.BindTexture(TextureTarget.Texture2D, 0);
		}
	}

	private void EnsureNoiseTexture()
	{
		if (_noiseTexId > 0)
		{
			return;
		}
		byte[] array = new byte[65536];
		new Random(1337).NextBytes(array);
		byte[] array2 = new byte[131072];
		for (int i = 0; i < 256; i++)
		{
			for (int j = 0; j < 256; j++)
			{
				int num = (i * 256 + j) * 2;
				array2[num] = array[i * 256 + j];
				array2[num + 1] = array[((i + 17) & 0xFF) * 256 + ((j + 37) & 0xFF)];
			}
		}
		_noiseTexId = GL.GenTexture();
		GL.BindTexture(TextureTarget.Texture2D, _noiseTexId);
		GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rg8, 256, 256, 0, PixelFormat.Rg, PixelType.UnsignedByte, array2);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, 9729);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, 9729);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, 10497);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, 10497);
		GL.BindTexture(TextureTarget.Texture2D, 0);
	}

	private bool BuildClimateData(int centerX, int centerZ)
	{
		IBlockAccessor blockAccessor = _capi.World?.BlockAccessor;
		if (blockAccessor == null)
		{
			return false;
		}
		int regionSize = blockAccessor.RegionSize;
		if (regionSize <= 0)
		{
			return false;
		}
		int num = 512;
		bool result = false;
		for (int i = 0; i < 32; i++)
		{
			int num2 = centerZ - num + i * 32 + 16;
			for (int j = 0; j < 32; j++)
			{
				int num3 = centerX - num + j * 32 + 16;
				float num4 = 1f;
				float num5 = 0.5f;
				if (num3 >= 0 && num2 >= 0)
				{
					int num6 = num3 / regionSize;
					int num7 = num2 / regionSize;
					IMapRegion mapRegion = blockAccessor.GetMapRegion(num6, num7);
					if (mapRegion != null)
					{
						float fx = (float)(num3 - num6 * regionSize) / (float)regionSize;
						float fz = (float)(num2 - num7 * regionSize) / (float)regionSize;
						bool flag = TryLerpRegionMap(mapRegion.ForestMap, fx, fz, 0, out var value);
						bool flag2 = TryLerpRegionMap(mapRegion.ClimateMap, fx, fz, 8, out var value2) & TryLerpRegionMap(mapRegion.ClimateMap, fx, fz, 16, out var value3);
						if (flag2)
						{
							num5 = value2 / 255f;
							result = true;
						}
						if (flag)
						{
							num4 = TreeCover(value / 255f, num5, flag2 ? (value3 / 255f) : 0.5f);
							result = true;
						}
					}
				}
				int num8 = (i * 32 + j) * 2;
				_climateData[num8] = num4;
				_climateData[num8 + 1] = num5;
			}
		}
		return result;
	}

	private static float TreeCover(float forest, float rain, float temp)
	{
		float num = 1f - rain;
		float num2 = 1f - GameMath.Clamp(2f * (num - 0.5f + 1.5f * Math.Max(temp - 0.6f, 0f)), 0f, 0.8f);
		float num3 = 1f + 3f * Math.Max(0f, rain - 0.75f);
		return GameMath.Clamp(Math.Max(0.0025f, forest * forest) * num2 * num3, 0f, 1f);
	}

	private static bool TryLerpRegionMap(IntDataMap2D? map, float fx, float fz, int shift, out float value)
	{
		value = 0f;
		if (map?.Data == null)
		{
			return false;
		}
		int size = map.Size;
		int topLeftPadding = map.TopLeftPadding;
		int innerSize = map.InnerSize;
		if (innerSize <= 0 || size <= 0 || map.Data.Length < size * size)
		{
			return false;
		}
		int num = size - topLeftPadding - 1;
		float num2 = GameMath.Clamp(fx * (float)innerSize, 0f, num);
		float num3 = GameMath.Clamp(fz * (float)innerSize, 0f, num);
		int num4 = (int)num2;
		int num5 = (int)num3;
		int num6 = Math.Min(num4 + 1, num);
		int num7 = Math.Min(num5 + 1, num);
		float t = num2 - (float)num4;
		float t2 = num3 - (float)num5;
		int[] data = map.Data;
		float a = (data[(num5 + topLeftPadding) * size + num4 + topLeftPadding] >> shift) & 0xFF;
		float b = (data[(num5 + topLeftPadding) * size + num6 + topLeftPadding] >> shift) & 0xFF;
		float a2 = (data[(num7 + topLeftPadding) * size + num4 + topLeftPadding] >> shift) & 0xFF;
		float b2 = (data[(num7 + topLeftPadding) * size + num6 + topLeftPadding] >> shift) & 0xFF;
		value = Lerp(Lerp(a, b, t), Lerp(a2, b2, t), t2);
		return true;
	}

	public void Dispose()
	{
		_capi.Event.BlockChanged -= OnBlockChanged;
		_capi.Event.ChunkDirty -= OnChunkDirty;
		_rooms.Dispose();
		DisposeScatterFramebuffer();
		if (_climateTexId > 0)
		{
			try
			{
				GL.DeleteTexture(_climateTexId);
			}
			catch
			{
			}
			_climateTexId = 0;
		}
		if (_noiseTexId > 0)
		{
			try
			{
				GL.DeleteTexture(_noiseTexId);
			}
			catch
			{
			}
			_noiseTexId = 0;
		}
	}
}
