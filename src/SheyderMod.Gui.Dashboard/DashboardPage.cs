using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SheyderMod.Core;
using SheyderMod.Gui.Utils;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace SheyderMod.Gui.Dashboard;

public sealed class DashboardPage(ICoreClientAPI capi, Func<ConfigLoader> config, Action<ConfigLoader> applyConfig)
{
	public const string Title = "Dashboard";

	private const double PresetPadX = 10.0;

	private const double PresetPadY = 7.0;

	private const double PresetLineGap = 2.0;

	private const double BulletIndent = 14.0;

	private const double BulletSize = 5.0;

	private const double ItemGap = 4.0;

	private const double ItemPadY = 4.0;

	private const double VersionGap = 8.0;

	private const double TagPadX = 6.0;

	private const double TagPadY = 1.0;

	private const double TagGap = 8.0;

	private const string BulletPrefix = "- ";

	private const string HeadingPrefix = "# ";

	private static readonly (string Name, double[] Colour)[] Tags = new (string, double[])[6]
	{
		("Major", GuiTheme.TagMajor),
		("Added", GuiTheme.TagAdded),
		("Reworked", GuiTheme.TagReworked),
		("Optimized", GuiTheme.TagOptimized),
		("Fixed", GuiTheme.TagFixed),
		("Removed", GuiTheme.TagRemoved)
	};

	private NewsFeed? _news;

	public void BuildPage(GuiElementContainer c, Action refresh)
	{
		PageLayout page = new PageLayout(capi, c);
		double y = BuildPresets(page, 0.0, refresh);
		BuildNews(page, y);
	}

	private double BuildPresets(PageLayout page, double y, Action refresh)
	{
		GuiElementContainer c = page.Container;
		SliderRowWidget.Layout rows = PageLayout.Rows;
		JObject now = SettingsPreset.Snapshot(config());
		double textX = rows.X + 10.0;
		double textW = rows.Width - 20.0;
		double nameH = PageLayout.LineHeight(GuiTheme.LabelStrong);
		SettingsPreset settingsPreset = Array.Find(SettingsPreset.All, (SettingsPreset p) => p.Matches(capi, now));
		y = page.Title(page.OpenCard(y, CardStyle.Section), "Presets");
		SettingsPreset[] all = SettingsPreset.All;
		foreach (SettingsPreset preset in all)
		{
			bool on = preset == settingsPreset;
			double descH = PageLayout.MeasureTextHeight(preset.Description, GuiTheme.Body, textW);
			double h = 7.0 + nameH + 2.0 + descH + 7.0;
			y = page.Place(y, h, (double top) =>
			{
				c.Add(new PanelElement(capi, ElementBounds.Fixed(rows.X, top, rows.Width, h), on ? GuiTheme.HeaderFill : GuiTheme.ButtonFill, 4.0, null, on ? GuiTheme.Accent : GuiTheme.Border));
				c.Add(new ClickArea(capi, ElementBounds.Fixed(rows.X, top, rows.Width, h), () =>
				{
					Apply(preset, refresh);
				}));
				double num2 = top + 7.0;
				c.Add(new GuiElementStaticText(capi, preset.Name, EnumTextOrientation.Left, ElementBounds.Fixed(textX, num2, textW, nameH), on ? GuiTheme.SubTitle : GuiTheme.LabelStrong));
				if (on)
				{
					c.Add(new GuiElementStaticText(capi, "Active", EnumTextOrientation.Right, ElementBounds.Fixed(textX, num2, textW, nameH), GuiTheme.SubTitle));
				}
				c.Add(new GuiElementStaticText(capi, preset.Description, EnumTextOrientation.Left, ElementBounds.Fixed(textX, num2 + nameH + 2.0, textW, descH), GuiTheme.Body));
			});
		}
		if (settingsPreset == null)
		{
			y = page.Text(y, "Changed: the current values match none of these and are not saved yet.", GuiTheme.Label);
		}
		y = page.Text(y, "", GuiTheme.Body);
		return page.CloseCard(y);
	}

	private void Apply(SettingsPreset preset, Action refresh)
	{
		ConfigLoader configLoader = preset.Load(capi);
		if (configLoader != null)
		{
			SettingsPreset.KeepUnsetSections(config(), configLoader);
			applyConfig(configLoader);
			refresh();
		}
	}

