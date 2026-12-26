using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using SheyderMod.Features.DynamicShadows.Casting;
using SheyderMod.Features.DynamicShadows.Scheduling;
using Vintagestory.API.Common;

namespace SheyderMod.Features.DynamicShadows.Diagnostics;

internal sealed class ShadowProfile
{
	internal enum Phase
	{
		Geometry,
		Collect,
		Assign,
		Redraw,
		Entities,
		Pack
	}

	private const int PhaseCount = 6;

	private const double SpikeMs = 8.0;

	private const int MaxSpikeLinesPerSecond = 4;

	private readonly Stopwatch _sw = new Stopwatch();

	private TimeSpan _gcPauseAtStart;

	private readonly double[] _mark = new double[6];

	private readonly double[] _phase = new double[6];

	private readonly double[] _sum = new double[6];

	private readonly double[] _max = new double[6];

	private double _totalSum;

	private double _totalMax;

	private int _frames;

	private int _spikeFrames;

	private int _spikeLines;

	private int _redraws;

	private int _fresh;

	private int _move;

	private int _dirty;

	private int _fluid;

	private long _meshDraws;

	private long _meshFoliage;

	private long _entityDraws;

	private int _meshDrawsMax;

	private int _foliageSkipped;

	private int _solidSkipped;

	private int _rebuilds;

	private int _rebuildLocations;

	private double _rebuildSum;

	private double _rebuildMax;

	private double _captureSum;

	private double _captureMax;

	private double _gcPauseSum;

	private double _gcPauseMax;

	private int _gc0;

	private int _gc1;

	private int _gc2;

	private int _geoBlock;

	private int _geoChunk;

	private int _geoLanded;

	private int _geoAgain;

	private int _geoTimedOut;

	private int _geoEdits;

	private int _geoMarked;

	private int _geoPendingMax;

	private int _entLightsDrawn;

	private int _entLightsKept;

	private int _entLightsStatic;

	private long _entPlayerRate;

	private long _boneUploads;

	private long _itemDraws;

	private long _itemPoses;

	private int _packed;

	private int _packedMax;

	private long _windowStartMs;

	private bool _active;

	private const int TopSources = 5;

	internal System.Func<int, int, int, string>? DescribeBlock;

	private readonly List<KeyValuePair<GeometryChangeTracker.Source, GeometryChangeTracker.SourceTally>> _sourceOrder = new List<KeyValuePair<GeometryChangeTracker.Source, GeometryChangeTracker.SourceTally>>();

	private readonly StringBuilder _sourceLine = new StringBuilder();

	internal static bool LogEnabled { get; set; }

	internal void BeginFrame(bool active)
	{
		if (active && !_active)
		{
			_windowStartMs = 0L;
		}
		_active = active;
		if (active)
		{
			_sw.Restart();
			_gcPauseAtStart = GC.GetTotalPauseDuration();
		}
	}

	internal void Mark(Phase phase)
	{
		if (_active)
		{
			_mark[(int)phase] = _sw.Elapsed.TotalMilliseconds;
		}
	}

