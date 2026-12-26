using System;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace SheyderMod.Gui.Utils;

public sealed class PageLayout(ICoreClientAPI capi, GuiElementContainer c)
{
	public const double RowH = 30.0;

	public const double RowGap = 8.0;

	private const double CardPadX = 12.0;

	private const double CardPadY = 8.0;

	private const double CardGap = 10.0;

	private const double StripeInset = 5.0;

	private const double BoxInset = 6.0;

	private const double BoxPadY = 6.0;

	private const double BoxGap = 6.0;

	private const double BoxStripeInset = 2.0;

	public static readonly SliderRowWidget.Layout Rows = new SliderRowWidget.Layout(12.0, 190.0, 200.0, 60.0, 30.0, 8.0);

	private ElementBounds? _card;

	private double _cardTop;

	private double _bottom;

	private int _rows;

	private ElementBounds? _box;

	private double _boxTop;

	public static double Width => Rows.Right + 12.0;

	public GuiElementContainer Container => c;

	public double OpenCard(double y, CardStyle style)
	{
		y = CloseCard(y);
		_card = ElementBounds.Fixed(0.0, y, Width, 0.0);
		c.Add(new PanelElement(capi, _card, GuiTheme.FillOf(style), 4.0, GuiTheme.BarOf(style)));
		_cardTop = (_bottom = y);
		_rows = 0;
		return y + 8.0;
	}

	public double CloseCard(double y)
	{
		if (_card == null)
		{
			return y;
		}
		CloseBox(y);
		double num = _bottom + 8.0;
		_card.fixedHeight = num - _cardTop;
		_card = null;
		return num + 10.0;
	}

	public double OpenBox(double y)
	{
		y = EnsureCard(CloseBox(y));
		_box = ElementBounds.Fixed(6.0, y, Width - 12.0, 0.0);
		c.Add(new PanelElement(capi, _box, GuiTheme.BoxFill, 4.0, null, GuiTheme.BoxBorder));
		_boxTop = (_bottom = y);
		return y + 6.0;
	}

	public double CloseBox(double y)
	{
		if (_box == null)
		{
			return y;
		}
		_bottom += 6.0;
		_box.fixedHeight = _bottom - _boxTop;
		_box = null;
		return _bottom + 6.0;
	}

	public double Row(double y)
	{
		y = EnsureCard(y);
		Band(y, 30.0, 8.0);
		_bottom = y + 30.0;
		return y;
	}

	public double ListItem(double y, double height, Action<double> add, double gap = 8.0)
	{
		y = EnsureCard(y);
		Band(y, height, gap);
		return Place(y, height, add, gap);
	}

	public void RestartBands()
	{
		_rows = 0;
	}

	private void Band(double y, double height, double gap)
	{
		if (_rows++ % 2 != 0)
		{
			double num = ((_box == null) ? 5.0 : 8.0);
			c.Add(new PanelElement(capi, ElementBounds.Fixed(num, y - gap / 2.0, Width - 2.0 * num, height + gap), GuiTheme.RowStripe, 3.0));
		}
	}

	public double Text(double y, string text, CairoFont font)
	{
		double h = MeasureTextHeight(text, font, Rows.Width);
		return Place(y, h, (double top) =>
		{
			c.Add(new GuiElementStaticText(capi, text, EnumTextOrientation.Left, ElementBounds.Fixed(Rows.X, top, Rows.Width, h), font));
		});
	}

	public double Title(double y, string title)
	{
		y = Text(y, title, GuiTheme.SectionTitle);
		c.Add(new PanelElement(capi, ElementBounds.Fixed(Rows.X, y - 4.0 - 1.0, Rows.Width, 1.0), GuiTheme.AccentSoft, 0.0));
		return y;
	}

	public double Place(double y, double height, Action<double> add, double gap = 8.0)
	{
		y = EnsureCard(y);
		add(y);
		_bottom = y + height;
		return y + height + gap;
	}

	private double EnsureCard(double y)
	{
		if (_card != null)
		{
			return y;
		}
		return OpenCard(y, CardStyle.Plain);
	}

	public static double MeasureTextHeight(string text, CairoFont font, double width)
	{
		return new TextDrawUtil().GetMultilineTextHeight(font, text, GuiElement.scaled(width)) / (double)RuntimeEnv.GUIScale;
	}

	public static double LineHeight(CairoFont font)
	{
		return new TextDrawUtil().GetLineHeight(font) / (double)RuntimeEnv.GUIScale;
	}
}
