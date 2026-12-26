using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.Deferred;

public class DeferredSettingsPage : GuiInterface
{
	public override string EffectName => "Deferred";

	public override string? Description => "Deferred Lighting method. Applys lighting in a unified step resulting in a significant performance improvement where there is much overdraw like in woods.Is needed for other features such as Dynamic Shadows, Cloud Shadows, Sun Shadows and Shadow Color";

	private static bool SsaoOn => ClientSettings.SSAOQuality > 0;

	public override bool Enabled
	{
		get
		{
			if (_cfg.Deferred.Usable)
			{
				return SsaoOn;
			}
			return false;
		}
		set
		{
			if (!ConflictReport.TerrainConflict)
			{
				_cfg.Deferred.Enabled = value && SsaoOn;
				_onChanged(_cfg);
			}
		}
	}

	public DeferredSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	protected override void ResetToDefaults()
	{
		_cfg.Deferred = new DeferredConfig();
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		if (SheyderModSystem.Debug)
		{
			y = Toggle(c, y, "Debug (raw albedo)", _cfg.Deferred.Debug, (bool on) =>
			{
				_cfg.Deferred.Debug = on;
				_onChanged(_cfg);
			});
			y = Toggle(c, y, "Debug (baked block light)", _cfg.Deferred.DebugBakedBlockLight, (bool on) =>
			{
				_cfg.Deferred.DebugBakedBlockLight = on;
				_onChanged(_cfg);
			});
			y = Toggle(c, y, "Debug (relight floor)", _cfg.Deferred.DebugRelightFloor, (bool on) =>
			{
				_cfg.Deferred.DebugRelightFloor = on;
				_onChanged(_cfg);
			});
		}
	}
}
