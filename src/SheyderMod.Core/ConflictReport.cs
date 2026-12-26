using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using HarmonyLib;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace SheyderMod.Core;

internal static class ConflictReport
{
	private sealed record Need(string FeatureId, string? Label, string Uniform, params EnumShaderProgram[] Programs);

	private enum ShaderState
	{
		Conflict,
		Applied
	}

	private sealed record ShaderConflict(string File, ShaderState State, string Mods, bool Include = false)
	{
		public string[] Off { get; set; } = Array.Empty<string>();
	}

	private const string LogFolder = "SheyderModLogs";

	private const string LogFile = "conflicts.log";

	internal const string LogPath = "VintagestoryData/SheyderModLogs/conflicts.log";

	private const string OwnModId = "sheydermod";

	private const string LogPrefix = "[SheyderMod";

	private const int MaxLogged = 32;

	private const string VendoredMarker = "SheyderMod: vendored engine ";

	private static readonly string[] VendoredFiles = new string[15]
	{
		"chunkliquid.fsh", "chunkopaque.fsh", "chunkopaque.vsh", "chunktopsoil.fsh", "chunktopsoil.vsh", "chunktransparent.fsh", "entityanimated.fsh", "entityanimated.vsh", "final.fsh", "final.vsh",
		"fogandlight.fsh", "fogandlight.vsh", "instanced.fsh", "standard.fsh", "standard.vsh"
	};

	private static readonly string[] VendoredIncludes = new string[2] { "fogandlight.fsh", "fogandlight.vsh" };

	private static readonly Regex IncludeLine = new Regex("^#include\\s+(.*)", RegexOptions.Multiline);

	private const string IncludeRisk = "Shaders including it may fail to compile or look wrong.";

	private const string DeferredOff = "Deferred Lighting, and with it Dynamic Shadows, Sun Shadows, Cloud Shadows and Shadow Color";

	private static readonly Need[] Needs = new Need[12]
	{
		new Need("bloom", "Bloom", "sm_bloomTex", EnumShaderProgram.Final),
		new Need("volumetricfog", "Volumetric Fog", "vfScatterTex", EnumShaderProgram.Final),
		new Need("colorgrading", "Color Grading", "cg_enabled", EnumShaderProgram.Final),
		new Need("lensflare", "Lens Flare", "lf_Intensity", EnumShaderProgram.Final),
		new Need("waterripples", "Water Ripples", "rp_count", EnumShaderProgram.Chunkliquid),
		new Need("cloudshadows", "Cloud Shadows on water", "cs_on", EnumShaderProgram.Chunkliquid),
		new Need("subsurface", "SubSurface", "tl_Strength", EnumShaderProgram.Chunkopaque),
		new Need("overexposure", "Overexposure", "ox_Strength", EnumShaderProgram.Chunkopaque, EnumShaderProgram.Chunktopsoil),
		new Need("worldfog", "World Fog", "wf_Intensity", EnumShaderProgram.Chunkopaque, EnumShaderProgram.Chunktopsoil, EnumShaderProgram.Chunktransparent, EnumShaderProgram.Chunkliquid, EnumShaderProgram.Entityanimated),
		new Need("specular", "Specular", "specularStrength", EnumShaderProgram.Chunkopaque, EnumShaderProgram.Chunktopsoil, EnumShaderProgram.Entityanimated, EnumShaderProgram.Standard),
		new Need("dynamicshadows", "Dynamic Shadows on glass", "dl_count", EnumShaderProgram.Chunktransparent),
		new Need("deferred", null, "sm_debugBakedBlock", EnumShaderProgram.Chunkopaque, EnumShaderProgram.Chunktopsoil)
	};

	private static readonly List<ShaderConflict> Conflicts = new List<ShaderConflict>();

	private static readonly List<StatusEntry> ForeignPatches = new List<StatusEntry>();

	private static int _includesChecked;

	private static readonly List<StatusEntry> Logged = new List<StatusEntry>();

	private static readonly List<StatusEntry> Errors = new List<StatusEntry>();

	private static bool _reported;

	private static bool _rewriteQueued;

	private static bool _fileConflict;

	internal static ICoreClientAPI? Api { get; private set; }

	internal static IReadOnlyList<GuiInterface>? FeaturePages { get; set; }

	internal static bool HasConflicts
	{
		get
		{
			if (_fileConflict)
			{
				return true;
			}
			lock (Logged)
			{
				return Errors.Count > 0;
			}
		}
	}

