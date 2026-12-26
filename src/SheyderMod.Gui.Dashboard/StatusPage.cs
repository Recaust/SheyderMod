using System;
using System.Collections.Generic;
using SheyderMod.Core;
using SheyderMod.Gui.Utils;
using Vintagestory.API.Client;

namespace SheyderMod.Gui.Dashboard;

internal sealed class StatusPage(ICoreClientAPI capi)
{
	public const string Title = "Status";

	private const string CopyLabel = "Copy to Clipboard";

	private const string CopyHint = "The Copy to Clipboard button below copies the log, so you can paste it right into your post.";

	private const double ItemPadY = 4.0;

	private const double ItemGap = 4.0;

	private const double LineGap = 2.0;

	private const double ButtonW = 170.0;

	private const double ButtonH = 28.0;

	private string? _copyResult;

	public void BuildPage(GuiElementContainer c, Action refresh)
	{
		PageLayout pageLayout = new PageLayout(capi, c);
		List<StatusEntry> list = ConflictReport.ConflictEntries();
		List<StatusEntry> list2 = ConflictReport.WarningEntries();
		double y = 0.0;
		if (list.Count == 0 && list2.Count == 0)
		{
			y = pageLayout.Title(pageLayout.OpenCard(y, CardStyle.Section), "All good");
			y = pageLayout.Text(y, "SheyderMod found no conflicts.", GuiTheme.Body);
			y = CopyButton(pageLayout, y, refresh);
			pageLayout.CloseCard(y);
			return;
		}
		if (list.Count > 0)
		{
			y = pageLayout.Title(pageLayout.OpenCard(y, CardStyle.Section), (list.Count == 1) ? "1 conflict found" : $"{list.Count} conflicts found");
			y = pageLayout.Text(y, $"Please post the following {((list.Count == 1) ? "conflict" : "conflicts")} on the SheyderMod mod page and attach this log file. {"The Copy to Clipboard button below copies the log, so you can paste it right into your post."}", GuiTheme.Body);
			y = LogPointer(pageLayout, y, refresh);
			y = Entries(pageLayout, y, list, titled: true);
		}
		if (list2.Count > 0)
		{
			string text = "SheyderMod keeps working despite " + ((list2.Count == 1) ? "this warning" : "these warnings") + ". If you notice visual problems, please post the log file on the SheyderMod mod page.";
			y = pageLayout.Title(pageLayout.OpenCard(y, CardStyle.Section), (list2.Count == 1) ? "1 warning" : $"{list2.Count} warnings");
			if (list.Count > 0)
			{
				y = pageLayout.Text(y, text, GuiTheme.Body);
			}
			else
			{
				y = pageLayout.Text(y, text + " The Copy to Clipboard button below copies the log, so you can paste it right into your post.", GuiTheme.Body);
				y = LogPointer(pageLayout, y, refresh);
			}
			y = Entries(pageLayout, y, list2, titled: false);
		}
		pageLayout.CloseCard(y);
	}

	private double LogPointer(PageLayout page, double y, Action refresh)
	{
		return CopyButton(page, page.Text(y, "VintagestoryData/SheyderModLogs/conflicts.log", GuiTheme.SubTitle), refresh);
	}

	private double Entries(PageLayout page, double y, List<StatusEntry> entries, bool titled)
	{
		SliderRowWidget.Layout rows = PageLayout.Rows;
		double titleH = PageLayout.LineHeight(GuiTheme.LabelStrong);
		double textOffset = (titled ? (titleH + 2.0) : 0.0);
		page.RestartBands();
		foreach (StatusEntry entry in entries)
		{
			double textH = PageLayout.MeasureTextHeight(entry.Detail, GuiTheme.Body, rows.Width);
			double height = 4.0 + textOffset + textH + 4.0;
			y = page.ListItem(y, height, (double top) =>
			{
				double num = top + 4.0;
				if (titled)
				{
					page.Container.Add(new GuiElementStaticText(capi, entry.Title, EnumTextOrientation.Left, ElementBounds.Fixed(rows.X, num, rows.Width, titleH), GuiTheme.LabelStrong));
				}
				page.Container.Add(new GuiElementStaticText(capi, entry.Detail, EnumTextOrientation.Left, ElementBounds.Fixed(rows.X, num + textOffset, rows.Width, textH), GuiTheme.Body));
			}, 4.0);
		}
		return y;
	}

	private double CopyButton(PageLayout page, double y, Action refresh)
	{
		string label = _copyResult ?? "Copy to Clipboard";
		_copyResult = null;
		return page.Place(y, 28.0, (double top) =>
		{
			page.Container.Add(ScrollListElements.SmallButton(capi, label, () =>
			{
				_copyResult = (TryCopyLog() ? "Copied!" : "Copy failed");
				refresh();
				return true;
			}, ElementBounds.Fixed(PageLayout.Rows.X, top, 170.0, 28.0)));
		});
	}

	private bool TryCopyLog()
	{
		try
		{
			capi.Input.ClipboardText = ConflictReport.LogText();
			return true;
		}
		catch (Exception)
		{
			return false;
		}
	}
}
