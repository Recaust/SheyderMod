using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Core;

public sealed class ShaderCache : IDisposable
{
	private const string DefaultDomain = "sheydermod";

	private readonly ICoreClientAPI _capi;

	private readonly HashSet<string> _names = new HashSet<string>();

	private readonly Dictionary<string, ShaderProgram?> _programs = new Dictionary<string, ShaderProgram>();

	private readonly Dictionary<string, string> _domains = new Dictionary<string, string>();

	public ShaderCache(ICoreClientAPI capi)
	{
		_capi = capi;
		_capi.Event.ReloadShader += OnReloadShaders;
	}

	public void Preload(string name, string? domain = null)
	{
		_names.Add(name);
		_domains[name] = domain ?? "sheydermod";
	}

	public IShaderProgram? Get(string name, string? domain = null)
	{
		if (_programs.TryGetValue(name, out ShaderProgram value))
		{
			return value;
		}
		_names.Add(name);
		if (!_domains.ContainsKey(name))
		{
			_domains[name] = domain ?? "sheydermod";
		}
		ShaderProgram shaderProgram = Compile(name);
		_programs[name] = shaderProgram;
		return shaderProgram;
	}

	public bool IsReady(string name)
	{
		if (_programs.TryGetValue(name, out ShaderProgram value))
		{
			return value != null;
		}
		return false;
	}

	private ShaderProgram? Compile(string name)
	{
		try
		{
			ShaderProgram shaderProgram = (ShaderProgram)_capi.Shader.NewShaderProgram();
			shaderProgram.AssetDomain = _domains[name];
			_capi.Shader.RegisterFileShaderProgram(name, shaderProgram);
			if (!shaderProgram.Compile())
			{
				_capi.Logger.Error("[SheyderMod] shader '" + name + "' failed to compile.");
				return null;
			}
			return shaderProgram;
		}
		catch (Exception ex)
		{
			_capi.Logger.Error("[SheyderMod] shader '" + name + "' load error: " + ex.Message);
			return null;
		}
	}

	private bool OnReloadShaders()
	{
		bool flag = true;
		foreach (string item in new List<string>(_names))
		{
			if (_programs.TryGetValue(item, out ShaderProgram value))
			{
				value?.Dispose();
			}
			ShaderProgram shaderProgram = Compile(item);
			_programs[item] = shaderProgram;
			flag &= shaderProgram != null;
		}
		return flag;
	}

	public void Dispose()
	{
		_capi.Event.ReloadShader -= OnReloadShaders;
		foreach (ShaderProgram value in _programs.Values)
		{
			value?.Dispose();
		}
		_programs.Clear();
		_domains.Clear();
		_names.Clear();
	}
}
