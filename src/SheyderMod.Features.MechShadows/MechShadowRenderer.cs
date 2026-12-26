using System;
using System.Collections.Generic;
using SheyderMod.Core;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent.Mechanics;

namespace SheyderMod.Features.MechShadows;

public sealed class MechShadowRenderer : IModFeature, IDisposable, IRenderPass
{
	private const string ShaderName = "mechshadowmap";

	private readonly RenderStep[] _steps;

	private readonly ICoreClientAPI _capi;

	private MechanicalPowerMod? _mechMod;

	public string Id => "mechshadows";

	public GuiInterface? Page => null;

	public IReadOnlyList<RenderStep> Steps => _steps;

	public bool IsEnabled(ConfigLoader c)
	{
		return c.MechShadows.Enabled;
	}

	public void Register(ModContext ctx)
	{
		ctx.Shaders.Preload("mechshadowmap");
	}

	public MechShadowRenderer(ICoreClientAPI api)
	{
		_capi = api;
		_steps = new RenderStep[2]
		{
			new RenderStep(EnumRenderStage.ShadowFar, 0.5, RenderCascade),
			new RenderStep(EnumRenderStage.ShadowNear, 0.5, RenderCascade)
		};
	}

	private void RenderCascade(float deltaTime, RenderScope scope)
	{
		if (!MechRendererAccess.Available)
		{
			return;
		}
		IShaderProgram shaderProgram = scope.Shaders.Get("mechshadowmap");
		if (shaderProgram == null)
		{
			return;
		}
		if (_mechMod == null)
		{
			_mechMod = _capi.ModLoader.GetModSystem<MechanicalPowerMod>();
		}
		MechNetworkRenderer mechNetworkRenderer = _mechMod?.Renderer;
		if (mechNetworkRenderer == null)
		{
			return;
		}
		List<MechBlockRenderer> list = MechRendererAccess.SubRenderers(mechNetworkRenderer);
		if (list.Count == 0)
		{
			return;
		}
		IRenderAPI render = _capi.Render;
		ShaderProgramBase currentShaderProgram = ShaderProgramBase.CurrentShaderProgram;
		currentShaderProgram?.Stop();
		MechBlockRenderer mechBlockRenderer = null;
		try
		{
			shaderProgram.Use();
			shaderProgram.UniformMatrix("projectionMatrix", render.CurrentProjectionMatrix);
			shaderProgram.UniformMatrix("modelViewMatrix", render.CurrentModelviewMatrix);
			shaderProgram.BindTexture2D("tex", _capi.BlockTextureAtlas.Positions[0].atlasTextureId, 0);
			render.GlDisableCullFace();
			for (int i = 0; i < list.Count; i++)
			{
				mechBlockRenderer = list[i];
				mechBlockRenderer.OnRenderFrame(deltaTime, shaderProgram);
			}
		}
		catch (Exception ex)
		{
			EngineCompat.Failed(ModFeature.MechShadows, (mechBlockRenderer == null) ? ex : new InvalidOperationException($"mech renderer {mechBlockRenderer.GetType().FullName} threw in the shadow pass ({ex.GetType().Name}: {ex.Message})", ex));
		}
		finally
		{
			render.GlEnableCullFace();
			shaderProgram.Stop();
			currentShaderProgram?.Use();
		}
	}

	public void Dispose()
	{
	}
}
