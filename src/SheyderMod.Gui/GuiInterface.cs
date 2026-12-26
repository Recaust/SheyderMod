using System;
using System.Collections.Generic;
using SheyderMod.Core;
using SheyderMod.Gui.Utils;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace SheyderMod.Gui;

public abstract class GuiInterface
{
	protected readonly ICoreClientAPI capi;

	protected ConfigLoader _cfg;

	protected readonly Action<ConfigLoader> _onChanged;

	protected readonly Action _onSave;

	private readonly List<Action> _afterCompose = new List<Action>();

	private PageLayout? _layout;

	private const double SwitchSz = 28.0;

	private static SliderRowWidget.Layout Layout => PageLayout.Rows;

	private static double RowH => 30.0;

	public abstract string EffectName { get; }

	public virtual string? Description => null;

	public abstract bool Enabled { get; set; }

	private PageLayout Page => _layout ?? throw new InvalidOperationException("Rows are only added from BuildPage.");

	protected GuiInterface(ICoreClientAPI capi, ConfigLoader config, Action<ConfigLoader> onChanged, Action onSave)
	{
		this.capi = capi;
		_cfg = config;
		_onChanged = onChanged;
		_onSave = onSave;
	}

	protected abstract void BuildRows(GuiElementContainer c, ref double y);

	protected abstract void ResetToDefaults();

	public void BuildPage(GuiElementContainer c)
	{
		_afterCompose.Clear();
		_layout = new PageLayout(capi, c);
		double y = _layout.OpenCard(0.0, CardStyle.Header);
		GuiElementSwitch enable = null;
		enable = AddSwitchRow(c, ref y, "Enabled", Enabled, (bool on) =>
		{
			Enabled = on;
			enable?.SetValue(Enabled);
		}, GuiTheme.LabelStrong);
		string description = Description;
		if (!string.IsNullOrEmpty(description))
		{
			y = _layout.Text(y, description, GuiTheme.Body);
		}
		y = _layout.CloseCard(y);
		BuildRows(c, ref y);
		_layout.CloseCard(y);
	}

	public void ApplyAfterCompose()
	{
		foreach (Action item in _afterCompose)
		{
			item();
		}
	}

	public void ResetDefaults()
	{
		ResetToDefaults();
	}

	public void SetConfig(ConfigLoader config)
	{
		_cfg = config;
	}

	protected double Row(GuiElementContainer c, double y, string label, int cur, int min, int max, int step, int scale, string format, ActionConsumable<int> onVal, int defaultVal, System.Func<int, string>? valueText = null)
	{
		return SliderRowWidget.Add(capi, c, Layout, Page.Row(y), label, cur, min, max, step, scale, format, onVal, defaultVal, _afterCompose, valueText);
	}

	protected double Toggle(GuiElementContainer c, double y, string label, bool on, Action<bool> onToggle)
	{
		AddSwitchRow(c, ref y, label, on, onToggle);
		return y;
	}

	protected double Toggle(GuiElementContainer c, double y, string label, bool on, Action<bool> onToggle, out GuiElementSwitch sw)
	{
		sw = AddSwitchRow(c, ref y, label, on, onToggle);
		return y;
	}

	private GuiElementSwitch AddSwitchRow(GuiElementContainer c, ref double y, string label, bool on, Action<bool> onToggle, CairoFont? font = null)
	{
		y = Page.Row(y);
		c.Add(new GuiElementStaticText(capi, label, EnumTextOrientation.Left, ElementBounds.Fixed(Layout.X, y + 5.0, Layout.LabelW, RowH), font ?? GuiTheme.Label));
		GuiElementSwitch guiElementSwitch = new GuiElementSwitch(capi, onToggle, ElementBounds.Fixed(Layout.ControlX, y + (RowH - 28.0) / 2.0, 28.0, 28.0), 28.0);
		guiElementSwitch.SetValue(on);
		c.Add(guiElementSwitch);
		y += RowH + Layout.RowGap;
		return guiElementSwitch;
	}

	protected double Dropdown(GuiElementContainer c, double y, string label, string[] options, int selected, Action<int> onSelect)
	{
		y = Page.Row(y);
		c.Add(new GuiElementStaticText(capi, label, EnumTextOrientation.Left, ElementBounds.Fixed(Layout.X, y + 5.0, Layout.LabelW, RowH), GuiTheme.Label));
		string[] array = new string[options.Length];
		for (int i = 0; i < options.Length; i++)
		{
			array[i] = i.ToString();
		}
		ListDropDown dropdown = new ListDropDown(capi, array, options, selected, (string code, bool _) =>
		{
			if (int.TryParse(code, out var result))
			{
				onSelect(result);
			}
		}, ElementBounds.Fixed(Layout.ControlX, y + 2.0, Layout.SliderW + Layout.ValueW, RowH - 4.0), CairoFont.WhiteSmallText());
		c.Add(dropdown);
		_afterCompose.Add(() =>
		{
			dropdown.SetSelectedIndex(selected);
		});
		return y + RowH + Layout.RowGap;
	}

	protected double Note(GuiElementContainer c, double y, string text)
	{
		return Page.Text(Page.OpenCard(y, CardStyle.Plain), text, GuiTheme.Body);
	}

	protected double Category(GuiElementContainer c, double y, string title)
	{
		return Page.Title(Page.OpenCard(y, CardStyle.Section), title);
	}
}
