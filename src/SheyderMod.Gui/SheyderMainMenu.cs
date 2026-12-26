using System;
using System.Collections.Generic;
using System.Linq;
using SheyderMod.Core;
using SheyderMod.Gui.Dashboard;
using SheyderMod.Gui.Utils;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace SheyderMod.Gui;

public class SheyderMainMenu : GuiDialog
{
	private const string DialogKey = "sheydermod-main";

	private const double Pad = 20.0;

	private const double MinHeight = 560.0;

	private const double ContentGap = 12.0;

	private const double ScrollGap = 10.0;

	private const double ScrollW = 20.0;

	private const double ButtonGap = 12.0;

	private const double ButtonH = 28.0;

	private const double TabH = 25.0;

	private const double TabSpacing = 5.0;

	private const double TabTextPad = 3.0;

	private const double TabsLeft = 24.0;

	private const double DotsLeft = 6.0;

	private const double DashboardGap = 10.0;

	private const int StatusTab = 1;

	private const int FirstEffectTab = 2;

	private readonly List<GuiInterface> _panels;

	private readonly List<GuiInterface> _sorted;

	private readonly DashboardPage _dashboard;

	private readonly StatusPage _status;

	private readonly Action _save;

	private int _tab;

	private float _scrollY;

	private GuiElementContainer? _content;

	public override string ToggleKeyCombinationCode => "sheydermod-gui";

	public override bool DisableMouseGrab => true;

	public SheyderMainMenu(ICoreClientAPI capi, List<GuiInterface> panels, DashboardPage dashboard, Action save)
		: base(capi)
	{
		_panels = panels;
		_sorted = panels.OrderBy((GuiInterface p) => p.EffectName, StringComparer.OrdinalIgnoreCase).ToList();
		_dashboard = dashboard;
		_status = new StatusPage(capi);
		_save = save;
	}

	public void Rebuild()
	{
		if (IsOpened())
		{
			Compose();
		}
	}

	public override void OnGuiOpened()
	{
		Compose();
	}

	public override void OnMouseWheel(MouseWheelEventArgs args)
	{
		GuiComposer singleComposer = SingleComposer;
		if (singleComposer != null && singleComposer.Bounds.PointInside(capi.Input.MouseX, capi.Input.MouseY))
		{
			base.OnMouseWheel(args);
		}
	}

