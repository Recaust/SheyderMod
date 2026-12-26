using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SheyderMod.Core;

public sealed class SunOcclusion(ICoreClientAPI capi)
{
	private readonly ICoreClientAPI _capi = capi;

	private float _visibility = 1f;

	private float _coverage;

	private float _coverageTarget;

	private bool _coverageSeeded;

	private const double SlabHalfHeightFactor = 0.25;

	private const float MinSunElevationSin = 0.02f;

	private const double MaxSlabCrossing = 600.0;

	private const int MaxSamples = 9;

	private const float SmoothingPerSecond = 2.5f;

	private const float RainFadeStart = 0.3f;

	private const float RainFadeInvRange = 3.3333333f;

	private const float RainSampleIntervalSec = 0.25f;

	private const float CoverageSampleIntervalSec = 0.5f;

	private const float CoverageSmoothingPerSecond = 0.5f;

	private const float FlatFogGain = 40f;

	private const int ResolveRetryMs = 2000;

	private const int FailureTolerance = 3;

	private const int ShapeScanIntervalMs = 500;

	private CloudTileGrid? _grid;

	private int _gridModeResolvedFor = -1;

	private int _gridFailures;

	private long _nextResolveMs;

	private bool _loggedGrid;

	private bool _loggedFallback;

	private float _shapeLoMin;

	private float _shapeHiMax;

	private bool _shapeAnyCloud;

	private CloudMapGrid? _shapeGrid;

	private long _nextShapeScanMs;

	private float _rainAccumulator;

	private float _rainOcclusion;

	private float _coverageAccumulator = 0.5f;

	private readonly BlockPos _rainSamplePos = new BlockPos(0, 0, 0);

	public float SunVisibility => _visibility;

	public float SkyCoverage => _coverage;

	public void Update(float deltaTime, Vec3f sunDirWorld)
	{
		UpdateRain(deltaTime);
		UpdateCoverage(deltaTime);
		float num = 1f - ComputeOcclusion(sunDirWorld);
		_visibility += (num - _visibility) * (1f - (float)Math.Exp(-2.5f * deltaTime));
	}

	private void UpdateCoverage(float deltaTime)
	{
		_coverageAccumulator += deltaTime;
		if (_coverageAccumulator >= 0.5f)
		{
			_coverageAccumulator = 0f;
			_coverageTarget = ComputeCoverage();
			if (!_coverageSeeded)
			{
				_coverageSeeded = true;
				_coverage = _coverageTarget;
			}
		}
		_coverage += (_coverageTarget - _coverage) * (1f - (float)Math.Exp(-0.5f * deltaTime));
	}

	private float ComputeCoverage()
	{
		float num = -1f;
		if (_gridFailures < 3)
		{
			try
			{
				num = SampleCloudCover();
			}
			catch (Exception ex)
			{
				OnGridFailure(ex);
			}
		}
		IAmbientManager ambient = _capi.Ambient;
		if (num < 0f)
		{
			num = Math.Clamp(ambient?.BlendedCloudDensity ?? 0f, 0f, 1f);
		}
		float val = Math.Clamp((ambient?.BlendedFlatFogDensity ?? 0f) * 40f, 0f, 1f);
		return Math.Max(Math.Max(num, val), _rainOcclusion);
	}

	private float SampleCloudCover()
	{
		Vec3d vec3d = _capi.World?.Player?.Entity?.CameraPos;
		if (vec3d == null)
		{
			return -1f;
		}
		CloudTileGrid cloudTileGrid = ResolveGrid();
		if (cloudTileGrid == null || !cloudTileGrid.Refresh())
		{
			return -1f;
		}
		double num = (double)cloudTileGrid.TileSize * 0.25;
		double num2 = cloudTileGrid.CloudLayerY - vec3d.Y;
		if (num2 <= 0.0 - num)
		{
			return 0f;
		}
		return cloudTileGrid.CoverageAround(vec3d.X, vec3d.Z, Math.Max(num2, num));
	}

	private float ComputeOcclusion(Vec3f sunDirWorld)
	{
		float num = -1f;
		if (_gridFailures < 3)
		{
			try
			{
				num = SampleCloudRay(sunDirWorld);
			}
			catch (Exception ex)
			{
				OnGridFailure(ex);
			}
		}
		bool flag = num >= 0f;
		LogSourceOnce(flag);
		IAmbientManager ambient = _capi.Ambient;
		if (!flag)
		{
			float num2 = ambient?.BlendedCloudDensity ?? 0f;
			num = Math.Clamp(num2 * num2, 0f, 1f);
		}
		float val = Math.Clamp((ambient?.BlendedFlatFogDensity ?? 0f) * 40f, 0f, 1f);
		return Math.Max(Math.Max(num, val), _rainOcclusion);
	}