	internal static bool TerrainConflict { get; private set; }

	private static bool DeferredNeeds(string file)
	{
		switch (file)
		{
		case "chunkopaque.fsh":
		case "chunktopsoil.fsh":
		case "fogandlight.fsh":
			return true;
		default:
			return false;
		}
	}

	internal static string MarkerOf(string file)
	{
		return "SheyderMod: vendored engine " + file;
	}

	internal static void Begin(ICoreClientAPI api)
	{
		End();
		Api = api;
		api.Logger.EntryAdded += OnLogEntry;
	}

	internal static void End()
	{
		if (Api != null)
		{
			Api.Logger.EntryAdded -= OnLogEntry;
		}
		Api = null;
		FeaturePages = null;
		Conflicts.Clear();
		ForeignPatches.Clear();
		lock (Logged)
		{
			Logged.Clear();
			Errors.Clear();
			_rewriteQueued = false;
		}
		_reported = false;
		_includesChecked = 0;
		_fileConflict = false;
		TerrainConflict = false;
	}

	internal static void Scan(ICoreClientAPI api)
	{
		try
		{
			string[] vendoredFiles = VendoredFiles;
			foreach (string file in vendoredFiles)
			{
				ScanFile(api, file);
			}
			ScanIncludes(api);
		}
		catch (Exception ex)
		{
			Conflicts.Clear();
			api.Logger.Warning("[SheyderMod] Conflict check failed, nothing checked: {0}", ex.Message);
		}
		_fileConflict = Conflicts.Any((ShaderConflict c) => c.State == ShaderState.Conflict);
		TerrainConflict = Conflicts.Any((ShaderConflict c) => c.State == ShaderState.Conflict && DeferredNeeds(c.File));
	}

	internal static void Report(ICoreClientAPI api)
	{
		try
		{
			foreach (ShaderConflict conflict in Conflicts)
			{
				if (conflict.State == ShaderState.Conflict)
				{
					conflict.Off = OffBecauseOf(api, conflict.File);
					api.Logger.Warning("[SheyderMod] {0} comes from {1}. {2} Details: {3}", conflict.File, conflict.Mods, OffSentence(conflict), "VintagestoryData/SheyderModLogs/conflicts.log");
				}
			}
			FindForeignPatches();
			Write(api);
			_reported = true;
		}
		catch (Exception ex)
		{
			api.Logger.Warning("[SheyderMod] Conflict report failed: {0}", ex.Message);
		}
	}

	private static void OnLogEntry(EnumLogType type, string message, object[] args)
	{
		bool flag = message == null;
		if (!flag)
		{
			bool flag2 = (uint)(type - 7) <= 2u;
			flag = !flag2;
		}
		if (flag)
		{
			return;
		}
		string text = Expand(message, args);
		if (!text.StartsWith("[SheyderMod", StringComparison.Ordinal) || text.Contains("VintagestoryData/SheyderModLogs/conflicts.log"))
		{
			return;
		}
		StatusEntry item = new StatusEntry((type == EnumLogType.Warning) ? "Warning" : "Error", text.Substring(text.IndexOf(']') + 1).Trim());
		List<StatusEntry> list = ((type == EnumLogType.Warning) ? Logged : Errors);
		lock (Logged)
		{
			if (list.Count >= 32 || list.Contains(item))
			{
				return;
			}
			list.Add(item);
			if (!_reported || _rewriteQueued)
			{
				return;
			}
			_rewriteQueued = true;
		}
		Api?.Event.EnqueueMainThreadTask(RewriteLog, "sheydermod-conflicts");
	}

	private static string Expand(string message, object[] args)
	{
		try
		{
			return (args == null || args.Length == 0) ? message : string.Format(message, args);
		}
		catch (Exception)
		{
			return message;
		}
	}

	private static void RewriteLog()
	{
		lock (Logged)
		{
			_rewriteQueued = false;
		}
		ICoreClientAPI api = Api;
		if (api == null)
		{
			return;
		}
		try
		{
			Write(api);
		}
		catch (Exception ex)
		{
			api.Logger.Warning("[SheyderMod] Conflict report failed: {0}", ex.Message);
		}
	}

	internal static bool Supports(string featureId, IShaderProgram prog)
	{
		if (!_fileConflict)
		{
			return true;
		}
		Need[] needs = Needs;
		foreach (Need need in needs)
		{
			if (need.FeatureId == featureId)
			{
				return prog.HasUniform(need.Uniform);
			}
		}
		return true;
	}

