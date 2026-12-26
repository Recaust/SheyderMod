using System;
using System.Collections.Generic;
using System.Diagnostics;
using OpenTK.Graphics.OpenGL;
using Vintagestory.API.Client;

namespace SheyderMod.Core;

public sealed class FeatureProfiler : IDisposable
{
	internal sealed class Slot
	{
		public readonly string Key;

		public readonly string FeatureId;

		public readonly string Detail;

		public readonly bool GpuTracked;

		public double GpuMs;

		public double CpuMs;

		public long LastToken = long.MinValue;

		private int[]? _startQ;

		private int[]? _endQ;

		private readonly bool[] _pending = new bool[4];

		public Slot(string key, string featureId, string detail, bool gpuTracked)
		{
			Key = key;
			FeatureId = featureId;
			Detail = detail;
			GpuTracked = gpuTracked;
		}

		public void BeginGpu(int ring)
		{
			if (GpuTracked)
			{
				EnsureQueries();
				GL.QueryCounter(_startQ[ring], QueryCounterTarget.Timestamp);
			}
		}

		public void End(int ring, long cpuStartTicks, long token)
		{
			if (GpuTracked)
			{
				GL.QueryCounter(_endQ[ring], QueryCounterTarget.Timestamp);
				_pending[ring] = true;
			}
			double sample = (double)(Stopwatch.GetTimestamp() - cpuStartTicks) * 1000.0 / (double)Stopwatch.Frequency;
			CpuMs = Ema(CpuMs, sample);
			LastToken = token;
		}

		public void Harvest(int ring)
		{
			if (!GpuTracked || !_pending[ring])
			{
				return;
			}
			_pending[ring] = false;
			GL.GetQueryObject(_endQ[ring], GetQueryObjectParam.QueryResultAvailable, out int @params);
			if (@params != 0)
			{
				GL.GetQueryObject(_startQ[ring], GetQueryObjectParam.QueryResult, out long params2);
				GL.GetQueryObject(_endQ[ring], GetQueryObjectParam.QueryResult, out long params3);
				double num = (double)(params3 - params2) / 1000000.0;
				if (num >= 0.0)
				{
					GpuMs = Ema(GpuMs, num);
				}
			}
		}

		private void EnsureQueries()
		{
			if (_startQ == null)
			{
				_startQ = new int[4];
				_endQ = new int[4];
				GL.GenQueries(4, _startQ);
				GL.GenQueries(4, _endQ);
			}
		}

		public void DeleteQueries()
		{
			if (_startQ != null)
			{
				GL.DeleteQueries(4, _startQ);
				_startQ = null;
			}
			if (_endQ != null)
			{
				GL.DeleteQueries(4, _endQ);
				_endQ = null;
			}
		}
	}

	private const int RingFrames = 4;

	private const double SampleWeight = 0.1;

	private const long IdleMs = 750L;

	private readonly ICoreClientAPI _capi;

	private readonly Func<ConfigLoader> _config;

	private readonly Dictionary<string, Slot> _slots = new Dictionary<string, Slot>();

	private readonly List<Slot> _slotList = new List<Slot>();

	private int _writeIdx;

	private long _frameToken = -1L;

	public bool Active { get; private set; }

	public long FrameToken => _frameToken;

	public FeatureProfiler(ICoreClientAPI capi, Func<ConfigLoader> config)
	{
		_capi = capi;
		_config = config;
	}

	public void DefineSlot(string key, string featureId, string detail, bool gpuTracked)
	{
		if (!_slots.ContainsKey(key))
		{
			Slot slot = new Slot(key, featureId, detail, gpuTracked);
			_slots[key] = slot;
			_slotList.Add(slot);
		}
	}

	public void BeginFrame()
	{
		long inWorldEllapsedMilliseconds = _capi.InWorldEllapsedMilliseconds;
		if (inWorldEllapsedMilliseconds != _frameToken)
		{
			_frameToken = inWorldEllapsedMilliseconds;
			Active = SheyderModSystem.Debug && _config().Profiler.Enabled;
			_writeIdx = (_writeIdx + 1) % 4;
			for (int i = 0; i < _slotList.Count; i++)
			{
				_slotList[i].Harvest(_writeIdx);
			}
		}
	}

	public ProfileScope Measure(string key)
	{
		if (!Active)
		{
			return default;
		}
		if (!_slots.TryGetValue(key, out Slot value))
		{
			return default;
		}
		value.BeginGpu(_writeIdx);
		return new ProfileScope(value, _writeIdx, Stopwatch.GetTimestamp(), _frameToken);
	}

	public List<SlotView> Snapshot()
	{
		List<SlotView> list = new List<SlotView>(_slotList.Count);
		for (int i = 0; i < _slotList.Count; i++)
		{
			Slot slot = _slotList[i];
			bool flag = _frameToken - slot.LastToken > 750;
			list.Add(new SlotView(slot.FeatureId, slot.Detail, slot.GpuTracked, flag ? 0.0 : slot.GpuMs, flag ? 0.0 : slot.CpuMs));
		}
		return list;
	}

	public void Dispose()
	{
		try
		{
			for (int i = 0; i < _slotList.Count; i++)
			{
				_slotList[i].DeleteQueries();
			}
		}
		catch
		{
		}
		_slots.Clear();
		_slotList.Clear();
	}

	private static double Ema(double current, double sample)
	{
		if (!(current <= 0.0))
		{
			return current + (sample - current) * 0.1;
		}
		return sample;
	}
}