	internal void EndFrame(TerrainCaster terrain, EntityCaster entities, ShadowSlots slots, GeometryChangeTracker geometry, int redraws, int lights, int packed, ILogger logger)
	{
		if (!_active)
		{
			return;
		}
		_packed = packed;
		if (packed > _packedMax)
		{
			_packedMax = packed;
		}
		long tickCount = Environment.TickCount64;
		if (_windowStartMs == 0L)
		{
			ResetWindow(tickCount);
		}
		double num = 0.0;
		for (int i = 0; i < 6; i++)
		{
			_phase[i] = _mark[i] - num;
			num = _mark[i];
			_sum[i] += _phase[i];
			if (_phase[i] > _max[i])
			{
				_max[i] = _phase[i];
			}
		}
		double num2 = _mark[5];
		double totalMilliseconds = (GC.GetTotalPauseDuration() - _gcPauseAtStart).TotalMilliseconds;
		double num3 = terrain.CaptureMs + entities.CaptureMs;
		_frames++;
		_totalSum += num2;
		if (num2 > _totalMax)
		{
			_totalMax = num2;
		}
		_captureSum += num3;
		if (num3 > _captureMax)
		{
			_captureMax = num3;
		}
		_gcPauseSum += totalMilliseconds;
		if (totalMilliseconds > _gcPauseMax)
		{
			_gcPauseMax = totalMilliseconds;
		}
		_redraws += redraws;
		_fresh += slots.RdFresh;
		_move += slots.RdMove;
		_dirty += slots.RdDirty;
		_fluid += slots.RdFluid;
		_meshDraws += terrain.MeshDraws;
		_meshFoliage += terrain.MeshDrawsFoliage;
		if (terrain.MeshDraws > _meshDrawsMax)
		{
			_meshDrawsMax = terrain.MeshDraws;
		}
		_foliageSkipped += terrain.FoliageFacesSkipped;
		_solidSkipped += terrain.SolidFacesSkipped;
		_entityDraws += entities.EntityDraws;
		_entLightsDrawn += entities.LightsDrawn;
		_entLightsKept += entities.LightsKept;
		_entPlayerRate += entities.LightsAtPlayerRate;
		_entLightsStatic += entities.LightsStatic;
		_boneUploads += entities.BoneUploads;
		_itemDraws += entities.ItemDraws;
		_itemPoses += entities.ItemPoses;
		if (terrain.IndexRebuilt)
		{
			_rebuilds++;
			_rebuildSum += terrain.IndexMs;
			if (terrain.IndexMs > _rebuildMax)
			{
				_rebuildMax = terrain.IndexMs;
			}
			_rebuildLocations = terrain.IndexLocations;
		}
		_geoBlock += geometry.StatBlockChanges;
		_geoChunk += geometry.StatChunkChanges;
		_geoLanded += geometry.StatLanded;
		_geoAgain += geometry.StatAgain;
		_geoTimedOut += geometry.StatTimedOut;
		_geoEdits += geometry.StatEdits;
		_geoMarked += geometry.StatMarked;
		if (geometry.PendingCount > _geoPendingMax)
		{
			_geoPendingMax = geometry.PendingCount;
		}
		if (num2 > 8.0)
		{
			_spikeFrames++;
			if (_spikeLines < 4)
			{
				_spikeLines++;
				LogSpike(logger, num2, num3, totalMilliseconds, terrain, entities, slots, redraws);
			}
		}
		if (tickCount - _windowStartMs >= 1000)
		{
			LogWindow(logger, lights, slots);
			LogSources(logger, geometry);
			ResetWindow(tickCount);
		}
	}

	private void LogSources(ILogger logger, GeometryChangeTracker geometry)
	{
		Dictionary<GeometryChangeTracker.Source, GeometryChangeTracker.SourceTally> sources = geometry.Sources;
		if (sources.Count == 0)
		{
			return;
		}
		_sourceOrder.Clear();
		_sourceOrder.AddRange(sources);
		_sourceOrder.Sort((KeyValuePair<GeometryChangeTracker.Source, GeometryChangeTracker.SourceTally> a, KeyValuePair<GeometryChangeTracker.Source, GeometryChangeTracker.SourceTally> b) => b.Value.Cubes.CompareTo(a.Value.Cubes));
		_sourceLine.Clear();
		_sourceLine.Append("[SheyderMod] DS dirty sources per second (").Append(sources.Count).Append(" sources, worst ")
			.Append(Math.Min(5, _sourceOrder.Count))
			.Append(" by cubes marked): ");
		for (int num = 0; num < _sourceOrder.Count && num < 5; num++)
		{
			GeometryChangeTracker.Source key = _sourceOrder[num].Key;
			GeometryChangeTracker.SourceTally value = _sourceOrder[num].Value;
			if (num > 0)
			{
				_sourceLine.Append(" | ");
			}
			if (key == GeometryChangeTracker.Overflow)
			{
				_sourceLine.Append("queue overflow (all cubes)");
			}
			else if (key.Block)
			{
				_sourceLine.Append("block ").Append(key.X).Append(',')
					.Append(key.Y)
					.Append(',')
					.Append(key.Z)
					.Append(' ')
					.Append(DescribeBlock?.Invoke(key.X, key.Y, key.Z) ?? "?");
			}
			else
			{
				_sourceLine.Append("chunk ").Append(key.X).Append(',')
					.Append(key.Y)
					.Append(',')
					.Append(key.Z)
					.Append(" (chunk-wide)");
			}
			_sourceLine.Append(": marks ").Append(value.Marks).Append(", cubes ")
				.Append(value.Cubes)
				.Append(" (again ")
				.Append(value.Again)
				.Append(", timeout ")
				.Append(value.TimedOut)
				.Append(')');
		}
		logger.Notification("{0}", _sourceLine.ToString());
		geometry.ClearSources();
	}

	private void LogSpike(ILogger logger, double total, double capture, double gcPause, TerrainCaster terrain, EntityCaster entities, ShadowSlots slots, int redraws)
	{
		string text = (terrain.IndexRebuilt ? $"REBUILD {terrain.IndexMs:F2} ms ({terrain.IndexLocations} locs)" : $"{terrain.IndexMs:F2} ms");
		logger.Notification("[SheyderMod] DS spike {0:F1} ms: geometry {1:F2} | collect {2:F2} | assign {3:F2} | redraw {4:F2} | entities {5:F2} | pack {6:F2}; index {7} | capture {8:F2} ms | GC pause {9:F1} ms; redraws {10} (fresh {11}, move {12}, dirty {13}, fluid {14}), meshdraws {15} (foliage {16}), entity draws {17}, item draws {18} (poses {19})", total, _phase[0], _phase[1], _phase[2], _phase[3], _phase[4], _phase[5], text, capture, gcPause, redraws, slots.RdFresh, slots.RdMove, slots.RdDirty, slots.RdFluid, terrain.MeshDraws, terrain.MeshDrawsFoliage, entities.EntityDraws, entities.ItemDraws, entities.ItemPoses);
	}

