using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace SheyderMod.Gui.Utils;

public static class SliderRowWidget
{
	public readonly struct Layout(double x, double labelW, double sliderW, double valueW, double rowH, double rowGap)
	{
		public double X { get; } = x;

		public double LabelW { get; } = labelW;

		public double SliderW { get; } = sliderW;

		public double ValueW { get; } = valueW;

		public double RowH { get; } = rowH;

		public double RowGap { get; } = rowGap;

		public double ControlX => X + LabelW + 8.0;

		public double ValueX => X + LabelW + SliderW + 14.0;

		public double Right => ValueX + ValueW + 4.0 + 24.0;

		public double Width => Right - X;
	}

	public const double ResetBtnW = 24.0;

	public const double ResetBtnGap = 4.0;

	public static double Add(ICoreClientAPI capi, GuiElementContainer c, Layout l, double y, string label, int cur, int min, int max, int step, int scale, string format, ActionConsumable<int> onVal, int defaultVal, List<Action> afterCompose, System.Func<int, string>? valueText = null)
	{
		CairoFont font = CairoFont.WhiteSmallText();
		GuiElementDynamicText value = new GuiElementDynamicText(capi, Text(cur), font, ElementBounds.Fixed(l.ValueX, y + 5.0, l.ValueW, l.RowH));
		ListSlider slider = new ListSlider(capi, (int v) =>
		{
			value.SetNewText(Text(v));
			return onVal(v);
		}, ElementBounds.Fixed(l.ControlX, y + 2.0, l.SliderW, l.RowH - 4.0));
		if (valueText != null)
		{
			slider.OnSliderTooltip = (int v) => valueText(v);
		}
		GuiElementTextButton elem = ScrollListElements.SmallButton(capi, "R", () =>
		{
			slider.SetValues(defaultVal, min, max, step);
			value.SetNewText(Text(defaultVal));
			onVal(defaultVal);
			return true;
		}, ElementBounds.Fixed(l.ValueX + l.ValueW + 4.0, y + 1.0, 24.0, l.RowH - 2.0));
		c.Add(new GuiElementStaticText(capi, label, EnumTextOrientation.Left, ElementBounds.Fixed(l.X, y + 5.0, l.LabelW, l.RowH), font));
		c.Add(slider);
		c.Add(value);
		c.Add(elem);
		afterCompose.Add(() =>
		{
			slider.SetValues(cur, min, max, step);
		});
		return y + l.RowH + l.RowGap;
		string Text(int v)
		{
			if (valueText == null)
			{
				return ((float)v / (float)scale).ToString(format);
			}
			return valueText(v);
		}
	}
}
