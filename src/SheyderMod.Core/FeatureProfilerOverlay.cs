using System;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Client;

namespace SheyderMod.Core;

public sealed class FeatureProfilerOverlay : IRenderer, IDisposable
{
	private struct Agg
	{
		public double Gpu;

		public double Cpu;

		public bool HasGpu;
	}

	private const long RebuildMs = 200L;

	private readonly ICoreClientAPI _capi;

	private readonly FeatureProfiler _profiler;

	private readonly TextTextureUtil _text;

	private readonly CairoFont _font;

	private LoadedTexture? _tex;

	private long _lastBuild = -1L;

	public double RenderOrder => 1.0;

	public int RenderRange => int.MaxValue;

	public FeatureProfilerOverlay(ICoreClientAPI capi, FeatureProfiler profiler)
	{
		_capi = capi;
		_profiler = profiler;
		_text = new TextTextureUtil(capi);
		_font = CairoFont.WhiteSmallText().WithStroke(new double[4] { 0.0, 0.0, 0.0, 1.0 }, 1.5);
	}

	public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
	{
		if (!_profiler.Active)
		{
			DisposeTex();
			return;
		}
		long elapsedMilliseconds = _capi.ElapsedMilliseconds;
		if (_tex == null || elapsedMilliseconds - _lastBuild >= 200)
		{
			Rebuild();
			_lastBuild = elapsedMilliseconds;
		}
		if (_tex != null)
		{
			int num = _capi.Render.FrameWidth - _tex.Width - 12;
			int num2 = 12;
			_capi.Render.GlToggleBlend(blend: true);
			_capi.Render.Render2DTexturePremultipliedAlpha(_tex.TextureId, num, num2, _tex.Width, _tex.Height);
		}
	}

	private void Rebuild()
	{
		string text = BuildReport(_profiler.Snapshot());
		DisposeTex();
		_tex = _text.GenTextTexture(text, _font, 520);
	}

	private static string BuildReport(List<SlotView> rows)
	{
		Dictionary<string, Agg> dictionary = new Dictionary<string, Agg>();
		foreach (SlotView row in rows)
		{
			dictionary.TryGetValue(row.FeatureId, out var value);
			value.Gpu += row.GpuMs;
			value.Cpu += row.CpuMs;
			value.HasGpu |= row.GpuTracked;
			dictionary[row.FeatureId] = value;
		}
		List<KeyValuePair<string, Agg>> list = new List<KeyValuePair<string, Agg>>(dictionary);
		list.Sort((KeyValuePair<string, Agg> a, KeyValuePair<string, Agg> b) =>
		{
			if (a.Value.HasGpu != b.Value.HasGpu)
			{
				if (!a.Value.HasGpu)
				{
					return 1;
				}
				return -1;
			}
			return (!a.Value.HasGpu) ? b.Value.Cpu.CompareTo(a.Value.Cpu) : b.Value.Gpu.CompareTo(a.Value.Gpu);
		});
		double num = 0.0;
		foreach (KeyValuePair<string, Agg> item in list)
		{
			if (item.Value.HasGpu)
			{
				num += item.Value.Gpu;
			}
		}
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.AppendLine("SheyderMod  (PO)          GPU      CPU");
		stringBuilder.AppendLine("--------------------------------------");
		StringBuilder stringBuilder2;
		StringBuilder.AppendInterpolatedStringHandler handler;
		foreach (KeyValuePair<string, Agg> item2 in list)
		{
			string value2 = (item2.Value.HasGpu ? item2.Value.Gpu.ToString("F2") : "n/a");
			stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder3 = stringBuilder2;
			handler = new StringBuilder.AppendInterpolatedStringHandler(2, 3, stringBuilder2);
			handler.AppendFormatted<string>(Pretty(item2.Key), -16);
			handler.AppendFormatted<string>(value2, 7);
			handler.AppendLiteral("  ");
			handler.AppendFormatted(item2.Value.Cpu, 7, "F3");
			stringBuilder3.AppendLine(ref handler);
		}
		stringBuilder.AppendLine("--------------------------------------");
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder4 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(5, 2, stringBuilder2);
		handler.AppendFormatted<string>("Mod GPU total", -16);
		handler.AppendFormatted(num, 7, "F2");
		handler.AppendLiteral("   ms");
		stringBuilder4.AppendLine(ref handler);
		return stringBuilder.ToString().TrimEnd();
	}

	private static string Pretty(string id)
	{
		if (!string.IsNullOrEmpty(id))
		{
			return char.ToUpperInvariant(id[0]) + id.Substring(1);
		}
		return id;
	}

	private void DisposeTex()
	{
		_tex?.Dispose();
		_tex = null;
	}

	public void Dispose()
	{
		DisposeTex();
	}
}