	internal static bool IsOurs(ICoreClientAPI api, string file)
	{
		return api.Assets.TryGet(new AssetLocation("game", "shaders/" + file))?.ToText().Contains(MarkerOf(file)) ?? false;
	}

	internal static string? OwnSource(ICoreClientAPI api, string file)
	{
		string value = MarkerOf(file);
		foreach (var item2 in Copies(api, "shaders/" + file))
		{
			string item = item2.Source;
			if (item.Contains(value))
			{
				return item;
			}
		}
		return null;
	}

	internal static string LogText()
	{
		ICoreClientAPI api = Api;
		if (api == null)
		{
			return "";
		}
		return Compose(api);
	}

	internal static List<StatusEntry> ConflictEntries()
	{
		List<StatusEntry> list = (from c in Conflicts
			where c.State == ShaderState.Conflict
			select new StatusEntry(c.File, "Replaced by " + c.Mods + ". " + OffSentence(c))).ToList();
		lock (Logged)
		{
			list.AddRange(Errors);
			return list;
		}
	}

	internal static List<StatusEntry> WarningEntries()
	{
		lock (Logged)
		{
			return Logged.ToList();
		}
	}

	private static void ScanFile(ICoreClientAPI api, string file)
	{
		string value = MarkerOf(file);
		List<IAssetOrigin> list = new List<IAssetOrigin>();
		foreach (string item2 in PathsOf(file))
		{
			foreach (var item3 in Copies(api, item2))
			{
				var (item, _) = item3;
				if (!item3.Source.Contains(value))
				{
					list.Add(item);
				}
			}
		}
		if (list.Count != 0)
		{
			bool flag = ((file == "chunkopaque.vsh" || file == "chunktopsoil.vsh") ? true : false);
			bool flag2 = flag && EngineCompat.IsAvailable(ModFeature.TerrainVertexShaders);
			bool flag3 = IsOurs(api, file) || (flag2 && IsOurs(api, file.Replace(".vsh", ".fsh")));
			string mods = string.Join(", ", list.Select((IAssetOrigin o) => NameOf(api, o)).Distinct());
			Conflicts.Add(new ShaderConflict(file, flag3 ? ShaderState.Applied : ShaderState.Conflict, mods));
		}
	}

	private static void ScanIncludes(ICoreClientAPI api)
	{
		HashSet<string> hashSet = OwnIncludes(api);
		_includesChecked = Enumerable.Count(hashSet, (string n) => !VendoredFiles.Contains(n));
		Dictionary<string, List<IAssetOrigin>> dictionary = new Dictionary<string, List<IAssetOrigin>>();
		Dictionary<string, bool> dictionary2 = new Dictionary<string, bool>();
		AssetCategory[] array = new AssetCategory[2]
		{
			AssetCategory.shaderincludes,
			AssetCategory.shaders
		};
		foreach (AssetCategory category in array)
		{
			foreach (IAssetOrigin origin in api.Assets.Origins)
			{
				if (origin is GameOrigin)
				{
					continue;
				}
				foreach (IAsset asset in origin.GetAssets(category, shouldLoad: false))
				{
					if (!hashSet.Contains(asset.Name))
					{
						continue;
					}
					bool flag = IsOwnInclude(origin, asset);
					dictionary2[asset.Name] = flag;
					if (!flag)
					{
						if (!dictionary.TryGetValue(asset.Name, out var value))
						{
							value = (dictionary[asset.Name] = new List<IAssetOrigin>());
						}
						value.Add(origin);
					}
				}
			}
		}
		foreach (KeyValuePair<string, List<IAssetOrigin>> item in dictionary)
		{
			var (name, source) = item;
			if (!Conflicts.Any((ShaderConflict c) => c.File == name))
			{
				string mods = string.Join(", ", source.Select((IAssetOrigin o) => NameOf(api, o)).Distinct());
				Conflicts.Add(new ShaderConflict(name, dictionary2[name] ? ShaderState.Applied : ShaderState.Conflict, mods, !VendoredFiles.Contains(name)));
			}
		}
	}

