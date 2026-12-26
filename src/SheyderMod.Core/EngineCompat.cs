using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using Vintagestory.API.Common;

namespace SheyderMod.Core;

internal static class EngineCompat
{
	private const int FailureTolerance = 3;

	private static readonly bool[] AvailableFeatures = CreateAvailability();

	private static readonly int[] FailureCounts = new int[AvailableFeatures.Length];

	private static readonly Lock Sync = new Lock();

	internal static ILogger? Logger;

	internal static event Action? AvailabilityChanged;

	internal static bool IsAvailable(ModFeature feature)
	{
		return AvailableFeatures[(int)feature];
	}

	internal static void Failed(ModFeature feature, Exception e)
	{
		int num;
		using (Sync.EnterScope())
		{
			if (!AvailableFeatures[(int)feature])
			{
				return;
			}
			num = ++FailureCounts[(int)feature];
			if (num >= 3)
			{
				AvailableFeatures[(int)feature] = false;
			}
		}
		if (num < 3)
		{
			Logger?.Warning("[SheyderMod] {0} threw ({1}/{2}), keeping it on for now: {3}", feature, num, 3, Explain(e));
		}
		else
		{
			Announce(feature, Explain(e));
		}
	}

	internal static void Disable(ModFeature feature, string reason)
	{
		using (Sync.EnterScope())
		{
			if (!AvailableFeatures[(int)feature])
			{
				return;
			}
			AvailableFeatures[(int)feature] = false;
		}
		Announce(feature, reason);
	}

	internal static void ApplyPatches(Harmony harmony, ILogger logger, System.Func<ModFeature, bool> wanted)
	{
		Logger = logger;
		using (Sync.EnterScope())
		{
			Array.Fill(AvailableFeatures, value: true);
			Array.Clear(FailureCounts);
		}
		int num = 0;
		Type[] typesFromAssembly = AccessTools.GetTypesFromAssembly(typeof(EngineCompat).Assembly);
		foreach (Type type in typesFromAssembly)
		{
			ModFeature? modFeature = type.GetCustomAttribute<EngineBindingAttribute>()?.Feature;
			if (modFeature.HasValue)
			{
				ModFeature valueOrDefault = modFeature.GetValueOrDefault();
				if (!wanted(valueOrDefault))
				{
					using (Sync.EnterScope())
					{
						AvailableFeatures[(int)valueOrDefault] = false;
					}
					if (SheyderModSystem.Debug)
					{
						logger.Notification("[SheyderMod] {0}: patches not applied (feature disabled in config).", valueOrDefault);
					}
					continue;
				}
			}
			try
			{
				if (harmony.CreateClassProcessor(type).Patch().Count > 0 || modFeature.HasValue)
				{
					RuntimeHelpers.RunClassConstructor(type.TypeHandle);
					if (!modFeature.HasValue)
					{
						logger.Error("[SheyderMod] Patch class {0} carries no [EngineBinding], so nothing can be switched off if a game update breaks it.", type.Name);
					}
				}
			}
			catch (Exception e)
			{
				num++;
				string text = Explain(e);
				try
				{
					harmony.CreateClassProcessor(type).Unpatch();
				}
				catch
				{
				}
				if (modFeature.HasValue)
				{
					Disable(modFeature.Value, type.Name + " — " + text);
					continue;
				}
				logger.Error("[SheyderMod] Patch class {0} did not apply and carries no [EngineBinding], so no feature was switched off: {1}", type.Name, text);
			}
		}
		int num2 = 0;
		foreach (MethodBase patchedMethod in harmony.GetPatchedMethods())
		{
			if (SheyderModSystem.Debug)
			{
				logger.Notification("[SheyderMod] Harmony patched: " + patchedMethod.FullDescription());
			}
			num2++;
		}
		if (num == 0)
		{
			if (SheyderModSystem.Debug)
			{
				logger.Notification("[SheyderMod] All engine bindings applied ({0} patched methods).", num2);
			}
		}
		else
		{
			logger.Warning("[SheyderMod] {0} engine binding(s) do not fit this game version; the features that stood on them are off (see the warnings above). {1} patched methods active.", num, num2);
		}
		AvailabilityChanged?.Invoke();
	}

	internal static void SetFamilyPatched(Harmony harmony, System.Func<ModFeature, bool> family, bool patched)
	{
		List<(Type, ModFeature)> list = new List<(Type, ModFeature)>();
		Type[] typesFromAssembly = AccessTools.GetTypesFromAssembly(typeof(EngineCompat).Assembly);
		foreach (Type type in typesFromAssembly)
		{
			ModFeature? modFeature = type.GetCustomAttribute<EngineBindingAttribute>()?.Feature;
			if (modFeature.HasValue)
			{
				ModFeature valueOrDefault = modFeature.GetValueOrDefault();
				if (family(valueOrDefault))
				{
					list.Add((type, valueOrDefault));
				}
			}
		}
		if (!patched)
		{
			foreach (var (type2, modFeature2) in list)
			{
				try
				{
					harmony.CreateClassProcessor(type2).Unpatch();
				}
				catch (Exception e)
				{
					Logger?.Warning("[SheyderMod] {0}: could not remove the patches of {1}: {2}", modFeature2, type2.Name, Explain(e));
				}
			}
			using (Sync.EnterScope())
			{
				foreach (var item3 in list)
				{
					ModFeature item = item3.Item2;
					AvailableFeatures[(int)item] = false;
				}
			}
			if (SheyderModSystem.Debug)
			{
				Logger?.Notification("[SheyderMod] Patches removed for {0} binding class(es) (feature switched off).", list.Count);
			}
			AvailabilityChanged?.Invoke();
			return;
		}
		using (Sync.EnterScope())
		{
			foreach (var item4 in list)
			{
				ModFeature item2 = item4.Item2;
				AvailableFeatures[(int)item2] = true;
				FailureCounts[(int)item2] = 0;
			}
		}
		foreach (var (type3, feature) in list)
		{
			try
			{
				harmony.CreateClassProcessor(type3).Patch();
				RuntimeHelpers.RunClassConstructor(type3.TypeHandle);
			}
			catch (Exception e2)
			{
				try
				{
					harmony.CreateClassProcessor(type3).Unpatch();
				}
				catch
				{
				}
				Disable(feature, type3.Name + " — " + Explain(e2));
			}
		}
		if (SheyderModSystem.Debug)
		{
			Logger?.Notification("[SheyderMod] Patches applied for {0} binding class(es) (feature switched on).", list.Count);
		}
		AvailabilityChanged?.Invoke();
	}

	private static void Announce(ModFeature feature, string reason)
	{
		Logger?.Error("[SheyderMod] {0} switched off — its engine binding does not work on this game version: {1}", feature, reason);
		AvailabilityChanged?.Invoke();
	}

	private static string Explain(Exception e)
	{
		Exception ex = e;
		while (true)
		{
			bool flag = ex.InnerException != null;
			if (flag)
			{
				bool flag2 = ((ex is TypeInitializationException || ex is TargetInvocationException || ex is HarmonyException) ? true : false);
				flag = flag2;
			}
			if (!flag)
			{
				break;
			}
			ex = ex.InnerException;
		}
		return ex.GetType().Name + ": " + ex.Message;
	}

	private static bool[] CreateAvailability()
	{
		bool[] array = new bool[Enum.GetValues<ModFeature>().Length];
		Array.Fill(array, value: true);
		return array;
	}
}