	private float SampleCloudRay(Vec3f sunDirWorld)
	{
		float y = sunDirWorld.Y;
		if (y <= 0.02f)
		{
			return -1f;
		}
		Vec3d vec3d = _capi.World?.Player?.Entity?.CameraPos;
		if (vec3d == null)
		{
			return -1f;
		}
		CloudTileGrid cloudTileGrid = ResolveGrid();
		if (cloudTileGrid == null || !cloudTileGrid.Refresh())
		{
			return -1f;
		}
		double num = (double)cloudTileGrid.TileSize * 0.25;
		double num2 = cloudTileGrid.CloudLayerY - vec3d.Y;
		if (num2 <= 0.0 - num)
		{
			return 0f;
		}
		double num3 = Math.Max((num2 - num) / (double)y, 0.0);
		double num4 = Math.Min((num2 + num) / (double)y - num3, 600.0);
		if (num4 <= 0.0)
		{
			return -1f;
		}
		int num5 = Math.Min((int)(num4 / (double)cloudTileGrid.TileSize) + 1, 9);
		double num6 = num4 / (double)num5;
		double num7 = num3 + num6 * 0.5;
		float num8 = 0f;
		int num9 = 0;
		int num10 = 0;
		while (num10 < num5)
		{
			float num11 = cloudTileGrid.OcclusionAtWorld(vec3d.X + (double)sunDirWorld.X * num7, vec3d.Z + (double)sunDirWorld.Z * num7);
			if (!(num11 < 0f))
			{
				num8 += num11;
				num9++;
			}
			num10++;
			num7 += num6;
		}
		if (num9 <= 0)
		{
			return -1f;
		}
		return num8 / (float)num9;
	}

	public bool TryGetCloudMap(out CloudMapState state)
	{
		state = default;
		if (_gridFailures >= 3)
		{
			return false;
		}
		try
		{
			if (!(ResolveGrid() is CloudMapGrid cloudMapGrid) || !cloudMapGrid.Refresh() || cloudMapGrid.TextureMap <= 0)
			{
				return false;
			}
			long elapsedMilliseconds = _capi.ElapsedMilliseconds;
			if (cloudMapGrid != _shapeGrid || elapsedMilliseconds >= _nextShapeScanMs)
			{
				cloudMapGrid.ScanShape(out _shapeLoMin, out _shapeHiMax, out _shapeAnyCloud);
				_shapeGrid = cloudMapGrid;
				_nextShapeScanMs = elapsedMilliseconds + 500;
			}
			cloudMapGrid.GridOrigin(out var x, out var z);
			state = new CloudMapState
			{
				TextureId = cloudMapGrid.TextureMap,
				TileSize = cloudMapGrid.TileSize,
				GridOriginX = x,
				GridOriginZ = z,
				DeckY = cloudMapGrid.CloudLayerY,
				LoMin = _shapeLoMin,
				HiMax = _shapeHiMax,
				AnyCloud = _shapeAnyCloud
			};
			return true;
		}
		catch (Exception ex)
		{
			OnGridFailure(ex);
			return false;
		}
	}

	private void UpdateRain(float deltaTime)
	{
		_rainAccumulator += deltaTime;
		if (_rainAccumulator < 0.25f)
		{
			return;
		}
		_rainAccumulator = 0f;
		try
		{
			EntityPlayer entityPlayer = _capi.World?.Player?.Entity;
			if (entityPlayer != null)
			{
				_rainSamplePos.Set((int)entityPlayer.Pos.X, (int)entityPlayer.Pos.Y, (int)entityPlayer.Pos.Z);
				ClimateCondition climateCondition = _capi.World?.BlockAccessor.GetClimateAt(_rainSamplePos);
				if (climateCondition != null)
				{
					_rainOcclusion = GameMath.Clamp((climateCondition.Rainfall - 0.3f) * 3.3333333f, 0f, 1f);
				}
			}
		}
		catch
		{
		}
	}

	private CloudTileGrid? ResolveGrid()
	{
		int num = _capi.Settings.Int.Get("cloudRenderMode", 0);
		if (num != _gridModeResolvedFor)
		{
			_gridModeResolvedFor = num;
			_grid = null;
			_gridFailures = 0;
			_nextResolveMs = 0L;
			_loggedGrid = (_loggedFallback = false);
		}
		if (_grid != null)
		{
			return _grid;
		}
		if (num != 1 && num != 2)
		{
			return null;
		}
		long elapsedMilliseconds = _capi.ElapsedMilliseconds;
		if (elapsedMilliseconds < _nextResolveMs)
		{
			return null;
		}
		_nextResolveMs = elapsedMilliseconds + 2000;
		try
		{
			_grid = ((num == 1) ? ((CloudTileGrid)CloudMapGrid.TryCreate(_capi)) : ((CloudTileGrid)LegacyCloudGrid.TryCreate(_capi)));
		}
		catch (Exception ex)
		{
			OnGridFailure(ex);
		}
		return _grid;
	}

	private void OnGridFailure(Exception ex)
	{
		_grid = null;
		if (++_gridFailures >= 3)
		{
			_capi.Logger.Error($"[SheyderMod] Sun occlusion: cloud tile grid failed {3}x ({ex.Message}) — staying on the global weather density.");
		}
	}

	private void LogSourceOnce(bool usingGrid)
	{
		if (usingGrid)
		{
			if (!_loggedGrid)
			{
				_loggedGrid = true;
				if (SheyderModSystem.Debug)
				{
					_capi.Logger.Notification("[SheyderMod] Sun occlusion: sampling the cloud tile grid along the sun ray.");
				}
			}
		}
		else if (!_loggedFallback)
		{
			_loggedFallback = true;
			if (SheyderModSystem.Debug)
			{
				_capi.Logger.Notification("[SheyderMod] Sun occlusion: no cloud tile grid — using the global weather density.");
			}
		}
	}
}
