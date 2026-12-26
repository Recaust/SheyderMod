using System.Diagnostics;
using Vintagestory.API.Common;

namespace SheyderMod.Features.BlockLight.Bake;

internal sealed class SunBakeStats
{
	internal int ChunkX;

	internal int ChunkZ;

	internal string? Skipped;

	internal double ShadowMs;

	internal double FloorsMs;

	internal double RaysMs;

	internal double SpillMs;

	internal double PublishMs;

	internal double TotalMs;

	internal int BandTop;

	internal long Tested;

	internal long LitByRay;

	internal long UnderVegetation;

	internal long InShadowBand;

	internal long SkippedUnderCover;

	internal long SunRays;

	internal long CornerRays;

	internal long SkyRays;

	internal long Steps;

	private long _columnStart;

	private long _mark;

	private int _passColumns;

	private int _passSkipped;

	private long _passStart;

	private double _passMs;

	private double _passMaxMs;

	private int _passMaxX;

	private int _passMaxZ;

	private long _passTested;

	private long _passUnderVegetation;

	private long _passInShadowBand;

	private long _passSkippedUnderCover;

	private long _passSunRays;

	private long _passCornerRays;

	private long _passSkyRays;

	private long _passSteps;

	internal void BeginColumn(int chunkX, int chunkZ)
	{
		ChunkX = chunkX;
		ChunkZ = chunkZ;
		Skipped = null;
		ShadowMs = (FloorsMs = (RaysMs = (SpillMs = (PublishMs = (TotalMs = 0.0)))));
		BandTop = -1;
		Tested = (LitByRay = (UnderVegetation = (InShadowBand = (SkippedUnderCover = 0L))));
		SunRays = (CornerRays = (SkyRays = (Steps = 0L)));
		_columnStart = (_mark = Stopwatch.GetTimestamp());
		if (_passColumns == 0)
		{
			_passStart = _columnStart;
		}
	}

	internal double Lap()
	{
		long timestamp = Stopwatch.GetTimestamp();
		double result = ToMs(timestamp - _mark);
		_mark = timestamp;
		return result;
	}

	internal void EndColumn(ILogger logger)
	{
		TotalMs = ToMs(Stopwatch.GetTimestamp() - _columnStart);
		_passColumns++;
		_passMs += TotalMs;
		if (TotalMs > _passMaxMs)
		{
			_passMaxMs = TotalMs;
			_passMaxX = ChunkX;
			_passMaxZ = ChunkZ;
		}
		if (Skipped != null)
		{
			_passSkipped++;
			logger.Notification("[SheyderMod] BlockLight bake {0}/{1}: {2:F2} ms ({3})", ChunkX, ChunkZ, TotalMs, Skipped);
			return;
		}
		_passTested += Tested;
		_passUnderVegetation += UnderVegetation;
		_passInShadowBand += InShadowBand;
		_passSkippedUnderCover += SkippedUnderCover;
		_passSunRays += SunRays;
		_passCornerRays += CornerRays;
		_passSkyRays += SkyRays;
		_passSteps += Steps;
		logger.Notification("[SheyderMod] BlockLight bake {0}/{1}: {2:F2} ms (shadow {3:F2} | floors {4:F2} | rays {5:F2} | spill {6:F2} | publish {7:F2}); band top y{8}, tested {9} (lit {10}, under vegetation {11}, in shadow band {12}), skipped under cover {13}; rays sun {14}, corner {15}, sky {16}; steps {17}", ChunkX, ChunkZ, TotalMs, ShadowMs, FloorsMs, RaysMs, SpillMs, PublishMs, BandTop, Tested, LitByRay, UnderVegetation, InShadowBand, SkippedUnderCover, SunRays, CornerRays, SkyRays, Steps);
	}

	internal void EndPass(ILogger logger)
	{
		if (_passColumns != 0)
		{
			double num = ToMs(Stopwatch.GetTimestamp() - _passStart);
			logger.Notification("[SheyderMod] BlockLight bake pass: {0} columns ({1} skipped) in {2:F0} ms wall, {3:F1} ms baking (avg {4:F2}, max {5:F2} at {6}/{7}); tested {8}, under vegetation {9} ({10:F0}%), in shadow band {11} ({12:F0}%), skipped under cover {13}; rays sun {14}, corner {15}, sky {16}; steps {17}", _passColumns, _passSkipped, num, _passMs, _passMs / (double)_passColumns, _passMaxMs, _passMaxX, _passMaxZ, _passTested, _passUnderVegetation, Percent(_passUnderVegetation, _passTested), _passInShadowBand, Percent(_passInShadowBand, _passTested), _passSkippedUnderCover, _passSunRays, _passCornerRays, _passSkyRays, _passSteps);
			_passColumns = (_passSkipped = 0);
			_passMs = (_passMaxMs = 0.0);
			_passTested = (_passUnderVegetation = (_passInShadowBand = (_passSkippedUnderCover = 0L)));
			_passSunRays = (_passCornerRays = (_passSkyRays = (_passSteps = 0L)));
		}
	}

	private static double ToMs(long ticks)
	{
		return (double)ticks * 1000.0 / (double)Stopwatch.Frequency;
	}

	private static double Percent(long part, long whole)
	{
		if (whole <= 0)
		{
			return 0.0;
		}
		return 100.0 * (double)part / (double)whole;
	}
}
