using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight.Storage;

internal sealed class LightTables
{
	private readonly byte[] _sunBytes;

	private readonly float[] _sunFractions;

	private LightTables(byte[] sunBytes, float[] sunFractions)
	{
		_sunBytes = sunBytes;
		_sunFractions = sunFractions;
	}

	internal static LightTables? TryCreate(ClientWorldMap worldMap)
	{
		float[] sunLightLevels = worldMap.SunLightLevels;
		if (sunLightLevels == null || sunLightLevels.Length <= 0)
		{
			return null;
		}
		byte[] array = new byte[sunLightLevels.Length];
		for (int i = 0; i < sunLightLevels.Length; i++)
		{
			array[i] = (byte)(sunLightLevels[i] * 255.999f);
		}
		return new LightTables(array, sunLightLevels);
	}

	internal int SunByte(byte level)
	{
		if (level < _sunBytes.Length)
		{
			return _sunBytes[level];
		}
		return 0;
	}

	internal float SunFraction(byte level)
	{
		if (level < _sunFractions.Length)
		{
			return _sunFractions[level];
		}
		return 0f;
	}
}
