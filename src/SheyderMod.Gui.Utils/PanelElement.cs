using System;
using Cairo;
using Vintagestory.API.Client;

namespace SheyderMod.Gui.Utils;

public sealed class PanelElement(ICoreClientAPI capi, ElementBounds bounds, double[] fill, double radius = 4.0, double[]? bar = null, double[]? border = null) : GuiElement(capi, bounds)
{
	public const double BarWidth = 3.0;

	public override void ComposeElements(Context ctx, ImageSurface surface)
	{
		Bounds.CalcWorldBounds();
		double drawX = Bounds.drawX;
		double drawY = Bounds.drawY;
		double outerWidth = Bounds.OuterWidth;
		double outerHeight = Bounds.OuterHeight;
		if (!(outerWidth <= 0.0) && !(outerHeight <= 0.0))
		{
			double num = Math.Min(GuiElement.scaled(radius), Math.Min(outerWidth, outerHeight) / 2.0);
			GuiElement.RoundRectangle(ctx, drawX, drawY, outerWidth, outerHeight, num);
			ctx.SetSourceRGBA(fill[0], fill[1], fill[2], fill[3]);
			ctx.Fill();
			if (bar != null)
			{
				ctx.Save();
				GuiElement.RoundRectangle(ctx, drawX, drawY, outerWidth, outerHeight, num);
				ctx.Clip();
				GuiElement.Rectangle(ctx, drawX, drawY, GuiElement.scaled(3.0), outerHeight);
				ctx.SetSourceRGBA(bar[0], bar[1], bar[2], bar[3]);
				ctx.Fill();
				ctx.Restore();
			}
			if (border != null)
			{
				double num2 = GuiElement.scaled(1.0);
				double num3 = num2 / 2.0;
				GuiElement.RoundRectangle(ctx, drawX + num3, drawY + num3, outerWidth - num2, outerHeight - num2, num);
				ctx.SetSourceRGBA(border[0], border[1], border[2], border[3]);
				ctx.LineWidth = num2;
				ctx.Stroke();
			}
		}
	}

	public override bool IsPositionInside(int posX, int posY)
	{
		return false;
	}
}
