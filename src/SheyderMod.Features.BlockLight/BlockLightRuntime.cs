using System;
using System.Runtime.CompilerServices;
using SheyderMod.Features.BlockLight.Bake;
using SheyderMod.Features.BlockLight.Storage;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight;

internal sealed class BlockLightRuntime : IDisposable
{
	private static volatile BlockLightRuntime? _current;

	private volatile LightTables? _tables;

	private volatile ClientWorldMap? _map;

	internal static BlockLightRuntime? Current => _current;

	internal SunVolume Sun { get; } = new SunVolume();

	internal SunBlockerHeights Blockers { get; } = new SunBlockerHeights();

	internal LightTables? Tables => _tables;

	internal ILogger Logger { get; }

	internal ClientWorldMap? Map => _map;

	internal BlockLightRuntime(ILogger logger)
	{
		Logger = logger;
		_current = this;
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	internal bool IsClientMap(IChunkProvider provider)
	{
		ClientWorldMap map = _map;
		if (map != null)
		{
			return provider == map;
		}
		if (!(provider is ClientWorldMap map2))
		{
			return false;
		}
		_map = map2;
		return true;
	}

	internal LightTables? Bind(ClientWorldMap worldMap)
	{
		if (_map == null)
		{
			_map = worldMap;
		}
		return _tables ?? (_tables = LightTables.TryCreate(worldMap));
	}

	public void Dispose()
	{
		Sun.Clear();
		Blockers.Clear();
		_map = null;
		if (_current == this)
		{
			_current = null;
		}
	}
}
