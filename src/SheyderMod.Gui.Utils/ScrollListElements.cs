using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace SheyderMod.Gui.Utils;

public static class ScrollListElements
{
	public static GuiElementTextButton SmallButton(ICoreClientAPI capi, string text, ActionConsumable onClick, ElementBounds bounds)
	{
		CairoFont cairoFont = CairoFont.SmallButtonText();
		CairoFont cairoFont2 = CairoFont.SmallButtonText();
		cairoFont2.Color = (double[])GuiStyle.ActiveButtonTextColor.Clone();
		GuiElementTextButton guiElementTextButton = new GuiElementTextButton(capi, text, cairoFont, cairoFont2, onClick, bounds);
		guiElementTextButton.SetOrientation(cairoFont.Orientation);
		return guiElementTextButton;
	}
}
