using System;
using Cairo;
using Vintagestory.API.Client;

namespace SheyderMod.Gui.Utils;

public sealed class TabStatusDots(ICoreClientAPI capi, ElementBounds bounds, GuiTab[] tabs, Func<int, TabLight> lightOf) : GuiElement(capi, bounds)
{
	private const double TabH = 25.0;

	private const double TabSpacing = 5.0;

	private const double Diameter = 8.0;

	private LoadedTexture _on = new LoadedTexture(capi);

	private LoadedTexture _off = new LoadedTexture(capi);

	private LoadedTexture _error = new LoadedTexture(capi);

	private int _size;

	public override void ComposeElements(Context ctxStatic, ImageSurface surfaceStatic)
	{
		Bounds.CalcWorldBounds();
		_size = (int)Math.Ceiling(GuiElement.scaled(8.0)) + 2;
		ComposeDot(ref _on, GuiTheme.StatusOn, lit: true);
		ComposeDot(ref _off, GuiTheme.StatusOff, lit: false);
		ComposeDot(ref _error, GuiTheme.StatusError, lit: true);
	}

	private void ComposeDot(ref LoadedTexture texture, double[] c, bool lit)
	{
		ImageSurface imageSurface = new ImageSurface(Format.Argb32, _size, _size);
		Context context = genContext(imageSurface);
		double num = (double)_size / 2.0;
		double num2 = GuiElement.scaled(8.0) / 2.0;
		double num3 = GuiElement.scaled(1.5);
		context.Arc(num, num, lit ? num2 : (num2 - num3 / 2.0), 0.0, Math.PI * 2.0);
		context.SetSourceRGBA(c[0], c[1], c[2], c[3]);
		if (lit)
		{
			context.Fill();
		}
		else
		{
			context.LineWidth = num3;
			context.Stroke();
		}
		generateTexture(imageSurface, ref texture);
		context.Dispose();
		imageSurface.Dispose();
	}

	public override void RenderInteractiveElements(float deltaTime)
	{
		double num = GuiElement.scaled(25.0);
		double num2 = num + GuiElement.scaled(5.0);
		double posX = Bounds.renderX + (Bounds.InnerWidth - (double)_size) / 2.0;
		double num3 = Bounds.renderY + (num - (double)_size) / 2.0;
		for (int i = 0; i < tabs.Length; i++)
		{
			num3 += tabs[i].PaddingTop;
			LoadedTexture loadedTexture = lightOf(i) switch
			{
				TabLight.On => _on, 
				TabLight.Off => _off, 
				TabLight.Error => _error, 
				_ => null, 
			};
			if (loadedTexture != null)
			{
				api.Render.Render2DTexturePremultipliedAlpha(loadedTexture.TextureId, posX, num3, _size, _size);
			}
			num3 += num2;
		}
	}

	public override bool IsPositionInside(int posX, int posY)
	{
		return false;
	}

	public override void Dispose()
	{
		base.Dispose();
		_on.Dispose();
		_off.Dispose();
		_error.Dispose();
	}
}