	private static HashSet<string> OwnIncludes(ICoreClientAPI api)
	{
		HashSet<string> hashSet = new HashSet<string>(VendoredIncludes);
		List<string> list = new List<string>();
		foreach (IAsset item in api.Assets.GetMany("shaders/", "sheydermod"))
		{
			hashSet.Add(item.Name);
			list.Add(item.ToText());
		}
		string[] vendoredFiles = VendoredFiles;
		foreach (string text in vendoredFiles)
		{
			IAsset asset = api.Assets.TryGet(new AssetLocation("game", "shaders/" + text));
			if (asset != null)
			{
				list.Add(asset.ToText());
			}
		}
		HashSet<string> hashSet2 = new HashSet<string>();
		foreach (string item2 in list)
		{
			foreach (Match item3 in IncludeLine.Matches(item2))
			{
				hashSet2.Add(item3.Groups[1].Value.Trim().ToLowerInvariant());
			}
		}
		hashSet2.IntersectWith(hashSet);
		return hashSet2;
	}

	private static bool IsOwnInclude(IAssetOrigin origin, IAsset asset)
	{
		if (!(asset.Location.Domain == "sheydermod"))
		{
			if (origin.TryLoadAsset(asset))
			{
				return asset.ToText().Contains(MarkerOf(asset.Name));
			}
			return false;
		}
		return true;
	}

	private static IEnumerable<string> PathsOf(string file)
	{
		yield return "shaders/" + file;
		if (file.StartsWith("fogandlight", StringComparison.Ordinal))
		{
			yield return "shaderincludes/" + file;
		}
	}

	private static IEnumerable<(IAssetOrigin Origin, string Source)> Copies(ICoreClientAPI api, string path)
	{
		AssetLocation location = new AssetLocation("game", path);
		foreach (IAssetOrigin origin in api.Assets.Origins)
		{
			if (!(origin is GameOrigin))
			{
				Asset asset = new Asset(null, location, origin)
				{
					FilePath = location.Path
				};
				if (origin.TryLoadAsset(asset))
				{
					yield return (Origin: origin, Source: asset.ToText());
				}
			}
		}
	}

	private static Mod? ModOf(ICoreClientAPI api, IAssetOrigin origin)
	{
		if (!(api.ModLoader is ModLoader modLoader))
		{
			return null;
		}
		string fileName = FileNameOf(modLoader.GetContentArchives(), origin) ?? FileNameOf(modLoader.GetThemeArchives(), origin);
		if (fileName != null)
		{
			return api.ModLoader.Mods.FirstOrDefault((Mod m) => m.FileName == fileName);
		}
		return null;
	}

	private static string? FileNameOf(Vintagestory.API.Datastructures.OrderedDictionary<string, IAssetOrigin> archives, IAssetOrigin origin)
	{
		foreach (KeyValuePair<string, IAssetOrigin> archive in archives)
		{
			if (archive.Value == origin)
			{
				return archive.Key;
			}
		}
		return null;
	}

	private static string NameOf(ICoreClientAPI api, IAssetOrigin origin)
	{
		Mod mod = ModOf(api, origin);
		if (mod == null)
		{
			return GamePaths.RemoveUsername(origin.OriginPath);
		}
		return mod.Info.Name + " " + mod.Info.Version;
	}

	private static string[] OffBecauseOf(ICoreClientAPI api, string file)
	{
		List<string> list = new List<string>();
		if (DeferredNeeds(file))
		{
			list.Add("Deferred Lighting, and with it Dynamic Shadows, Sun Shadows, Cloud Shadows and Shadow Color");
		}
		string text = file.Substring(0, file.IndexOf('.'));
		bool flag = text == "fogandlight";
		Need[] needs = Needs;
		foreach (Need need in needs)
		{
			if (need.Label == null)
			{
				continue;
			}
			EnumShaderProgram[] programs = need.Programs;
			for (int j = 0; j < programs.Length; j++)
			{
				EnumShaderProgram program = programs[j];
				if (flag || program.ToString().Equals(text, StringComparison.OrdinalIgnoreCase))
				{
					IShaderProgram engineShader = api.Render.GetEngineShader(program);
					if (engineShader != null && !engineShader.HasUniform(need.Uniform))
					{
						list.Add(need.Label);
						break;
					}
				}
			}
		}
		return list.ToArray();
	}

