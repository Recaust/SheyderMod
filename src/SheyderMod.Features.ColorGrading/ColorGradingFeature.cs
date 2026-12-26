using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace SheyderMod.Features.ColorGrading;

public sealed class ColorGradingFeature(ICoreClientAPI api, Func<ConfigLoader> getConfig) : IModFeature, IDisposable, IPostEffect
{
	private readonly ICoreClientAPI _capi = api;

	private readonly Func<ConfigLoader> _getConfig = getConfig;

	private static readonly AssetLocation LutAsset = new AssetLocation("sheydermod", "textures/colorgrading/lut.png");

	private const int LutUnit = 9;

	private const int PostOrder = 1000;

	private const int MinLutSize = 2;

	private const int MaxLutSize = 64;

	private PostStep[]? _steps;

	private int _lutTex;

	private int _lutSize;

	private bool _uniformsSet;

	private bool _failed;

	public string Id => "colorgrading";

	public GuiInterface? Page => null;

	public IReadOnlyList<PostStep> Steps
	{
		get
		{
			PostStep[] array = _steps;
			if (array == null)
			{
				PostStep[] array2 = new PostStep[1]
				{
					new PostStep(PostSlot.FinalComposition, 1000, BindLut)
				};
				PostStep[] array3 = array2;
				_steps = array2;
				array = array3;
			}
			return array;
		}
	}

	public bool IsEnabled(ConfigLoader c)
	{
		return c.ColorGrading.Enabled;
	}

	public void Register(ModContext ctx)
	{
		ctx.Post.Register(this, Id);
		_capi.Event.ReloadShader += OnShadersReloaded;
	}

	private bool OnShadersReloaded()
	{
		_uniformsSet = false;
		return true;
	}

	private void BindLut(RenderScope scope)
	{
		if (!_getConfig().ColorGrading.Enabled)
		{
			if (_lutTex != 0 || _uniformsSet)
			{
				Shutdown();
			}
			_failed = false;
		}
		else
		{
			if (_failed)
			{
				return;
			}
			if (_lutTex == 0 && !TryLoadLut())
			{
				_failed = true;
				return;
			}
			if (!_uniformsSet)
			{
				IShaderProgram engineShader = _capi.Render.GetEngineShader(EnumShaderProgram.Final);
				if (engineShader == null)
				{
					return;
				}
				if (!engineShader.HasUniform("cg_enabled"))
				{
					_capi.Logger.Warning("[SheyderMod] Color grading: the Final shader has no colour-grading include (replaced by another mod?), staying off.");
					_failed = true;
					return;
				}
				WriteUniforms(engineShader, on: true);
				_uniformsSet = true;
			}
			GL.ActiveTexture(TextureUnit.Texture9);
			GL.BindTexture(TextureTarget.Texture2D, _lutTex);
			GL.ActiveTexture(TextureUnit.Texture0);
		}
	}

	private void WriteUniforms(IShaderProgram prog, bool on)
	{
		prog.Use();
		try
		{
			if (on)
			{
				float num = _lutSize;
				prog.Uniform("cg_lut", 9);
				prog.Uniform("cg_lutParams", num - 1f, 1f / (num * num), 1f / num, num);
			}
			prog.Uniform("cg_enabled", on ? 1f : 0f);
		}
		finally
		{
			prog.Stop();
		}
	}

	private bool TryLoadLut()
	{
		BitmapExternal bitmapExternal = null;
		try
		{
			IAsset asset = _capi.Assets.TryGet(LutAsset);
			if (asset == null)
			{
				_capi.Logger.Error($"[SheyderMod] Color grading: {LutAsset} not found, staying off.");
				return false;
			}
			bitmapExternal = _capi.Render.BitmapCreateFromPng(asset.Data);
			int height = bitmapExternal.Height;
			if (bitmapExternal.Width != height * height || height < 2 || height > 64)
			{
				_capi.Logger.Error($"[SheyderMod] Color grading: {LutAsset} is {bitmapExternal.Width}x{bitmapExternal.Height}; expected a strip of N tiles of N x N (N*N x N, N {2}-{64}, e.g. 1024x32), staying off.");
				return false;
			}
			int[] pixels = bitmapExternal.Pixels;
			GL.ActiveTexture(TextureUnit.Texture9);
			int num = GL.GenTexture();
			GL.BindTexture(TextureTarget.Texture2D, num);
			GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, height * height, height, 0, PixelFormat.Bgra, PixelType.UnsignedByte, pixels);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, 9729);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, 9729);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, 33071);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, 33071);
			GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMaxLevel, 0);
			GL.ActiveTexture(TextureUnit.Texture0);
			_lutTex = num;
			_lutSize = height;
			_uniformsSet = false;
			return true;
		}
		catch (Exception ex)
		{
			_capi.Logger.Error($"[SheyderMod] Color grading: could not load {LutAsset} ({ex.Message}), staying off.");
			return false;
		}
		finally
		{
			bitmapExternal?.Dispose();
		}
	}

	private void Shutdown()
	{
		try
		{
			if (_uniformsSet)
			{
				_uniformsSet = false;
				IShaderProgram engineShader = _capi.Render.GetEngineShader(EnumShaderProgram.Final);
				if (engineShader != null)
				{
					WriteUniforms(engineShader, on: false);
				}
			}
		}
		finally
		{
			if (_lutTex != 0)
			{
				GL.DeleteTexture(_lutTex);
				_lutTex = 0;
			}
		}
	}

	public void Dispose()
	{
		_capi.Event.ReloadShader -= OnShadersReloaded;
		try
		{
			Shutdown();
		}
		catch
		{
		}
	}
}
