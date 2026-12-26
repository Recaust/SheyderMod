using System;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Core;

internal static class ShaderSlotCapacity
{
	internal const int Capacity = 1024;

	private const string ShaderLimitFixModId = "shaderlimitfix";

	private const float WarnShare = 0.9f;

	private const BindingFlags Flags = BindingFlags.Static | BindingFlags.NonPublic;

	private static readonly FieldInfo? NamesField = typeof(ShaderRegistry).GetField("shaderNames", BindingFlags.Static | BindingFlags.NonPublic);

	private static readonly FieldInfo? ProgramsField = typeof(ShaderRegistry).GetField("shaderPrograms", BindingFlags.Static | BindingFlags.NonPublic);

	private static readonly FieldInfo? NextIdField = typeof(ShaderRegistry).GetField("nextPassId", BindingFlags.Static | BindingFlags.NonPublic);

	private static bool _bindingWarned;

	private static bool _owned;

	internal static void Raise(ICoreAPI api)
	{
		ILogger logger = api.Logger;
		_owned = !api.ModLoader.IsModEnabled("shaderlimitfix");
		if (!_owned)
		{
			if (SheyderModSystem.Debug)
			{
				logger.Notification("[SheyderMod] Shader program slots: left to {0}.", "shaderlimitfix");
			}
			return;
		}
		string[] array = NamesField?.GetValue(null) as string[];
		if (array != null)
		{
			ShaderProgram[] array2 = ProgramsField?.GetValue(null) as ShaderProgram[];
			if (array2 != null)
			{
				int num = array2.Length;
				int num2 = Math.Max(1024, Math.Max(array.Length, array2.Length));
				if (array.Length != num2 || array2.Length != num2)
				{
					Array.Resize(ref array, num2);
					Array.Resize(ref array2, num2);
					NamesField.SetValue(null, array);
					ProgramsField.SetValue(null, array2);
					if (SheyderModSystem.Debug)
					{
						logger.Notification("[SheyderMod] Shader program slots raised: {0} -> {1}.", num, num2);
					}
				}
				return;
			}
		}
		WarnBinding(logger);
	}

	internal static void Report(ILogger logger)
	{
		if (!(NextIdField?.GetValue(null) is int num) || !(ProgramsField?.GetValue(null) is ShaderProgram[] array))
		{
			WarnBinding(logger);
			return;
		}
		if (_owned && array.Length < 1024)
		{
			logger.Warning("[SheyderMod] The shader registry holds {0} program slots, fewer than the {1} SheyderMod raised it to: another mod replaced it after StartPre.", array.Length, 1024);
		}
		if ((float)num >= (float)array.Length * 0.9f)
		{
			logger.Warning("[SheyderMod] Shader program slots nearly exhausted: {0} of {1} taken. A registration past the last slot fails with IndexOutOfRange.", num, array.Length);
		}
		else if (SheyderModSystem.Debug)
		{
			logger.Notification("[SheyderMod] Shader program slots: {0} of {1} taken.", num, array.Length);
		}
	}

	private static void WarnBinding(ILogger logger)
	{
		if (!_bindingWarned)
		{
			_bindingWarned = true;
			logger.Warning("[SheyderMod] ShaderRegistry fields not found (game version changed?); the shader program limit stays as the engine set it.");
		}
	}
}
