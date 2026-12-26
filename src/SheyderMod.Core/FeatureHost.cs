using System;
using System.Collections.Generic;
using SheyderMod.Gui;
using Vintagestory.API.Client;

namespace SheyderMod.Core;

public sealed class FeatureHost : IRenderer, IDisposable
{
	private sealed class RenderStepRunner(FeatureHost host, IModFeature feature, RenderStep step, string profileKey) : IRenderer, IDisposable
	{
		public double RenderOrder => step.Order;

		public int RenderRange => int.MaxValue;

		public void OnRenderFrame(float dt, EnumRenderStage stage)
		{
			if (!feature.IsEnabled(host._ctx.Config()))
			{
				return;
			}
			host._ctx.Scope.Bind(dt, stage);
			using (host._ctx.Profiler.Measure(profileKey))
			{
				step.Render(dt, host._ctx.Scope);
			}
		}

		public void Dispose()
		{
		}
	}

	private sealed class PhaseRunner(double order, Action<float> run) : IRenderer, IDisposable
	{
		public double RenderOrder => order;

		public int RenderRange => int.MaxValue;

		public void OnRenderFrame(float dt, EnumRenderStage stage)
		{
			run(dt);
		}

		public void Dispose()
		{
		}
	}

	private sealed class UniformEntry(IModFeature feature, IUniformSource source, string uniformKey, TargetSlot[] slots)
	{
		public readonly IModFeature Feature = feature;

		public readonly IUniformSource Source = source;

		public readonly string UniformKey = uniformKey;

		public readonly TargetSlot[] Slots = slots;

		public float Envelope;

		public bool Active;
	}

	private sealed class TargetSlot(EnumShaderProgram which, string? name)
	{
		public readonly EnumShaderProgram Which = which;

		public readonly string? Name = name;

		public bool Failed;

		public bool StaticApplied;

		public int Strikes;

		public string Label => Name ?? Which.ToString();
	}

	private const float FadeSeconds = 0.5f;

	private const int FailureTolerance = 240;

	private const double AfterCameraOrder = 0.005;

	private const double AfterShadowsOrder = -0.5;

	private bool _frameSync;

	private readonly ModContext _ctx;

	private readonly List<IModFeature> _features = new List<IModFeature>();

	private readonly List<UniformEntry> _uniforms = new List<UniformEntry>();

	public IEnumerable<GuiInterface> Pages
	{
		get
		{
			foreach (IModFeature feature in _features)
			{
				if (feature.Page != null)
				{
					yield return feature.Page;
				}
			}
		}
	}

	public double RenderOrder => 0.0;

	public int RenderRange => 9999;

	public FeatureHost(ModContext ctx)
	{
		_ctx = ctx;
		_ctx.Api.Event.ReloadShader += OnShadersReloaded;
	}

	public void Add(IModFeature feature)
	{
		_features.Add(feature);
		if (feature is IUniformSource uniformSource)
		{
			List<TargetSlot> list = new List<TargetSlot>();
			EnumShaderProgram[] targets = uniformSource.Targets;
			foreach (EnumShaderProgram which in targets)
			{
				list.Add(new TargetSlot(which, null));
			}
			string[] programNames = uniformSource.ProgramNames;
			foreach (string name in programNames)
			{
				list.Add(new TargetSlot((EnumShaderProgram)0, name));
			}
			string text = "";
			if (list.Count > 0)
			{
				text = feature.Id + "/uniform";
				_ctx.Profiler.DefineSlot(text, feature.Id, "uniform", gpuTracked: false);
			}
			_uniforms.Add(new UniformEntry(feature, uniformSource, text, list.ToArray()));
		}
	}

	public void RegisterAll()
	{
		_ctx.Api.Event.RegisterRenderer(new PhaseRunner(0.005, (float dt) =>
		{
			if (_frameSync)
			{
				RunUniforms(dt);
			}
		}), EnumRenderStage.Before, "SheyderFeatureHost.AfterCamera");
		_ctx.Api.Event.RegisterRenderer(new PhaseRunner(-0.5, (float _) =>
		{
			if (_frameSync)
			{
				RunAfterShadows();
			}
		}), EnumRenderStage.Opaque, "SheyderFeatureHost.AfterShadows");
		foreach (IModFeature feature in _features)
		{
			feature.Register(_ctx);
			if (feature is IRenderPass renderPass)
			{
				IReadOnlyList<RenderStep> steps = renderPass.Steps;
				for (int num = 0; num < steps.Count; num++)
				{
					RenderStep step = steps[num];
					string text = $"{feature.Id}/{step.Stage}#{num}";
					_ctx.Profiler.DefineSlot(text, feature.Id, step.Stage.ToString(), gpuTracked: true);
					_ctx.Api.Event.RegisterRenderer(new RenderStepRunner(this, feature, step, text), step.Stage, $"Sheyder.{feature.Id}.{step.Stage}");
				}
			}
		}
	}

