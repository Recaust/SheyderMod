using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

namespace SheyderMod.Features.SpecularMapping;

public sealed class SpecularFeature : IModFeature, IDisposable, IUniformSource
{
	private readonly ICoreClientAPI _capi;

	private readonly Func<ConfigLoader> _getConfig;

	private readonly SpecularAtlasBuilder _atlas;

	private ModSystemFpHands? _fpHands;

	private readonly Vec3f _cameraPos = new Vec3f();

	private bool _prevEnabled;

	private bool _builtFactoryFirst;

	private float _strength;

	private float _lampStrength;

	private const float SunFadeLowY = 0f;

	private const float SunFadeHighY = 0.3f;

	private static readonly EnumShaderProgram[] NoTargets = Array.Empty<EnumShaderProgram>();

	internal float LampStrength => _lampStrength;

	public string Id => "specular";

	public GuiInterface? Page => null;

	public EnumShaderProgram[] Targets => NoTargets;

	public SpecularFeature(ICoreClientAPI api, Func<ConfigLoader> getConfig)
	{
		_capi = api;
		_getConfig = getConfig;
		_atlas = new SpecularAtlasBuilder(api);
		_prevEnabled = getConfig().Specular.Enabled;
	}

	public bool IsEnabled(ConfigLoader c)
	{
		return c.Specular.Enabled;
	}

	public void Register(ModContext ctx)
	{
		_fpHands = ctx.Api.ModLoader.GetModSystem<ModSystemFpHands>();
		SpecularBindPatch.PublishStatics(_getConfig().Specular.BloomScale);
		ctx.Api.Event.BlockTexturesLoaded += OnBlockTexturesLoaded;
		ctx.Api.Event.ReloadShader += OnReloadShader;
	}

	public void OnConfigChanged(ConfigLoader c)
	{
		SpecularBindPatch.PublishStatics(c.Specular.BloomScale);
	}

	public void Dispose()
	{
		_capi.Event.BlockTexturesLoaded -= OnBlockTexturesLoaded;
		_capi.Event.ReloadShader -= OnReloadShader;
		Disarm();
		SpecularBindPatch.Reset();
	}

	private bool OnReloadShader()
	{
		if (SpecularBindPatch.Active || _strength > 0f || _lampStrength > 0f)
		{
			TrackPrograms();
		}
		else
		{
			SpecularBindPatch.Untrack();
		}
		return true;
	}

	private void OnBlockTexturesLoaded()
	{
		Disarm();
		if (_getConfig().Specular.Enabled)
		{
			Arm();
		}
	}

	private void Arm()
	{
		if (EngineCompat.IsAvailable(ModFeature.Specular))
		{
			_builtFactoryFirst = _getConfig().Specular.PrioritizeFactoryMaps;
			_atlas.Build(_builtFactoryFirst);
			SpecularBindPatch.Active = _atlas.Built;
		}
	}

	private void Disarm()
	{
		SpecularBindPatch.Active = false;
		_atlas.Unload();
	}

	public void WriteStatic(IShaderProgram prog, EnumShaderProgram which, Provider frame)
	{
	}

	public void WritePerFrame(IShaderProgram prog, EnumShaderProgram which, Provider frame, float envelope)
	{
	}

	public void PrepareFrame(float dt, Provider frame, float envelope)
	{
		ConfigLoader configLoader = _getConfig();
		SpecularConfig specular = configLoader.Specular;
		if (specular.Enabled && !_prevEnabled)
		{
			Arm();
		}
		else if (!specular.Enabled && envelope <= 0f && _atlas.Built)
		{
			Disarm();
		}
		_prevEnabled = specular.Enabled;
		if (specular.Enabled && _atlas.Built && specular.PrioritizeFactoryMaps != _builtFactoryFirst)
		{
			Disarm();
			Arm();
		}
		if (SpecularBindPatch.Active)
		{
			_atlas.MirrorLateInserts();
		}
		_strength = (_lampStrength = 0f);
		if (SpecularBindPatch.Active && !frame.CameraInWater)
		{
			_strength = envelope * specular.Strength * Smoothstep(0f, 0.3f, frame.SunPosition3D.Y) * frame.SunVisibility;
			if (configLoader.DynamicShadows.Enabled && configLoader.Deferred.Usable)
			{
				_lampStrength = envelope * Math.Max(0f, specular.LampStrength);
			}
		}
		UpdateCameraPos(frame);
		TrackPrograms();
		float mapOn = ((_strength > 0f || _lampStrength > 0f) ? 1f : 0f);
		SpecularBindPatch.PublishFrame(_strength, mapOn, _cameraPos, frame.SunPosition3D);
	}

	private void TrackPrograms()
	{
		SpecularBindPatch.Track(0, Engine(EnumShaderProgram.Chunkopaque));
		SpecularBindPatch.Track(1, Engine(EnumShaderProgram.Chunktopsoil));
		SpecularBindPatch.Track(2, Engine(EnumShaderProgram.Entityanimated));
		SpecularBindPatch.Track(3, Engine(EnumShaderProgram.Standard));
		SpecularBindPatch.Track(4, _fpHands?.fpModeHandShader as ShaderProgramBase);
		SpecularBindPatch.Track(5, _fpHands?.fpModeItemShader as ShaderProgramBase);
	}

	private ShaderProgramBase? Engine(EnumShaderProgram which)
	{
		return _capi.Render.GetEngineShader(which) as ShaderProgramBase;
	}

	private void UpdateCameraPos(Provider frame)
	{
		float[] cameraMatrixOriginf = _capi.Render.CameraMatrixOriginf;
		if (cameraMatrixOriginf == null)
		{
			Vec3f eyeOffset = frame.EyeOffset;
			_cameraPos.Set(eyeOffset.X, eyeOffset.Y, eyeOffset.Z);
			return;
		}
		float num = cameraMatrixOriginf[12];
		float num2 = cameraMatrixOriginf[13];
		float num3 = cameraMatrixOriginf[14];
		_cameraPos.X = 0f - (cameraMatrixOriginf[0] * num + cameraMatrixOriginf[1] * num2 + cameraMatrixOriginf[2] * num3);
		_cameraPos.Y = 0f - (cameraMatrixOriginf[4] * num + cameraMatrixOriginf[5] * num2 + cameraMatrixOriginf[6] * num3);
		_cameraPos.Z = 0f - (cameraMatrixOriginf[8] * num + cameraMatrixOriginf[9] * num2 + cameraMatrixOriginf[10] * num3);
	}

	public void PushDeferredUniforms(IShaderProgram prog)
	{
		prog.Uniform("specularStrength", _strength);
		prog.Uniform("sm_eyeOffset", _cameraPos);
		prog.Uniform("sm_BloomScale", _getConfig().Specular.BloomScale);
	}

	private static float Smoothstep(float edge0, float edge1, float x)
	{
		float num = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
		return num * num * (3f - 2f * num);
	}
}
