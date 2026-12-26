using System;
using System.Collections.Generic;
using SheyderMod.Features.DynamicShadows.Casting;
using SheyderMod.Features.DynamicShadows.Scheduling;
using SheyderMod.Features.DynamicShadows.Shading;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SheyderMod.Features.DynamicShadows.Diagnostics;

internal sealed class SlotSanityCheck
{
	private const int MaxProblems = 8;

	private const int Quoted = 3;

	private const long ProblemLogIntervalMs = 1000L;

	private const long HeartbeatIntervalMs = 10000L;

	private readonly List<string> _problems = new List<string>();

	private int _frames;

	private int _brokenFrames;

	private long _lastProblemLogMs;

	private long _lastHeartbeatMs;

	internal void Run(ShadowLight[] lights, int count, ShadowSlots slots, CubeTextures targets, LightTable table, Vec3d camPos, ILogger logger, bool heartbeat)
	{
		_problems.Clear();
		slots.Verify(lights, count, targets, _problems, 8);
		table.VerifyPacked(slots, targets, camPos, _problems, 8);
		long tickCount = Environment.TickCount64;
		_frames++;
		if (_problems.Count > 0)
		{
			_brokenFrames++;
			if (tickCount - _lastProblemLogMs >= 1000)
			{
				_lastProblemLogMs = tickCount;
				string text = string.Join("; ", _problems.GetRange(0, Math.Min(3, _problems.Count)));
				logger.Warning("[SheyderMod] DS slot check: {0} problem(s) this frame ({1} lights, {2} packed): {3}", (_problems.Count >= 8) ? $"{8}+" : _problems.Count.ToString(), count, table.Count, text);
			}
		}
		if (_lastHeartbeatMs == 0L)
		{
			_lastHeartbeatMs = tickCount;
		}
		if (tickCount - _lastHeartbeatMs >= 10000)
		{
			if (heartbeat)
			{
				logger.Notification("[SheyderMod] DS slot check: {0} frames checked, {1} with problems; {2} lights, {3} packed.", _frames, _brokenFrames, count, table.Count);
			}
			_frames = (_brokenFrames = 0);
			_lastHeartbeatMs = tickCount;
		}
	}
}
