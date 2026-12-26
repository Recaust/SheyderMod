using System;
using SheyderMod.Core;
using Vintagestory.API.Client;

namespace SheyderMod.Gui;

public class ProfilerSettingsPage : GuiInterface
{
	public override string EffectName => "PO";

	public override string Description => "Debug performance overlay. Shows, per feature, how much GPU time (and CPU submit time) it spends each frame, measured with GL timer queries at the render/post choke points. Pass-owning features (Deferred, Dynamic Shadows, Water SSR, Mech Shadows, GTAO, Bloom, Volumetric Fog) report real GPU time; the uniform-only effects report CPU submit only, as their GPU cost lives inside the engine's own terrain shaders.";

	public override bool Enabled
	{
		get
		{
			return _cfg.Profiler.Enabled;
		}
		set
		{
			_cfg.Profiler.Enabled = value;
			_onChanged(_cfg);
		}
	}

	public ProfilerSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
	}

	protected override void ResetToDefaults()
	{
		_cfg.Profiler = new ProfilerConfig();
		_onChanged(_cfg);
	}
}
