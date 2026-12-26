using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;

namespace SheyderMod.Features.BlockLight;

public class BlockLightSettingsPage : GuiInterface
{
	public override string EffectName => "BlockLight";

	public override string Description => "Adds more accurate baked sunlight with directional shadows, and smooth lighting. Lighting gets refreshed every 15 ingame minutes. Shadow threshold controls how dark a certain block in its environment should be. Ambient light intensity changes the minimum brightness that indirect light should have. ";

	public override bool Enabled
	{
		get
		{
			return _cfg.BlockLight.Enabled;
		}
		set
		{
			_cfg.BlockLight.Enabled = value;
			_onChanged(_cfg);
		}
	}

	public BlockLightSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	protected override void ResetToDefaults()
	{
		_cfg.BlockLight = new BlockLightConfig();
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		y = Row(c, y, "Shadow threshold", (int)Math.Round(_cfg.BlockLight.ShadowBrightness * 100f), 0, 100, 1, 100, "F2", (int v) =>
		{
			_cfg.BlockLight.ShadowBrightness = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(new BlockLightConfig().ShadowBrightness * 100f));
		y = Row(c, y, "Indirect lighting intensity", (int)Math.Round(_cfg.BlockLight.AmbientFloor * 100f), 0, 100, 1, 100, "F2", (int v) =>
		{
			_cfg.BlockLight.AmbientFloor = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(new BlockLightConfig().AmbientFloor * 100f));
		if (SheyderModSystem.Debug)
		{
			y = Toggle(c, y, "Debug (bake log)", _cfg.BlockLight.DebugBakeLog, (bool on) =>
			{
				_cfg.BlockLight.DebugBakeLog = on;
				_onChanged(_cfg);
			});
		}
	}
}
