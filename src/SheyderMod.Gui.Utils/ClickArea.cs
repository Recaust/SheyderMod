using System;
using Cairo;
using Vintagestory.API.Client;

namespace SheyderMod.Gui.Utils;

public sealed class ClickArea(ICoreClientAPI capi, ElementBounds bounds, Action onClick, double radius = 4.0) : GuiElement(capi, bounds)
{
	private LoadedTexture _hover = new LoadedTexture(capi);

	private bool _down;

	public override void ComposeElements(Context ctxStatic, ImageSurface surfaceStatic)
	{
		Bounds.CalcWorldBounds();
		int num = Math.Max(1, (int)Bounds.OuterWidth);
		int num2 = Math.Max(1, (int)Bounds.OuterHeight);
		ImageSurface imageSurface = new ImageSurface(Format.Argb32, num, num2);
		Context context = genContext(imageSurface);
		double num3 = GuiElement.scaled(1.0);
		double num4 = num3 / 2.0;
		double num5 = Math.Min(GuiElement.scaled(radius), (double)Math.Min(num, num2) / 2.0);
		GuiElement.RoundRectangle(context, num4, num4, (double)num - num3, (double)num2 - num3, num5);
		double[] hoverFill = GuiTheme.HoverFill;
		context.SetSourceRGBA(hoverFill[0], hoverFill[1], hoverFill[2], hoverFill[3]);
		context.FillPreserve();
		double[] accent = GuiTheme.Accent;
		context.SetSourceRGBA(accent[0], accent[1], accent[2], 0.6);
		context.LineWidth = num3;
		context.Stroke();
		generateTexture(imageSurface, ref _hover);
		context.Dispose();
		imageSurface.Dispose();
	}

	public override void RenderInteractiveElements(float deltaTime)
	{
		if (IsPositionInside(api.Input.MouseX, api.Input.MouseY))
		{
			api.Render.Render2DTexturePremultipliedAlpha(_hover.TextureId, Bounds);
		}
	}

	public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
	{
		base.OnMouseDownOnElement(api, args);
		_down = true;
		api.Gui.PlaySound("menubutton_down");
	}

	public override void OnMouseUp(ICoreClientAPI api, MouseEvent args)
	{
		bool num = _down && IsPositionInside(args.X, args.Y);
		_down = false;
		if (num)
		{
			args.Handled = true;
			api.Gui.PlaySound("menubutton_press");
			onClick();
		}
	}

	public override void Dispose()
	{
		base.Dispose();
		_hover.Dispose();
	}
}