	private static void FindForeignPatches()
	{
		foreach (MethodBase allPatchedMethod in Harmony.GetAllPatchedMethods())
		{
			ReadOnlyCollection<string> readOnlyCollection = Harmony.GetPatchInfo(allPatchedMethod)?.Owners;
			if (readOnlyCollection != null && readOnlyCollection.Contains("sheydermod"))
			{
				string[] array = readOnlyCollection.Where((string o) => o != "sheydermod").ToArray();
				if (array.Length != 0)
				{
					ForeignPatches.Add(new StatusEntry(allPatchedMethod.DeclaringType?.Name + "." + allPatchedMethod.Name, "Also patched by " + string.Join(", ", array) + "."));
				}
			}
		}
		ForeignPatches.Sort((StatusEntry a, StatusEntry b) => string.CompareOrdinal(a.Title, b.Title));
	}

	private static void Write(ICoreClientAPI api)
	{
		File.WriteAllText(Path.Combine(api.GetOrCreateDataPath("SheyderModLogs"), "conflicts.log"), Compose(api));
	}

	private static string Compose(ICoreClientAPI api)
	{
		int num = Enumerable.Count(Conflicts, (ShaderConflict c) => c.State == ShaderState.Conflict && !c.Include);
		int num2 = Enumerable.Count(Conflicts, (ShaderConflict c) => c.State == ShaderState.Conflict && c.Include);
		StringBuilder stringBuilder = new StringBuilder();
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder3 = stringBuilder2;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(22, 3, stringBuilder2);
		handler.AppendLiteral("SheyderMod ");
		handler.AppendFormatted(api.ModLoader.GetMod("sheydermod")?.Info.Version);
		handler.AppendLiteral(" | Game ");
		handler.AppendFormatted("1.22.7");
		handler.AppendLiteral(" | ");
		handler.AppendFormatted(DateTime.Now, "yyyy-MM-dd HH:mm:ss");
		stringBuilder3.AppendLine(ref handler);
		stringBuilder.AppendLine();
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder4 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(46, 3, stringBuilder2);
		handler.AppendLiteral("Vendored shaders: ");
		handler.AppendFormatted(VendoredFiles.Length);
		handler.AppendLiteral(" checked, ");
		handler.AppendFormatted(VendoredFiles.Length - num);
		handler.AppendLiteral(" from mod, ");
		handler.AppendFormatted(num);
		handler.AppendLiteral(" extern");
		stringBuilder4.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder5 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(45, 3, stringBuilder2);
		handler.AppendLiteral("Shader includes: ");
		handler.AppendFormatted(_includesChecked);
		handler.AppendLiteral(" checked, ");
		handler.AppendFormatted(_includesChecked - num2);
		handler.AppendLiteral(" from mod, ");
		handler.AppendFormatted(num2);
		handler.AppendLiteral(" extern");
		stringBuilder5.AppendLine(ref handler);
		AppendConflicts(stringBuilder, ShaderState.Conflict, "CONFLICT");
		AppendConflicts(stringBuilder, ShaderState.Applied, "APPLIED");
		List<string> lines;
		lock (Logged)
		{
			lines = Logged.Select(Line).ToList();
		}
		AppendSection(stringBuilder, "LOGGED WARNINGS", lines);
		AppendSection(stringBuilder, "FOREIGN PATCHES on engine methods SheyderMod patches", ForeignPatches.Select(Line).ToList());
		List<string> list = new List<string>();
		if (TerrainVertexShaderPatch.NoEdgeFade)
		{
			list.Add("Terrain edge fade off for Distant Vistas");
		}
		AppendSection(stringBuilder, "ADJUSTED", list);
		AppendSection(stringBuilder, "MODS", SortedNames(api.ModLoader.Mods.Select((Mod m) => m.Info.Name + " " + m.Info.Version)));
		AppendSection(stringBuilder, "ACTIVE FEATURES", SortedNames(from p in FeaturePages ?? Array.Empty<GuiInterface>()
			where p.Enabled
			select p.EffectName));
		AppendSection(stringBuilder, "GRAPHICS SETTINGS", GraphicsSettings());
		AppendSection(stringBuilder, "GRAPHICS CARD", GraphicsCard());
		return stringBuilder.ToString();
	}

	private static List<string> SortedNames(IEnumerable<string> names)
	{
		return names.OrderBy((string n) => n, StringComparer.OrdinalIgnoreCase).ToList();
	}

