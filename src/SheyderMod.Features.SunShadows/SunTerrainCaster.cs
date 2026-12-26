using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Core.Utils;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.SunShadows;

internal sealed class SunTerrainCaster
{
	private struct Part
	{
		public double Key;

		public int StartByte;

		public int Size;
	}

	private readonly struct PassDraw(ClientMain game, ShadowLevel level, bool withDetail, ShaderProgram prog, int originLoc, bool bindAtlas, bool sort)
	{
		public readonly Vec3d Cam = game.EntityPlayer.CameraPos;

		public readonly int PlayerDim = game.EntityPlayer.Pos.Dimension;

		public readonly ChunkLodRule Lod = ChunkLodRule.For(game, withDetail);

		public readonly ShadowLevel Level = level;

		public readonly ShaderProgram Prog = prog;

		public readonly int OriginLoc = originLoc;

		public readonly bool BindAtlas = bindAtlas;

		public readonly bool Sort = sort;
	}

	internal const string CutoutShaderName = "chunksunshadow";

	internal const string DepthShaderName = "chunksunshadowdepth";

	private static readonly int[] SolidPasses = new int[2] { 0, 5 };

	private static readonly int[] CutoutPasses = new int[2] { 2, 1 };

	private readonly ICoreClientAPI _capi;

	private Part[] _parts = new Part[256];

	private static readonly IComparer<Part> NearestToLightFirst = Comparer<Part>.Create((Part a, Part b) => b.Key.CompareTo(a.Key));

	private int[] _starts = new int[512];

	private int[] _sizes = new int[256];

	private ShaderProgramBase? _prev;

	private const double FrontFacePushBlocks = 0.5;

	internal SunTerrainCaster(ICoreClientAPI capi)
	{
		_capi = capi;
	}

	internal void Draw(ClientMain game, ChunkRenderer chunks, ShadowLevel level, bool withDetail, ShaderProgram depthProg, ShaderProgram cutoutProg, SunShadowsConfig cfg)
	{
		Begin(game);
		try
		{
			DrawSolid(game, chunks, level, withDetail, depthProg, cutoutProg, cfg);
			DrawCutoutPasses(game, chunks, level, withDetail, cutoutProg, cfg);
		}
		finally
		{
			End(game);
		}
	}

	private void Begin(ClientMain game)
	{
		_prev = ShaderProgramBase.CurrentShaderProgram;
		_prev?.Stop();
		ClientPlatformAbstract platform = game.Platform;
		platform.GlDepthMask(flag: true);
		platform.GlEnableDepthTest();
		platform.GlToggleBlend(on: false);
		platform.GlDisableCullFace();
	}

	private void End(ClientMain game)
	{
		ShaderProgramBase currentShaderProgram = ShaderProgramBase.CurrentShaderProgram;
		if (currentShaderProgram != null && currentShaderProgram != _prev)
		{
			currentShaderProgram.Stop();
		}
		ClientPlatformAbstract platform = game.Platform;
		platform.GlDisableCullFace();
		platform.GlToggleBlend(on: true);
		_prev?.Use();
		_prev = null;
	}

	private void DrawSolid(ClientMain game, ChunkRenderer chunks, ShadowLevel level, bool withDetail, ShaderProgram depthProg, ShaderProgram cutoutProg, SunShadowsConfig cfg)
	{
		ShaderProgram shaderProgram = (cfg.DepthOnlySolids ? depthProg : cutoutProg);
		shaderProgram.Use();
		shaderProgram.UniformMatrix("mvpMatrix", level.Mvp);
		shaderProgram.Uniform("ss_frontPush", (float)(1.0 / Math.Max(1.0, level.DepthSpan)));
		if (!cfg.DepthOnlySolids)
		{
			SetPadding(shaderProgram);
		}
		int originLoc = OriginLocation(shaderProgram);
		PassDraw d = new PassDraw(game, level, withDetail, shaderProgram, originLoc, !cfg.DepthOnlySolids, cfg.SortFrontToBack);
		for (int i = 0; i < SolidPasses.Length; i++)
		{
			DrawPass(chunks, SolidPasses[i], in d);
		}
		shaderProgram.Stop();
	}

