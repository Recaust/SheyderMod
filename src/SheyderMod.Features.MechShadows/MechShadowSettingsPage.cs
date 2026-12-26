using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;

namespace SheyderMod.Features.MechShadows;

public class MechShadowSettingsPage : GuiInterface
{
	public override string EffectName => "MechShadows";

	public override string Description => "Enables shadows for mechanical parts i.e. axles, windmills... .";

	public override bool Enabled
	{
		get
		{
			return _cfg.MechShadows.Enabled;
		}
		set
		{
			_cfg.MechShadows.Enabled = value;
			_onChanged(_cfg);
		}
	}

	public MechShadowSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	protected override void ResetToDefaults()
	{
		_cfg.MechShadows = new MechShadowConfig();
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
	}
}
