using Vintagestory.API.Common;

namespace SheyderMod.Features.BlockLight.Patches;

internal static class DoorRelight
{
	internal static bool Inactive(ICoreAPI? api)
	{
		if (BlockLightGates.DirectionalSun)
		{
			if (api == null)
			{
				return true;
			}
			return api.Side != EnumAppSide.Client;
		}
		return true;
	}
}
