using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace SheyderMod.Core;

public sealed class MatrixCache(ICoreClientAPI api)
{
	private readonly ICoreClientAPI _capi = api;

	private readonly float[] _invProjection = Mat4f.Create();

	private readonly float[] _invModelView = Mat4f.Create();

	private long _lastFrameToken = -1L;

	public float[] InvProjection => _invProjection;

	public float[] InvModelView => _invModelView;

	public void EnsureUpdated()
	{
		long inWorldEllapsedMilliseconds = _capi.InWorldEllapsedMilliseconds;
		if (inWorldEllapsedMilliseconds != _lastFrameToken)
		{
			_lastFrameToken = inWorldEllapsedMilliseconds;
			float[] currentProjectionMatrix = _capi.Render.CurrentProjectionMatrix;
			if (currentProjectionMatrix != null)
			{
				Mat4f.Invert(_invProjection, currentProjectionMatrix);
			}
			float[] cameraMatrixOriginf = _capi.Render.CameraMatrixOriginf;
			if (cameraMatrixOriginf != null)
			{
				Mat4f.Invert(_invModelView, cameraMatrixOriginf);
			}
		}
	}
}
