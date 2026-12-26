namespace SheyderMod.Core;

public readonly struct SlotView(string featureId, string detail, bool gpuTracked, double gpuMs, double cpuMs)
{
	public readonly string FeatureId = featureId;

	public readonly string Detail = detail;

	public readonly bool GpuTracked = gpuTracked;

	public readonly double GpuMs = gpuMs;

	public readonly double CpuMs = cpuMs;
}
