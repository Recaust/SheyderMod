using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Core.Utils;

internal static class PlatformAccess
{
	public static ClientMain GetClient(this ICoreClientAPI api)
	{
		return (ClientMain)api.World;
	}

	public static ClientPlatformWindows? GetClientPlatformWindows(this ICoreClientAPI api)
	{
		return typeof(ClientMain).GetField("Platform", BindingFlags.Instance | BindingFlags.Public)?.GetValue(api.GetClient()) as ClientPlatformWindows;
	}

	public static MeshRef? GetScreenQuad(this ClientPlatformWindows platform)
	{
		return typeof(ClientPlatformWindows).GetField("screenQuad", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(platform) as MeshRef;
	}
}
