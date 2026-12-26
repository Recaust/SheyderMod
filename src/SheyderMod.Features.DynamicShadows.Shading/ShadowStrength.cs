using System;

namespace SheyderMod.Features.DynamicShadows.Shading;

internal sealed class ShadowStrength
{
	private float _cave;

	private bool _started;

	internal float Dynamic { get; private set; } = 0.75f;

	internal float Placed { get; private set; } = 0.75f;

	internal void Update(DynamicShadowsConfig cfg, bool underground, float deltaTime)
	{
		float num = ((cfg.CustomCaveShadowStrength & underground) ? 1f : 0f);
		if (!_started || cfg.CaveFadeSeconds <= 0f)
		{
			_cave = num;
		}
		else
		{
			float num2 = Math.Max(0f, deltaTime) / cfg.CaveFadeSeconds;
			_cave = ((_cave < num) ? Math.Min(num, _cave + num2) : Math.Max(num, _cave - num2));
		}
		_started = true;
		float t = _cave * _cave * (3f - 2f * _cave);
		Dynamic = Lerp(Math.Clamp(cfg.Strength, 0f, 1f), Math.Clamp(cfg.CaveStrength, 0f, 1f), t);
		Placed = Lerp(Math.Clamp(cfg.PlacedStrength, 0f, 1f), Math.Clamp(cfg.CavePlacedStrength, 0f, 1f), t);
	}

	private static float Lerp(float a, float b, float t)
	{
		return a + (b - a) * t;
	}
}
