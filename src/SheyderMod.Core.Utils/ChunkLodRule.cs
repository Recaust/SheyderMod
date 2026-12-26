using Vintagestory.API.Client;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Core.Utils;

internal readonly struct ChunkLodRule
{
	private readonly bool _known;

	private readonly double _px;

	private readonly double _pz;

	private readonly float _lod0BiasSq;

	private readonly double _lod2BiasSq;

	private readonly bool _withDetail;

	private ChunkLodRule(int blockX, int blockZ, float lod0BiasSq, double lod2BiasSq, bool withDetail)
	{
		_known = true;
		_px = blockX;
		_pz = blockZ;
		_lod0BiasSq = lod0BiasSq;
		_lod2BiasSq = lod2BiasSq;
		_withDetail = withDetail;
	}

	internal static ChunkLodRule For(ClientMain game, bool withDetail)
	{
		FrustumCulling frustumCuller = game.frustumCuller;
		EntityPos entityPos = game.EntityPlayer?.Pos;
		if (frustumCuller == null || entityPos == null)
		{
			return default;
		}
		return new ChunkLodRule((int)entityPos.X, (int)entityPos.Z, frustumCuller.lod0BiasSq, frustumCuller.lod2BiasSq, withDetail);
	}

	internal bool Draws(int lodLevel, in Sphere sphere)
	{
		if (lodLevel == 1 || !_known)
		{
			return true;
		}
		double num = (double)sphere.x - _px;
		double num2 = (double)sphere.z - _pz;
		double num3 = num * num + num2 * num2;
		return lodLevel switch
		{
			0 => _withDetail && _lod0BiasSq > 0f && num3 < (double)(_lod0BiasSq + 1024f), 
			2 => num3 <= _lod2BiasSq, 
			3 => num3 > _lod2BiasSq, 
			_ => true, 
		};
	}
}
