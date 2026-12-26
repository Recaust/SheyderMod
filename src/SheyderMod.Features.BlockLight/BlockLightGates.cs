using System;
using SheyderMod.Core;

namespace SheyderMod.Features.BlockLight;

internal static class BlockLightGates
{
	private static BlockLightConfig? lastConfig;

	internal static bool DirectionalSun { get; private set; }

	internal static int Range { get; private set; } = 96;

	internal static bool SmoothFaces { get; private set; }

	internal static bool SmoothCross { get; private set; }

	internal static bool SmoothWideShapes { get; private set; }

	internal static bool SmoothEntities { get; private set; }

	internal static bool SmoothInMesh
	{
		get
		{
			if (!SmoothFaces && !SmoothCross)
			{
				return SmoothWideShapes;
			}
			return true;
		}
	}

	internal static float ShadowBrightness { get; private set; } = 0.7f;

	internal static float AmbientFloor { get; private set; } = 0.3f;

	internal static bool BakeLog { get; private set; }

	internal static void Update(BlockLightConfig config)
	{
		lastConfig = config;
		DirectionalSun = config.Enabled && EngineCompat.IsAvailable(ModFeature.BlockLightMesh) && EngineCompat.IsAvailable(ModFeature.BlockLightRelightThread) && EngineCompat.IsAvailable(ModFeature.BlockLightSun);
		SmoothFaces = config.Enabled && EngineCompat.IsAvailable(ModFeature.BlockLightSmoothFaces);
		SmoothCross = config.Enabled && EngineCompat.IsAvailable(ModFeature.BlockLightSmoothCross);
		SmoothWideShapes = config.Enabled && EngineCompat.IsAvailable(ModFeature.BlockLightSmoothWideShapes);
		SmoothEntities = config.Enabled && EngineCompat.IsAvailable(ModFeature.BlockLightSmoothEntities);
		Range = Math.Max(32, config.RangeBlocks);
		ShadowBrightness = Math.Clamp(config.ShadowBrightness, 0f, 1f);
		AmbientFloor = Math.Clamp(config.AmbientFloor, 0f, 1f);
		BakeLog = SheyderModSystem.Debug && config.DebugBakeLog;
	}

	internal static void Refresh()
	{
		if (lastConfig != null)
		{
			Update(lastConfig);
		}
	}

	internal static void Clear()
	{
		lastConfig = null;
		DirectionalSun = false;
		SmoothFaces = false;
		SmoothCross = false;
		SmoothWideShapes = false;
		SmoothEntities = false;
		Range = 96;
		ShadowBrightness = 0.7f;
		AmbientFloor = 0.3f;
		BakeLog = false;
	}
}
