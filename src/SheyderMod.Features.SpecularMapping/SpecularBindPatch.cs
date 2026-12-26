using System;
using System.Collections.Generic;
using HarmonyLib;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Core;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.SpecularMapping;

[EngineBinding(ModFeature.Specular)]
[HarmonyPatch(typeof(ShaderProgramBase), "BindTexture2D", new Type[]
{
	typeof(string),
	typeof(int),
	typeof(int)
})]
internal static class SpecularBindPatch
{
	private sealed class SpecularProgram(bool pushSun)
	{
		public ShaderProgramBase? Program;

		private int _programId;

		private int _locTex = -1;

		private int _locBloom = -1;

		private int _locStrength = -1;

		private int _locMapOn = -1;

		private int _locEye = -1;

		private int _locSun = -1;

		private int _frameSent = -1;

		private int _staticsSent = -1;

		public void Track(ShaderProgramBase? program)
		{
			if (program != Program || (program?.ProgramId ?? 0) != _programId)
			{
				Program = program;
				Resolve();
			}
		}

		public bool WaitsFor(int frame)
		{
			if (Program != null)
			{
				return _frameSent != frame;
			}
			return false;
		}

		public bool Push()
		{
			if (Program.ProgramId != _programId)
			{
				Resolve();
			}
			if (_staticsSent != _staticVersion)
			{
				_staticsSent = _staticVersion;
				if (_locTex >= 0)
				{
					GL.Uniform1(_locTex, 7);
				}
				if (_locBloom >= 0)
				{
					GL.Uniform1(_locBloom, _bloomScale);
				}
			}
			if (_frameSent == _frame)
			{
				return false;
			}
			_frameSent = _frame;
			if (_locStrength >= 0)
			{
				GL.Uniform1(_locStrength, _strength);
			}
			if (_locMapOn >= 0)
			{
				GL.Uniform1(_locMapOn, _mapOn);
			}
			if (_locEye >= 0)
			{
				GL.Uniform3(_locEye, _eyeX, _eyeY, _eyeZ);
			}
			if (_locSun >= 0)
			{
				GL.Uniform3(_locSun, _sunX, _sunY, _sunZ);
			}
			return true;
		}

		private void Resolve()
		{
			_programId = Program?.ProgramId ?? 0;
			_frameSent = (_staticsSent = -1);
			if (Program != null)
			{
				Dictionary<string, int> uniformLocations = Program.uniformLocations;
				_locTex = Location(uniformLocations, "specularTex");
				_locBloom = Location(uniformLocations, "sm_BloomScale");
				_locStrength = Location(uniformLocations, "specularStrength");
				_locMapOn = Location(uniformLocations, "sm_specMapOn");
				_locEye = Location(uniformLocations, "sm_eyeOffset");
				_locSun = (pushSun ? Location(uniformLocations, "sunPosition") : (-1));
			}
		}

		private static int Location(Dictionary<string, int> locations, string name)
		{
			if (!locations.TryGetValue(name, out var value))
			{
				return -1;
			}
			return value;
		}
	}

	internal static bool Active;

	internal static readonly Dictionary<int, int> SpecularByAtlasTexId = new Dictionary<int, int>();

	internal static int FallbackBlackTexId;

	internal const int SpecularTextureUnit = 7;

	internal const int Chunkopaque = 0;

	internal const int Chunktopsoil = 1;

	internal const int Entityanimated = 2;

	internal const int Standard = 3;

	internal const int FpHands = 4;

	internal const int FpItems = 5;

	private static readonly SpecularProgram[] Programs = new SpecularProgram[6]
	{
		new SpecularProgram(pushSun: false),
		new SpecularProgram(pushSun: true),
		new SpecularProgram(pushSun: true),
		new SpecularProgram(pushSun: true),
		new SpecularProgram(pushSun: true),
		new SpecularProgram(pushSun: true)
	};

	private static int _frame;

	private static int _staticVersion;

	private static float _strength;

	private static float _mapOn;

	private static float _bloomScale;

	private static float _eyeX;

	private static float _eyeY;

	private static float _eyeZ;

	private static float _sunX;

	private static float _sunY;

	private static float _sunZ;

	private static int _pending;

	internal static void Track(int slot, ShaderProgramBase? program)
	{
		Programs[slot].Track(program);
		RecountPending();
	}

	internal static void Untrack()
	{
		SpecularProgram[] programs = Programs;
		for (int i = 0; i < programs.Length; i++)
		{
			programs[i].Track(null);
		}
		_pending = 0;
	}

	internal static void Reset()
	{
		Active = false;
		Untrack();
		_strength = (_mapOn = 0f);
	}

	internal static void PublishFrame(float strength, float mapOn, Vec3f camera, Vec3f sun)
	{
		_frame++;
		_strength = strength;
		_mapOn = mapOn;
		_eyeX = camera.X;
		_eyeY = camera.Y;
		_eyeZ = camera.Z;
		_sunX = sun.X;
		_sunY = sun.Y;
		_sunZ = sun.Z;
		RecountPending();
	}

	internal static void PublishStatics(float bloomScale)
	{
		_staticVersion++;
		_bloomScale = bloomScale;
	}

	[HarmonyPostfix]
	private static void Postfix(ShaderProgramBase __instance, int textureId, int textureNumber)
	{
		if (textureNumber != 0 || (!Active && _pending == 0))
		{
			return;
		}
		SpecularProgram specularProgram = Find(__instance);
		if (specularProgram == null)
		{
			return;
		}
		if (ShaderProgramBase.CurrentShaderProgram == __instance && specularProgram.Push())
		{
			RecountPending();
		}
		if (Active)
		{
			if (!SpecularByAtlasTexId.TryGetValue(textureId, out var value))
			{
				value = FallbackBlackTexId;
			}
			GL.ActiveTexture(TextureUnit.Texture7);
			GL.BindTexture(TextureTarget.Texture2D, value);
			GL.ActiveTexture((TextureUnit)(33984 + textureNumber));
		}
	}

	private static SpecularProgram? Find(ShaderProgramBase instance)
	{
		SpecularProgram[] programs = Programs;
		foreach (SpecularProgram specularProgram in programs)
		{
			if (specularProgram.Program == instance)
			{
				return specularProgram;
			}
		}
		return null;
	}

	private static void RecountPending()
	{
		int num = 0;
		SpecularProgram[] programs = Programs;
		for (int i = 0; i < programs.Length; i++)
		{
			if (programs[i].WaitsFor(_frame))
			{
				num++;
			}
		}
		_pending = num;
	}
}