	public void OnConfigChanged(ConfigLoader cfg)
	{
		foreach (IModFeature feature in _features)
		{
			feature.OnConfigChanged(cfg);
		}
		ResendStatics();
	}

	public void PushUniforms(string id, IShaderProgram prog)
	{
		foreach (UniformEntry uniform in _uniforms)
		{
			if (!(uniform.Feature.Id != id))
			{
				uniform.Source.WriteStatic(prog, (EnumShaderProgram)0, _ctx.Frame);
				uniform.Source.WritePerFrame(prog, (EnumShaderProgram)0, _ctx.Frame, uniform.Envelope);
				break;
			}
		}
	}

	public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
	{
		_ctx.Profiler.BeginFrame();
		_frameSync = _ctx.Config().Core.FrameSync;
		if (!_frameSync)
		{
			RunUniforms(deltaTime);
		}
	}

	private void RunUniforms(float deltaTime)
	{
		ConfigLoader c = _ctx.Config();
		bool flag = false;
		foreach (UniformEntry uniform in _uniforms)
		{
			bool flag2 = uniform.Feature.IsEnabled(c);
			float envelope = uniform.Envelope;
			uniform.Envelope = AdvanceEnvelope(envelope, flag2, deltaTime);
			uniform.Active = flag2 || uniform.Envelope > 0f || envelope > 0f;
			if (uniform.Active)
			{
				flag = true;
			}
		}
		if (!flag)
		{
			return;
		}
		_ctx.Frame.EnsureUpdated(deltaTime);
		foreach (UniformEntry uniform2 in _uniforms)
		{
			if (!uniform2.Active)
			{
				continue;
			}
			using (_ctx.Profiler.Measure(uniform2.UniformKey))
			{
				uniform2.Source.PrepareFrame(deltaTime, _ctx.Frame, uniform2.Envelope);
				TargetSlot[] slots = uniform2.Slots;
				foreach (TargetSlot slot in slots)
				{
					TryPatch(uniform2, slot);
				}
			}
		}
	}

	private void RunAfterShadows()
	{
		foreach (UniformEntry uniform in _uniforms)
		{
			if (uniform.Active)
			{
				uniform.Source.PrepareAfterShadows(_ctx.Frame);
			}
		}
	}

	private void TryPatch(UniformEntry e, TargetSlot slot)
	{
		if (slot.Failed)
		{
			return;
		}
		IShaderProgram shaderProgram = null;
		try
		{
			shaderProgram = ((slot.Name == null) ? _ctx.Api.Render.GetEngineShader(slot.Which) : _ctx.Api.Shader.GetProgramByName(slot.Name));
			if (shaderProgram != null && ConflictReport.Supports(e.Feature.Id, shaderProgram))
			{
				shaderProgram.Use();
				if (!slot.StaticApplied)
				{
					e.Source.WriteStatic(shaderProgram, slot.Which, _ctx.Frame);
					slot.StaticApplied = true;
				}
				e.Source.WritePerFrame(shaderProgram, slot.Which, _ctx.Frame, e.Envelope);
				slot.Strikes = 0;
			}
		}
		catch (Exception ex)
		{
			if (++slot.Strikes >= 240)
			{
				slot.Failed = true;
				slot.StaticApplied = false;
				_ctx.Api.Logger.Error($"[SheyderMod] {e.Feature.Id}/{slot.Label} disabled after {slot.Strikes} consecutive failures: {ex.Message}");
			}
		}
		finally
		{
			try
			{
				shaderProgram?.Stop();
			}
			catch
			{
			}
		}
	}

	private bool OnShadersReloaded()
	{
		ResendStatics();
		return true;
	}

	private void ResendStatics()
	{
		foreach (UniformEntry uniform in _uniforms)
		{
			TargetSlot[] slots = uniform.Slots;
			for (int i = 0; i < slots.Length; i++)
			{
				slots[i].StaticApplied = false;
			}
		}
	}

	private static float AdvanceEnvelope(float current, bool enabled, float deltaTime)
	{
		float num = (enabled ? 1f : 0f);
		float num2 = deltaTime / 0.5f;
		if (current < num)
		{
			return Math.Min(num, current + num2);
		}
		if (current > num)
		{
			return Math.Max(num, current - num2);
		}
		return current;
	}

	public void Dispose()
	{
		_ctx.Api.Event.ReloadShader -= OnShadersReloaded;
		foreach (IModFeature feature in _features)
		{
			feature.Dispose();
		}
		_features.Clear();
		_uniforms.Clear();
	}
}
