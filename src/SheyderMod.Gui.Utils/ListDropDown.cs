using Vintagestory.API.Client;

namespace SheyderMod.Gui.Utils;

public sealed class ListDropDown : GuiElementDropDown
{
	public ListDropDown(ICoreClientAPI capi, string[] values, string[] names, int selectedIndex, SelectionChangedDelegate onSelectionChanged, ElementBounds bounds, CairoFont font)
		: base(capi, values, names, selectedIndex, onSelectionChanged, bounds, font, multiSelect: false)
	{
	}

	public override void OnMouseWheel(ICoreClientAPI api, MouseWheelEventArgs args)
	{
		if (listMenu.IsOpened)
		{
			base.OnMouseWheel(api, args);
		}
	}
}