	private static List<string> GraphicsSettings()
	{
		int num = 22;
		List<string> list = new List<string>(num);
		CollectionsMarshal.SetCount(list, num);
		Span<string> span = CollectionsMarshal.AsSpan(list);
		span[0] = FormattableString.Invariant($"Resolution: {ClientSettings.ScreenWidth}x{ClientSettings.ScreenHeight}");
		span[1] = FormattableString.Invariant($"SSAA: {ClientSettings.SSAA}");
		span[2] = FormattableString.Invariant($"View distance: {ClientSettings.ViewDistance}");
		span[3] = FormattableString.Invariant($"Field of view: {ClientSettings.FieldOfView}");
		span[4] = FormattableString.Invariant($"Max FPS: {ClientSettings.MaxFPS}");
		span[5] = FormattableString.Invariant($"VSync: {ClientSettings.VsyncMode}");
		span[6] = FormattableString.Invariant($"SSAO: {ClientSettings.SSAOQuality}");
		span[7] = FormattableString.Invariant($"Shadows: {ClientSettings.ShadowMapQuality}");
		span[8] = FormattableString.Invariant($"God rays: {ClientSettings.GodRayQuality}");
		span[9] = FormattableString.Invariant($"Bloom: {ClientSettings.Bloom}");
		span[10] = FormattableString.Invariant($"FXAA: {ClientSettings.FXAA}");
		span[11] = FormattableString.Invariant($"Waving foliage: {ClientSettings.WavingFoliage}");
		span[12] = FormattableString.Invariant($"Liquid foam and shine: {ClientSettings.LiquidFoamAndShinyEffect}");
		span[13] = FormattableString.Invariant($"Dynamic lights: {ClientSettings.MaxDynamicLights}");
		span[14] = FormattableString.Invariant($"Clouds: {ClientSettings.CloudRenderMode}");
		span[15] = FormattableString.Invariant($"LOD bias: {ClientSettings.LodBias}");
		span[16] = FormattableString.Invariant($"LOD bias far: {ClientSettings.LodBiasFar}");
		span[17] = FormattableString.Invariant($"Occlusion culling: {ClientSettings.Occlusionculling}");
		span[18] = FormattableString.Invariant($"SSBOs allowed: {ClientSettings.AllowSSBOs}");
		span[19] = FormattableString.Invariant($"Gamma: {ClientSettings.GammaLevel}");
		span[20] = FormattableString.Invariant($"Brightness: {ClientSettings.BrightnessLevel}");
		span[21] = FormattableString.Invariant($"Contrast: {ClientSettings.ExtraContrastLevel}");
		return list;
	}

	private static List<string> GraphicsCard()
	{
		int num = 4;
		List<string> list = new List<string>(num);
		CollectionsMarshal.SetCount(list, num);
		Span<string> span = CollectionsMarshal.AsSpan(list);
		span[0] = "Renderer: " + GL.GetString(StringName.Renderer);
		span[1] = "Vendor: " + GL.GetString(StringName.Vendor);
		span[2] = "OpenGL: " + GL.GetString(StringName.Version);
		span[3] = "GLSL: " + GL.GetString(StringName.ShadingLanguageVersion);
		return list;
	}

	private static void AppendConflicts(StringBuilder text, ShaderState state, string title)
	{
		List<string> list = new List<string>();
		foreach (ShaderConflict item in Conflicts.Where((ShaderConflict c) => c.State == state))
		{
			list.Add($"{item.File,-22}{item.Mods}");
			if (state == ShaderState.Conflict)
			{
				list.Add(item.Include ? "  Shaders including it may fail to compile or look wrong." : ("  off: " + ((item.Off.Length != 0) ? string.Join(", ", item.Off) : "nothing")));
			}
		}
		if (state == ShaderState.Conflict)
		{
			lock (Logged)
			{
				list.AddRange(Errors.Select(Line));
			}
		}
		AppendSection(text, title, list);
	}

	private static void AppendSection(StringBuilder text, string title, List<string> lines)
	{
		text.AppendLine();
		text.AppendLine(title);
		if (lines.Count == 0)
		{
			text.AppendLine("  none");
		}
		foreach (string line in lines)
		{
			text.AppendLine("  " + line);
		}
	}

	private static string Line(StatusEntry entry)
	{
		return entry.Title + ": " + entry.Detail;
	}

	private static string OffSentence(ShaderConflict c)
	{
		if (!c.Include)
		{
			if (c.Off.Length == 0)
			{
				return "Nothing was switched off.";
			}
			return "Off: " + string.Join(", ", c.Off) + ".";
		}
		return "Shaders including it may fail to compile or look wrong.";
	}
}