	private void LogWindow(ILogger logger, int lights, ShadowSlots slots)
	{
		slots.CountWind(out var none, out var present, out var pending);
		double num = _frames;
		logger.Notification("[SheyderMod] DS profile ({0} f) avg/max ms: geometry {1:F2}/{2:F2} | collect {3:F2}/{4:F2} | assign {5:F2}/{6:F2} | redraw {7:F2}/{8:F2} | entities {9:F2}/{10:F2} | pack {11:F2}/{12:F2} | total {13:F2}/{14:F2}; capture {15:F2}/{16:F2}; GC pause {17:F1} sum/{18:F1} max, collections g0 {19} g1 {20} g2 {21}; {22} spike frames (>{23:F0} ms)", _frames, _sum[0] / num, _max[0], _sum[1] / num, _max[1], _sum[2] / num, _max[2], _sum[3] / num, _max[3], _sum[4] / num, _max[4], _sum[5] / num, _max[5], _totalSum / num, _totalMax, _captureSum / num, _captureMax, _gcPauseSum, _gcPauseMax, GC.CollectionCount(0) - _gc0, GC.CollectionCount(1) - _gc1, GC.CollectionCount(2) - _gc2, _spikeFrames, 8.0);
		logger.Notification("[SheyderMod] DS work per second: redraws {0} (fresh {1}, move {2}, dirty {3}, fluid {4}); meshdraws {5:F0}/f, max {6} (foliage {7:F0}/f), foliage faces culled {8}, solid faces kept {9}; entity draws {10:F0}/f (bone uploads {11:F0}/f; light layers drawn {12}, kept {13}, static drops kept {14}; lights at full rate (player near) {15:F1}/f); item draws {16:F1}/f (poses {17:F1}/f); index rebuilds {18} ({19:F2} ms sum, {20:F2} max, {21} locs); foliage cubes: wind {22}, windless {23}, unmeasured {24}; {25} lights, {26} packed (max {27} of {28})", _redraws, _fresh, _move, _dirty, _fluid, (double)_meshDraws / num, _meshDrawsMax, (double)_meshFoliage / num, _foliageSkipped, _solidSkipped, (double)_entityDraws / num, (double)_boneUploads / num, _entLightsDrawn, _entLightsKept, _entLightsStatic, (double)_entPlayerRate / num, (double)_itemDraws / num, (double)_itemPoses / num, _rebuilds, _rebuildSum, _rebuildMax, _rebuildLocations, present, none, pending, lights, _packed, _packedMax, 384);
		logger.Notification("[SheyderMod] DS geometry per second: changes {0} (block {1}, chunk-wide {2}); landed {3}, again {4}, timed out {5}; cubes marked {6}; caster pool edits {7}; pending max {8}", _geoBlock + _geoChunk, _geoBlock, _geoChunk, _geoLanded, _geoAgain, _geoTimedOut, _geoMarked, _geoEdits, _geoPendingMax);
	}

	private void ResetWindow(long nowMs)
	{
		Array.Clear(_sum);
		Array.Clear(_max);
		_totalSum = (_totalMax = 0.0);
		_frames = (_spikeFrames = (_spikeLines = 0));
		_redraws = (_fresh = (_move = (_dirty = (_fluid = 0))));
		_meshDraws = (_meshFoliage = (_entityDraws = 0L));
		_meshDrawsMax = (_foliageSkipped = (_solidSkipped = 0));
		_rebuilds = (_rebuildLocations = 0);
		_rebuildSum = (_rebuildMax = 0.0);
		_captureSum = (_captureMax = 0.0);
		_gcPauseSum = (_gcPauseMax = 0.0);
		_geoBlock = (_geoChunk = (_geoLanded = (_geoAgain = (_geoTimedOut = (_geoEdits = (_geoMarked = (_geoPendingMax = 0)))))));
		_entLightsDrawn = (_entLightsKept = (_entLightsStatic = 0));
		_entPlayerRate = (_boneUploads = (_itemDraws = (_itemPoses = 0L)));
		_packedMax = 0;
		_gc0 = GC.CollectionCount(0);
		_gc1 = GC.CollectionCount(1);
		_gc2 = GC.CollectionCount(2);
		_windowStartMs = nowMs;
	}
}
