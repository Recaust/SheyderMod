using System;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.GTAO;

public class GtaoSettingsPage : GuiInterface
{
	public override string EffectName => "GTAO";

	public override string Description => "Ground Truth Ambient Occlusion. Requires engine SSAO to be ON. Replaces engine own SSAO with the more modern GTAO. Creates darker spots around corners to create the illusion of less light hitting the surface.No this is not Grand Theft Auto Online.";

	private static bool SsaoOn => ClientSettings.SSAOQuality > 0;

	public override bool Enabled
	{
		get
		{
			if (_cfg.Gtao.Enabled)
			{
				return SsaoOn;
			}
			return false;
		}
		set
		{
			_cfg.Gtao.Enabled = value && SsaoOn;
			_onChanged(_cfg);
		}
	}

	public GtaoSettingsPage(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
		: base(capi, config, onChanged, onSave)
	{
	}

	protected override void ResetToDefaults()
	{
		_cfg.Gtao = new GtaoConfig();
		_onChanged(_cfg);
	}

	protected override void BuildRows(GuiElementContainer c, ref double y)
	{
		GtaoConfig gtao = _cfg.Gtao;
		GtaoConfig gtaoConfig = new GtaoConfig();
		y = Row(c, y, "Intensity", (int)Math.Round(gtao.Intensity * 100f), 0, 200, 1, 100, "F2", (int v) =>
		{
			_cfg.Gtao.Intensity = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(gtaoConfig.Intensity * 100f));
		y = Row(c, y, "Radius", (int)Math.Round(gtao.Radius * 100f), 10, 400, 1, 100, "F2", (int v) =>
		{
			_cfg.Gtao.Radius = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(gtaoConfig.Radius * 100f));
		y = Row(c, y, "Power", (int)Math.Round(gtao.Power * 100f), 50, 500, 1, 100, "F2", (int v) =>
		{
			_cfg.Gtao.Power = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(gtaoConfig.Power * 100f));
		y = Row(c, y, "Foliage base damp", (int)Math.Round(gtao.FoliageBaseDamp * 100f), 0, 100, 1, 100, "F2", (int v) =>
		{
			_cfg.Gtao.FoliageBaseDamp = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(gtaoConfig.FoliageBaseDamp * 100f));
		y = Row(c, y, "Foliage intensity", (int)Math.Round(gtao.FoliageIntensity * 100f), 0, 200, 1, 100, "F2", (int v) =>
		{
			_cfg.Gtao.FoliageIntensity = (float)v / 100f;
			_onChanged(_cfg);
			return true;
		}, (int)Math.Round(gtaoConfig.FoliageIntensity * 100f));
		y = Row(c, y, "Slices", gtao.Slices, 1, 4, 1, 1, "F0", (int v) =>
		{
			_cfg.Gtao.Slices = v;
			_onChanged(_cfg);
			return true;
		}, gtaoConfig.Slices);
		y = Row(c, y, "Steps", gtao.Steps, 1, 8, 1, 1, "F0", (int v) =>
		{
			_cfg.Gtao.Steps = v;
			_onChanged(_cfg);
			return true;
		}, gtaoConfig.Steps);
	}
}
