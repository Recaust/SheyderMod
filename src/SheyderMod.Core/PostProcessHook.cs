using System;
using System.Collections.Generic;
using Vintagestory.API.Common;

namespace SheyderMod.Core;

public sealed class PostProcessHook
{
	private readonly record struct Entry(PostStep Step, string Key);

	internal static PostProcessHook? Active;

	private readonly RenderScope _scope;

	private readonly ILogger _logger;

	private readonly FeatureProfiler _profiler;

	private readonly List<Entry> _postprocessing = new List<Entry>();

	private readonly List<Entry> _finalComposition = new List<Entry>();

	public PostProcessHook(RenderScope scope, ILogger logger, FeatureProfiler profiler)
	{
		_scope = scope;
		_logger = logger;
		_profiler = profiler;
		Active = this;
	}

	public void Register(IPostEffect effect, string id)
	{
		foreach (PostStep step in effect.Steps)
		{
			List<Entry> list = ((step.Slot == PostSlot.Postprocessing) ? _postprocessing : _finalComposition);
			string text = ((step.Slot == PostSlot.Postprocessing) ? "pp" : "final");
			string key = id + "/" + text;
			_profiler.DefineSlot(key, id, text, gpuTracked: true);
			list.Add(new Entry(step, key));
			list.Sort((Entry a, Entry b) => a.Step.Order.CompareTo(b.Step.Order));
		}
	}

	internal void RunPostprocessing()
	{
		Run(_postprocessing);
	}

	internal void RunFinalComposition()
	{
		Run(_finalComposition);
	}

	private void Run(List<Entry> steps)
	{
		if (steps.Count == 0 || !EngineCompat.IsAvailable(ModFeature.PostProcess))
		{
			return;
		}
		for (int i = 0; i < steps.Count; i++)
		{
			try
			{
				using (_profiler.Measure(steps[i].Key))
				{
					steps[i].Step.Execute(_scope);
				}
			}
			catch (Exception ex)
			{
				_logger.Warning("[SheyderMod] post-effect step failed: " + ex.Message);
			}
		}
	}

	public void Clear()
	{
		_postprocessing.Clear();
		_finalComposition.Clear();
		if (Active == this)
		{
			Active = null;
		}
	}
}
