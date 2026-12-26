using System;
using SheyderMod.Core.Utils;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Core;

public sealed class ModContext : IDisposable
{
	private ClientPlatformWindows? _platform;

	public ICoreClientAPI Api { get; }

	public Func<ConfigLoader> Config { get; }

	public Provider Frame { get; }

	public ShaderCache Shaders { get; }

	public FrameBufferPool Buffers { get; }

	public MatrixCache Matrices { get; }

	public RenderScope Scope { get; }

	public PostProcessHook Post { get; }

	public FeatureProfiler Profiler { get; }

	public ClientPlatformWindows? Platform => _platform ?? (_platform = Api.GetClientPlatformWindows());

	public MeshRef? ScreenQuad => Platform?.GetScreenQuad();

	public ModContext(ICoreClientAPI api, Func<ConfigLoader> config)
	{
		Api = api;
		Config = config;
		Frame = new Provider(api);
		Shaders = new ShaderCache(api);
		Buffers = new FrameBufferPool(api);
		Matrices = new MatrixCache(api);
		Scope = new RenderScope(this);
		Profiler = new FeatureProfiler(api, config);
		Post = new PostProcessHook(Scope, api.Logger, Profiler);
	}

	public GlStateGuard NewGuard()
	{
		return new GlStateGuard();
	}

	public void Dispose()
	{
		Post.Clear();
		Profiler.Dispose();
		Shaders.Dispose();
		Buffers.Dispose();
	}
}
