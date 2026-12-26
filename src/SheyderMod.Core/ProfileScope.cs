using System;

namespace SheyderMod.Core;

public readonly struct ProfileScope : IDisposable
{
	private readonly FeatureProfiler.Slot? _slot;

	private readonly int _ring;

	private readonly long _cpuStartTicks;

	private readonly long _token;

	internal ProfileScope(FeatureProfiler.Slot slot, int ring, long cpuStartTicks, long token)
	{
		_slot = slot;
		_ring = ring;
		_cpuStartTicks = cpuStartTicks;
		_token = token;
	}

	public void Dispose()
	{
		_slot?.End(_ring, _cpuStartTicks, _token);
	}
}