	private void Compose()
	{
		_tab = Math.Clamp(_tab, 0, _sorted.Count + 2 - 1);
		GuiInterface page = ((_tab < 2) ? null : _sorted[_tab - 2]);
		CairoFont cairoFont = CairoFont.WhiteDetailText().WithFontSize(17f);
		GuiTab[] array = new GuiTab[_sorted.Count + 2];
		array[0] = new GuiTab
		{
			Name = "Dashboard",
			DataInt = 0
		};
		array[1] = new GuiTab
		{
			Name = "Status",
			DataInt = 1
		};
		for (int i = 0; i < _sorted.Count; i++)
		{
			array[i + 2] = new GuiTab
			{
				Name = _sorted[i].EffectName,
				DataInt = i + 2,
				PaddingTop = ((i == 0) ? GuiElement.scaled(10.0) : 0.0)
			};
		}
		double num = 0.0;
		GuiTab[] array2 = array;
		foreach (GuiTab guiTab in array2)
		{
			num = Math.Max(num, cairoFont.GetTextExtents(guiTab.Name).Width);
		}
		num = Math.Ceiling(num / (double)RuntimeEnv.GUIScale) + 6.0 + 4.0;
		double num2 = GuiStyle.TitleBarHeight + 12.0;
		double width = PageLayout.Width;
		double num3 = (double)array.Length * 30.0 + 10.0;
		double num4 = 24.0 + num + 20.0;
		double num5 = num4 + width + 10.0 + 20.0 + 20.0;
		double num6 = Math.Max(560.0, num2 + num3 + 20.0);
		double num7 = num6 - 20.0 - 28.0;
		double num8 = num7 - 12.0 - num2;
		ElementBounds bounds = ElementBounds.Fixed(24.0, num2, num, num3);
		ElementBounds bounds2 = ElementBounds.Fixed(6.0, num2, 18.0, num3);
		ElementBounds bounds3 = ElementBounds.Fixed(num4, num2, width, num8);
		ElementBounds bounds4 = ElementBounds.Fixed(0.0, 0.0, width, num8);
		ElementBounds bounds5 = ElementBounds.Fixed(num4 + width + 10.0, num2, 20.0, num8);
		GuiComposer guiComposer = capi.Gui.CreateCompo("sheydermod-main", BoundsFor(num5, num6)).AddShadedDialogBG(ElementBounds.Fill.WithFixedPadding(0.0), withTitleBar: false).AddDialogTitleBar("SheyderMod - " + array[_tab].Name, () =>
		{
			TryClose();
		}, CairoFont.WhiteSmallText())
			.AddVerticalTabs(array, bounds, OnTabClicked, "tabs")
			.AddInteractiveElement(new TabStatusDots(capi, bounds2, array, LightOf))
			.BeginClip(bounds3)
			.AddContainer(bounds4, "content")
			.EndClip()
			.AddVerticalScrollbar(OnScroll, bounds5, "scrollbar");
		double num9 = num4;
		if (page != null)
		{
			guiComposer.AddSmallButton("Reset", () =>
			{
				page.ResetDefaults();
				Compose();
				return true;
			}, ElementBounds.Fixed(num4, num7, 80.0, 28.0));
			num9 += 88.0;
		}
		guiComposer.AddSmallButton("Reset All", () =>
		{
			ResetAll();
			return true;
		}, ElementBounds.Fixed(num9, num7, 96.0, 28.0));
		guiComposer.AddSmallButton("Save", () =>
		{
			_save();
			if (page == null)
			{
				Compose();
			}
			return true;
		}, ElementBounds.Fixed(num5 - 20.0 - 80.0, num7, 80.0, 28.0));
		_content = guiComposer.GetContainer("content");
		if (page != null)
		{
			page.BuildPage(_content);
		}
		else if (_tab == 1)
		{
			_status.BuildPage(_content, Compose);
		}
		else
		{
			_dashboard.BuildPage(_content, Compose);
		}
		float scrollY = _scrollY;
		SingleComposer = guiComposer.Compose();
		page?.ApplyAfterCompose();
		guiComposer.GetVerticalTab("tabs").SetValue(_tab, triggerHandler: false);
		float num10 = (float)_content.Bounds.fixedHeight;
		GuiElementScrollbar scrollbar = guiComposer.GetScrollbar("scrollbar");
		scrollbar.SetHeights((float)num8, num10);
		float value = (scrollbar.CurrentYPosition = Math.Clamp(scrollY, 0f, Math.Max(0f, num10 - (float)num8)));
		OnScroll(value);
	}

	private TabLight LightOf(int index)
	{
		switch (index)
		{
		case 0:
			return TabLight.None;
		case 1:
			if (!ConflictReport.HasConflicts)
			{
				return TabLight.On;
			}
			return TabLight.Error;
		default:
			if (!_sorted[index - 2].Enabled)
			{
				return TabLight.Off;
			}
			return TabLight.On;
		}
	}

	private static ElementBounds BoundsFor(double width, double height)
	{
		return ElementBounds.Fixed(0.0, 0.0, width, height).WithAlignment(EnumDialogArea.RightBottom).WithFixedAlignmentOffset(0.0 - GuiStyle.DialogToScreenPadding, 0.0 - GuiStyle.DialogToScreenPadding);
	}

	private void OnTabClicked(int index, GuiTab tab)
	{
		if (index != _tab)
		{
			_tab = index;
			_scrollY = 0f;
			Compose();
		}
	}

	private void OnScroll(float value)
	{
		if (_content != null)
		{
			_scrollY = value;
			_content.Bounds.fixedY = 0f - value;
			_content.Bounds.CalcWorldBounds();
		}
	}

	private void ResetAll()
	{
		foreach (GuiInterface panel in _panels)
		{
			panel.ResetDefaults();
		}
		Compose();
	}
}
