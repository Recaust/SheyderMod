using System;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Core;

public sealed class Provider(ICoreClientAPI api)
{
	private readonly ICoreClientAPI _capi = api;

	private readonly Vec3f _sunPosition3D = new Vec3f();

	private readonly Vec3f _sunDirNormalized = new Vec3f(0f, 1f, 0f);

	private readonly Vec3f _eyeOffset = new Vec3f();

	private float _sunElevationSin = 0.4f;

	private bool _cameraInWater;

	private bool _playerUnderground;

	private const float UndergroundSunLight = 3f;

	private float _dropShadowIntensity;

	private float _shadowRangeFar;

	private readonly SunOcclusion _sunOcclusion = new SunOcclusion(api);

	private long _lastFrameToken = -1L;

	public Vec3f SunPosition3D => _sunPosition3D;

	public Vec3f SunDirNormalized => _sunDirNormalized;

	public Vec3f EyeOffset => _eyeOffset;

	public float SunElevationSin => _sunElevationSin;

	public float SunVisibility => _sunOcclusion.SunVisibility;

	public float SkyCoverage => _sunOcclusion.SkyCoverage;

	public bool CameraInWater => _cameraInWater;

	public bool PlayerUnderground => _playerUnderground;

	public float DropShadowIntensity => _dropShadowIntensity;

	public float ShadowRangeFar => _shadowRangeFar;

	public bool TryGetCloudMap(out CloudMapState state)
	{
		return _sunOcclusion.TryGetCloudMap(out state);
	}

	public void EnsureUpdated(float deltaTime)
	{
		long inWorldEllapsedMilliseconds = _capi.InWorldEllapsedMilliseconds;
		if (inWorldEllapsedMilliseconds != _lastFrameToken)
		{
			_lastFrameToken = inWorldEllapsedMilliseconds;
			UpdateSun();
			UpdateEyeOffset();
			UpdateCameraInWater();
			UpdatePlayerUnderground();
			_sunOcclusion.Update(deltaTime, _sunDirNormalized);
		}
	}

	private void UpdateSun()
	{
		try
		{
			Vec3f vec3f = _capi.Render?.ShaderUniforms?.SunPosition3D;
			if (vec3f != null)
			{
				_sunPosition3D.Set(vec3f.X, vec3f.Y, vec3f.Z);
				float num = (float)Math.Sqrt(vec3f.X * vec3f.X + vec3f.Y * vec3f.Y + vec3f.Z * vec3f.Z);
				if (num > 1E-06f)
				{
					float num2 = 1f / num;
					_sunDirNormalized.Set(vec3f.X * num2, vec3f.Y * num2, vec3f.Z * num2);
				}
			}
			Vec3f vec3f2 = _capi.World?.Calendar?.SunPositionNormalized;
			if (vec3f2 != null)
			{
				_sunElevationSin = vec3f2.Y;
			}
			DefaultShaderUniforms defaultShaderUniforms = _capi.Render?.ShaderUniforms;
			if (defaultShaderUniforms != null)
			{
				_dropShadowIntensity = defaultShaderUniforms.DropShadowIntensity;
				_shadowRangeFar = defaultShaderUniforms.ShadowRangeFar;
			}
		}
		catch
		{
		}
	}

	private void UpdateEyeOffset()
	{
		Vec3d vec3d = _capi.World?.Player?.Entity?.LocalEyePos;
		if (vec3d != null)
		{
			_eyeOffset.X = (float)vec3d.X;
			_eyeOffset.Y = (float)vec3d.Y;
			_eyeOffset.Z = (float)vec3d.Z;
		}
	}

	private void UpdateCameraInWater()
	{
		try
		{
			_cameraInWater = _capi.World is ClientMain { playerProperties: not null } clientMain && clientMain.playerProperties.EyesInWaterDepth >= 0.1f;
		}
		catch
		{
			_cameraInWater = false;
		}
	}

	private void UpdatePlayerUnderground()
	{
		try
		{
			_playerUnderground = _capi.World is ClientMain { playerProperties: not null } clientMain && clientMain.playerProperties.sunSlight <= 3f;
		}
		catch
		{
			_playerUnderground = false;
		}
	}
}
