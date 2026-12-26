using Cairo;
using Vintagestory.API.Client;

namespace SheyderMod.Gui.Utils;

public static class GuiTheme
{
	public static readonly double[] Accent = WithAlpha(GuiStyle.ActiveButtonTextColor, 1.0);

	public static readonly double[] AccentSoft = WithAlpha(GuiStyle.ActiveButtonTextColor, 0.4);

	public static readonly double[] MutedText = WithAlpha(GuiStyle.DialogDefaultTextColor, 0.8);

	public static readonly double[] HeaderFill = new double[4] { 0.0, 0.0, 0.0, 0.32 };

	public static readonly double[] CardFill = new double[4] { 0.0, 0.0, 0.0, 0.18 };

	public static readonly double[] RowStripe = new double[4] { 1.0, 1.0, 1.0, 0.035 };

	public static readonly double[] ButtonFill = new double[4] { 1.0, 1.0, 1.0, 0.04 };

	public static readonly double[] HoverFill = new double[4] { 1.0, 1.0, 1.0, 0.07 };

	public static readonly double[] Border = new double[4] { 1.0, 1.0, 1.0, 0.12 };

	public static readonly double[] BoxFill = new double[4] { 1.0, 1.0, 1.0, 0.02 };

	public static readonly double[] BoxBorder = new double[4] { 1.0, 1.0, 1.0, 0.08 };

	public static readonly double[] StatusOn = new double[4] { 0.47, 0.82, 0.4, 1.0 };

	public static readonly double[] StatusOff = new double[4] { 1.0, 1.0, 1.0, 0.3 };

	public static readonly double[] StatusError = new double[4] { 0.9, 0.28, 0.24, 1.0 };

	public static readonly double[] TagAdded = Hex(4889454);

	public static readonly double[] TagMajor = Hex(9187141);

	public static readonly double[] TagReworked = Hex(13138740);

	public static readonly double[] TagOptimized = Hex(5218251);

	public static readonly double[] TagFixed = Hex(3890846);

	public static readonly double[] TagRemoved = Hex(7106682);

	public static readonly double[] TagText = new double[4] { 1.0, 1.0, 1.0, 0.95 };

	public static CairoFont Label => CairoFont.WhiteSmallText();

	public static CairoFont LabelStrong => CairoFont.WhiteSmallText().WithWeight(FontWeight.Bold);

	public static CairoFont Body => CairoFont.WhiteDetailText().WithColor(MutedText);

	public static CairoFont SectionTitle => CairoFont.WhiteSmallishText().WithColor(Accent).WithWeight(FontWeight.Bold);

	public static CairoFont SubTitle => CairoFont.WhiteSmallText().WithColor(Accent).WithWeight(FontWeight.Bold);

	public static CairoFont Tag => CairoFont.WhiteDetailText().WithFontSize((float)GuiStyle.DetailFontSize - 1f).WithColor(TagText)
		.WithWeight(FontWeight.Bold);

	public static double[] FillOf(CardStyle style)
	{
		if (style != CardStyle.Header)
		{
			return CardFill;
		}
		return HeaderFill;
	}

	public static double[] BarOf(CardStyle style)
	{
		if (style != CardStyle.Plain)
		{
			return Accent;
		}
		return AccentSoft;
	}

	private static double[] WithAlpha(double[] rgba, double alpha)
	{
		return new double[4]
		{
			rgba[0],
			rgba[1],
			rgba[2],
			alpha
		};
	}

	private static double[] Hex(int rgb)
	{
		return new double[4]
		{
			(double)((rgb >> 16) & 0xFF) / 255.0,
			(double)((rgb >> 8) & 0xFF) / 255.0,
			(double)(rgb & 0xFF) / 255.0,
			1.0
		};
	}
}