	private void DrawCutoutPasses(ClientMain game, ChunkRenderer chunks, ShadowLevel level, bool withDetail, ShaderProgram cutoutProg, SunShadowsConfig cfg)
	{
		cutoutProg.Use();
		cutoutProg.UniformMatrix("mvpMatrix", level.Mvp);
		cutoutProg.Uniform("ss_frontPush", 0f);
		SetPadding(cutoutProg);
		int originLoc = OriginLocation(cutoutProg);
		PassDraw d = new PassDraw(game, level, withDetail, cutoutProg, originLoc, bindAtlas: true, cfg.SortFrontToBack);
		for (int i = 0; i < CutoutPasses.Length; i++)
		{
			DrawPass(chunks, CutoutPasses[i], in d);
		}
		cutoutProg.Stop();
	}

	private void DrawPass(ChunkRenderer chunks, int pass, in PassDraw d)
	{
		if (pass >= chunks.poolsByRenderPass.Length)
		{
			return;
		}
		MeshDataPoolManager[] array = chunks.poolsByRenderPass[pass];
		int[] textureIds = chunks.textureIds;
		double x = d.Cam.X;
		double y = d.Cam.Y;
		double z = d.Cam.Z;
		int visibleBufIndex = ModelDataPoolLocation.VisibleBufIndex;
		for (int i = 0; i < array.Length; i++)
		{
			MeshDataPoolManager meshDataPoolManager = array[i];
			if (meshDataPoolManager == null || (d.BindAtlas && i >= textureIds.Length))
			{
				continue;
			}
			List<MeshDataPool> list = TerrainPoolAccess.Pools(meshDataPoolManager);
			bool flag = false;
			for (int j = 0; j < list.Count; j++)
			{
				MeshDataPool pool = list[j];
				int num = TerrainPoolAccess.DimensionId(pool);
				if (num == 1 || num != d.PlayerDim)
				{
					continue;
				}
				List<ModelDataPoolLocation> list2 = TerrainPoolAccess.Locations(pool);
				int count = list2.Count;
				if (count == 0)
				{
					continue;
				}
				if (_parts.Length < count)
				{
					_parts = new Part[Math.Max(count, _parts.Length * 2)];
				}
				int num2 = 0;
				for (int k = 0; k < count; k++)
				{
					ModelDataPoolLocation modelDataPoolLocation = list2[k];
					if (!modelDataPoolLocation.Hide && modelDataPoolLocation.CullVisible[visibleBufIndex] && d.Lod.Draws(modelDataPoolLocation.LodLevel, in modelDataPoolLocation.FrustumCullSphere) && d.Level.Casts(in modelDataPoolLocation.FrustumCullSphere, x, y, z, out var towardLight))
					{
						ref Part reference = ref _parts[num2++];
						reference.Key = towardLight;
						reference.StartByte = modelDataPoolLocation.IndicesStart * 4;
						reference.Size = modelDataPoolLocation.IndicesEnd - modelDataPoolLocation.IndicesStart;
					}
				}
				if (num2 != 0)
				{
					if (d.Sort && num2 > 1)
					{
						Array.Sort(_parts, 0, num2, NearestToLightFirst);
					}
					if (_sizes.Length < num2)
					{
						int num3 = Math.Max(num2, _sizes.Length * 2);
						_sizes = new int[num3];
						_starts = new int[num3 * 2];
					}
					int[] starts = _starts;
					int[] sizes = _sizes;
					for (int l = 0; l < num2; l++)
					{
						starts[l * 2] = _parts[l].StartByte;
						sizes[l] = _parts[l].Size;
					}
					if (d.BindAtlas && !flag)
					{
						d.Prog.BindTexture2D("tex2d", textureIds[i], 0);
						flag = true;
					}
					Vec3i vec3i = TerrainPoolAccess.PoolOrigin(pool);
					GL.Uniform3(d.OriginLoc, (float)((double)vec3i.X - x), (float)((double)(vec3i.Y + num * 32768) - y), (float)((double)vec3i.Z - z));
					_capi.Render.RenderMesh(TerrainPoolAccess.ModelRef(pool), starts, sizes, num2);
				}
			}
		}
	}

	private void SetPadding(ShaderProgram prog)
	{
		prog.Uniform("subpixelPaddingX", _capi.BlockTextureAtlas.SubPixelPaddingX);
		prog.Uniform("subpixelPaddingY", _capi.BlockTextureAtlas.SubPixelPaddingY);
	}

	private static int OriginLocation(ShaderProgram prog)
	{
		if (!prog.uniformLocations.TryGetValue("origin", out var value))
		{
			return -1;
		}
		return value;
	}
}
