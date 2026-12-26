using System;
using HarmonyLib;
using SheyderMod.Core;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.BlockLight.Patches;

[EngineBinding(ModFeature.BlockLightResend)]
[HarmonyPatch(typeof(ClientWorldMap), "OverloadChunkMT")]
internal static class ChunkOverloadPatch
{
	internal static Action<Vec3i, ClientChunk>? OnOverloaded;

	private static void Postfix(Packet_ServerChunk p, ClientChunk newchunk)
	{
		try
		{
			if (newchunk != null && newchunk.LoadedFromServer)
			{
				OnOverloaded?.Invoke(new Vec3i(p.X, p.Y, p.Z), newchunk);
			}
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.BlockLightResend, e);
		}
	}
}
