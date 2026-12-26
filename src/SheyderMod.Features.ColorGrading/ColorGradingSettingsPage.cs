using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;

namespace SheyderMod.Features.ColorGrading;

public class ColorGradingSettingsPage : GuiInterface
{
	public static bool InMenu => false;

	public override string EffectName => "Color Grading";

	public override string Description => "Maps the final image through a colour lookup table: assets/sheydermod/textures/colorgrading/lut.png (a 1024x32 strip, 32 tiles of 32x32). The shipped table is neutral; replace it with your own grade.";

	public override bool Enabled
	{
		get
		{
			return _cfg.ColorGrading.Enabled;
		}
		set
		{
			_cfg.ColorGrading.Enabled = value;
			_onChanged(_cfg);
		}
	}

	public ColorGradingSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	protected override void ResetToDefaults()
	{
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
	}
}
