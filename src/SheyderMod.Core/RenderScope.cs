using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Core;

public sealed class RenderScope(ModContext ctx)
{
	private readonly ModContext _ctx = ctx;

	public float Dt { get; private set; }

	public EnumRenderStage Stage { get; private set; }

	public ICoreClientAPI Api => _ctx.Api;

	public ConfigLoader Config => _ctx.Config();

	public Provider Frame => _ctx.Frame;

	public MatrixCache Matrices => _ctx.Matrices;

	public ShaderCache Shaders => _ctx.Shaders;

	public FrameBufferPool Buffers => _ctx.Buffers;

	public ClientPlatformWindows? Platform => _ctx.Platform;

	public MeshRef? ScreenQuad => _ctx.ScreenQuad;

	public GlStateGuard GuardGlState()
	{
		GlStateGuard glStateGuard = new GlStateGuard();
		glStateGuard.Capture();
		return glStateGuard;
	}

	internal void Bind(float dt, EnumRenderStage stage)
	{
		Dt = dt;
		Stage = stage;
		_ctx.Frame.EnsureUpdated(dt);
		_ctx.Matrices.EnsureUpdated();
	}
}
