using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace SheyderMod.Gui.Utils;

public sealed class ListSlider : GuiElementSlider
{
	private const long LatchMs = 350L;

	private static long _listScrollMs;

	private static bool _listScrolled;

	public ListSlider(ICoreClientAPI capi, ActionConsumable<int> onNewSliderValue, ElementBounds bounds)
		: base(capi, onNewSliderValue, bounds)
	{
	}

	public override void OnMouseWheel(ICoreClientAPI api, MouseWheelEventArgs args)
	{
		long elapsedMilliseconds = api.ElapsedMilliseconds;
		if (!Bounds.PointInside(api.Input.MouseX, api.Input.MouseY))
		{
			_listScrollMs = elapsedMilliseconds;
			_listScrolled = true;
		}
		else if (_listScrolled && elapsedMilliseconds - _listScrollMs < 350)
		{
			_listScrollMs = elapsedMilliseconds;
		}
		else
		{
			_listScrolled = false;
			base.OnMouseWheel(api, args);
		}
	}
}