	private void BuildNews(PageLayout page, double y)
	{
		if (_news == null)
		{
			_news = NewsFeed.Load(capi);
		}
		List<NewsEntry> entries = _news.Entries;
		if (entries == null || entries.Count == 0)
		{
			return;
		}
		GuiElementContainer c = page.Container;
		SliderRowWidget.Layout rows = PageLayout.Rows;
		double line = PageLayout.LineHeight(GuiTheme.Body);
		double num = 0.0;
		(string, double[])[] tags = Tags;
		for (int i = 0; i < tags.Length; i++)
		{
			(string, double[]) tuple = tags[i];
			num = Math.Max(num, GuiTheme.Tag.GetTextExtents(tuple.Item1).Width);
		}
		double tagW = Math.Ceiling(num / (double)RuntimeEnv.GUIScale) + 12.0;
		double tagLine = PageLayout.LineHeight(GuiTheme.Tag);
		double tagH = tagLine + 2.0;
		y = page.Title(page.OpenCard(y, CardStyle.Section), "What's new");
		for (int j = 0; j < entries.Count; j++)
		{
			NewsEntry newsEntry = entries[j];
			if (j > 0)
			{
				y += 8.0;
			}
			if (!string.IsNullOrWhiteSpace(newsEntry.Version))
			{
				y = page.Text(y, newsEntry.Version, GuiTheme.SubTitle);
			}
			if (!string.IsNullOrWhiteSpace(newsEntry.Summary))
			{
				y = page.Text(y, newsEntry.Summary, GuiTheme.Label);
			}
			if (newsEntry.Items == null)
			{
				continue;
			}
			page.RestartBands();
			foreach (string item in newsEntry.Items)
			{
				if (string.IsNullOrWhiteSpace(item))
				{
					y += line;
					continue;
				}
				string text = item.TrimStart();
				if (text.StartsWith("# ", StringComparison.Ordinal))
				{
					y = page.OpenBox(y);
					y = page.Text(y, text.Substring("# ".Length).Trim(), GuiTheme.LabelStrong);
					continue;
				}
				if (!text.StartsWith("- ", StringComparison.Ordinal))
				{
					double ph = PageLayout.MeasureTextHeight(item, GuiTheme.Body, rows.Width);
					y = page.Place(y, ph, (double top) =>
					{
						c.Add(new GuiElementStaticText(capi, item, EnumTextOrientation.Left, ElementBounds.Fixed(rows.X, top, rows.Width, ph), GuiTheme.Body));
					}, 4.0);
					continue;
				}
				string text2 = text.Substring("- ".Length).TrimStart();
				int tag = TagOf(ref text2);
				double num2 = ((tag >= 0) ? (tagW + 8.0) : 14.0);
				double textX = rows.X + num2;
				double textW = rows.Width - num2;
				double h = PageLayout.MeasureTextHeight(text2, GuiTheme.Body, textW);
				y = page.ListItem(y, h + 8.0, (double top) =>
				{
					double num3 = top + 4.0;
					if (tag >= 0)
					{
						double num4 = num3 + (line - tagH) / 2.0;
						c.Add(new PanelElement(capi, ElementBounds.Fixed(rows.X, num4, tagW, tagH), Tags[tag].Colour, 3.0));
						c.Add(new GuiElementStaticText(capi, Tags[tag].Name, EnumTextOrientation.Center, ElementBounds.Fixed(rows.X, num4 + 1.0, tagW, tagLine), GuiTheme.Tag));
					}
					else
					{
						c.Add(new PanelElement(capi, ElementBounds.Fixed(rows.X + 3.0, num3 + (line - 5.0) / 2.0, 5.0, 5.0), GuiTheme.Accent, 2.5));
					}
					c.Add(new GuiElementStaticText(capi, text2, EnumTextOrientation.Left, ElementBounds.Fixed(textX, num3, textW, h), GuiTheme.Body));
				}, 4.0);
			}
			y = page.CloseBox(y);
		}
		page.CloseCard(y);
	}

	private static int TagOf(ref string text)
	{
		int num = text.IndexOf(':');
		if (num <= 0)
		{
			return -1;
		}
		string word = text.Substring(0, num).Trim();
		int num2 = Array.FindIndex(Tags, ((string Name, double[] Colour) t) => string.Equals(t.Name, word, StringComparison.OrdinalIgnoreCase));
		if (num2 >= 0)
		{
			text = text.Substring(num + 1).TrimStart();
		}
		return num2;
	}
}
