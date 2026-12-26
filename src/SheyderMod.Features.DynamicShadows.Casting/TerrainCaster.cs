using System;
using System.Collections.Generic;
using System.Diagnostics;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Core;
using SheyderMod.Features.DynamicShadows.Engine;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.DynamicShadows.Casting;

internal sealed class TerrainCaster : IDisposable
{
	private const string ShaderName = "chunkdynshadow";

	private static readonly EnumChunkRenderPass[] SolidPasses = new EnumChunkRenderPass[2]
	{
		EnumChunkRenderPass.Opaque,
		EnumChunkRenderPass.TopSoil
	};

	private static readonly EnumChunkRenderPass[] FoliagePasses = new EnumChunkRenderPass[2]
	{
		EnumChunkRenderPass.BlendNoCull,
		EnumChunkRenderPass.OpaqueNoCull
	};

	private static readonly EnumChunkRenderPass[] TransparentPasses = new EnumChunkRenderPass[1] { EnumChunkRenderPass.Transparent };

	private static readonly CasterKind[] ManagerKinds = BuildManagerKinds();

	private readonly ICoreClientAPI _capi;

	private readonly CubeGeometry _faces = new CubeGeometry();

	private readonly GlStateGuard _guard = new GlStateGuard();

	private readonly TerrainSpatialIndex _index = new TerrainSpatialIndex();

	private readonly double[] _proj = Mat4d.Create();

	private readonly double[] _viewRel = Mat4d.Create();

	private readonly double[] _mvp = Mat4d.Create();

	private readonly float[][] _faceMvp = CreateFaceMvps();

	private readonly int[] _windQueries = new int[384];

	private readonly MeshDataPoolManager[]?[] _managers = new MeshDataPoolManager[ManagerKinds.Length][];

	private List<TerrainSpatialIndex.PoolEntry>[]? _solidByAtlas;

	private List<TerrainSpatialIndex.PoolEntry>[]? _foliageByAtlas;

	private List<TerrainSpatialIndex.PoolEntry>[]? _transparentByAtlas;

	private readonly GlassCastRects _glassRects = new GlassCastRects();

	private ShaderProgram? _shader;

	private int _originLoc = -1;

	private int _poolToLightLoc = -1;

	private ChunkRenderer? _chunks;

	private Vec3d? _camPos;

	private int _atlasCount;

	private bool _ownBlockTest;

	private double _lightX;

	private double _lightY;

	private double _lightZ;

	private LodSelection _lod;

	internal int MeshDraws;

	internal int MeshDrawsFoliage;

	internal int FoliageFacesSkipped;

	internal int SolidFacesSkipped;

	internal double IndexMs;

	internal bool IndexRebuilt;

	internal int IndexLocations;

	internal double CaptureMs;

	internal bool Ready
	{
		get
		{
			if (_shader != null)
			{
				return EngineAccess.TerrainOk;
			}
			return false;
		}
	}

	private static CasterKind[] BuildManagerKinds()
	{
		CasterKind[] array = new CasterKind[SolidPasses.Length + FoliagePasses.Length + TransparentPasses.Length];
		for (int i = 0; i < array.Length; i++)
		{
			array[i] = ((i >= SolidPasses.Length) ? ((i < SolidPasses.Length + FoliagePasses.Length) ? CasterKind.Foliage : CasterKind.Transparent) : CasterKind.Solid);
		}
		return array;
	}

	private static EnumChunkRenderPass PassOfManager(int p)
	{
		if (p < SolidPasses.Length)
		{
			return SolidPasses[p];
		}
		p -= SolidPasses.Length;
		if (p < FoliagePasses.Length)
		{
			return FoliagePasses[p];
		}
		return TransparentPasses[p - FoliagePasses.Length];
	}

	internal TerrainCaster(ICoreClientAPI capi)
	{
		_capi = capi;
		_capi.Event.BlockTexturesLoaded += _glassRects.Invalidate;
	}

	internal void ClearProfile()
	{
		MeshDraws = (MeshDrawsFoliage = (FoliageFacesSkipped = (SolidFacesSkipped = 0)));
		IndexMs = (CaptureMs = 0.0);
		IndexRebuilt = false;
	}

	internal void InvalidateIndex()
	{
		_index.Invalidate();
	}

	internal void ResolveManagers(ChunkRenderer chunks)
	{
		_atlasCount = chunks.textureIds.Length;
		for (int i = 0; i < _managers.Length; i++)
		{
			int num = (int)PassOfManager(i);
			_managers[i] = ((num < chunks.poolsByRenderPass.Length) ? chunks.poolsByRenderPass[num] : null);
		}
	}

	internal bool ApplyIndexEdit(MeshDataPool pool, ModelDataPoolLocation loc, bool added)
	{
		return _index.ApplyEdit(pool, loc, added, _managers, ManagerKinds, _atlasCount);
	}

	internal bool Reload()
	{
		_shader?.Dispose();
		_shader = CasterProgram.Compile(_capi, "chunkdynshadow");
		if (_shader == null)
		{
			return false;
		}
		_originLoc = (_shader.uniformLocations.TryGetValue("origin", out var value) ? value : (-1));
		_poolToLightLoc = (_shader.uniformLocations.TryGetValue("dl_poolToLight", out value) ? value : (-1));
		return EngineAccess.EnsureTerrain(_capi.Logger);
	}

	internal void Begin(ClientMain game, ChunkRenderer chunks, Vec3d camPos)
	{
		_chunks = chunks;
		_camPos = camPos;
		ResolveManagers(chunks);
		EnsureAtlasLists();
		_glassRects.EnsureBuilt(_capi);
		_lod = LodSelection.For(game);
		long timestamp = Stopwatch.GetTimestamp();
		IndexRebuilt = _index.BeginFrame(_managers, ManagerKinds, _atlasCount, EngineCompat.IsAvailable(ModFeature.ShadowPoolEdits));
		IndexMs += Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;
		IndexLocations = _index.LocationCount;
		timestamp = Stopwatch.GetTimestamp();
		_guard.Capture();
		CaptureMs += Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;
		GL.Disable(EnableCap.Blend);
		GL.Enable(EnableCap.DepthTest);
		GL.DepthMask(flag: true);
		GL.Disable(EnableCap.ScissorTest);
		_shader.Use();
		_shader.Uniform("subpixelPaddingX", _capi.BlockTextureAtlas.SubPixelPaddingX);
		_shader.Uniform("subpixelPaddingY", _capi.BlockTextureAtlas.SubPixelPaddingY);
	}

	internal bool DrawCube(CubeTextures targets, int tier, int localLayer, bool reuseGeometry, double x, double y, double z, float range, bool placed, bool liveWind, int solidFaceMask, int foliageFaceMask, int windQuerySlot, bool windQueryOnPartial, ref bool foliageStoreClear, out bool windQueried)
	{
		ShaderProgram shader = _shader;
		Vec3d camPos = _camPos;
		double eyeX = x - camPos.X;
		double eyeY = y - camPos.Y;
		double eyeZ = z - camPos.Z;
		Mat4d.Perspective(_proj, Math.PI / 2.0, 1.0, CubeGeometry.NearPlaneFor(placed), range);
		shader.Uniform("dl_windEnabled", liveWind ? 1f : 0f);
		_ownBlockTest = placed;
		_lightX = x;
		_lightY = y;
		_lightZ = z;
		shader.Uniform("dl_ownBlock", placed ? 1f : 0f);
		DefaultShaderUniforms shaderUniforms = _capi.Render.ShaderUniforms;
		shader.Uniform("windWaveCounter", liveWind ? shaderUniforms.WindWaveCounter : 0f);
		shader.Uniform("windWaveCounterHighFreq", liveWind ? shaderUniforms.WindWaveCounterHighFreq : 0f);
		shader.Uniform("waterWaveCounter", liveWind ? shaderUniforms.WaterWaveCounter : 0f);
		bool flag = targets.HasFoliageLayers(tier);
		bool flag2 = !reuseGeometry;
		bool flag3 = flag && (liveWind || !reuseGeometry);
		bool flag4 = BuildInRangeGroups(x, y, z, range, flag2);
		if (!flag4 & foliageStoreClear)
		{
			flag3 = false;
		}
		targets.BindTier(tier);
		for (int i = 0; i < 6; i++)
		{
			_faces.BuildView(i, eyeX, eyeY, eyeZ, _viewRel);
			Mat4d.Mul(_mvp, _proj, _viewRel);
			float[] array = _faceMvp[i];
			for (int j = 0; j < 16; j++)
			{
				array[j] = (float)_mvp[j];
			}
		}
		if (flag2)
		{
			bool flag5 = HasGlassCasters();
			shader.Uniform("dl_windPass", 0f);
			GL.CullFace(TriangleFace.Front);
			for (int k = 0; k < 6; k++)
			{
				if ((solidFaceMask & (1 << k)) == 0)
				{
					SolidFacesSkipped++;
					continue;
				}
				shader.UniformMatrix("mvpMatrix", _faceMvp[k]);
				targets.AttachAndClearSolid(tier, localLayer, k);
				GL.Enable(EnableCap.CullFace);
				DrawPoolLists(shader, camPos, _solidByAtlas, foliage: false);
				GL.Disable(EnableCap.CullFace);
				DrawPoolLists(shader, camPos, _foliageByAtlas, foliage: false);
				if (flag5)
				{
					DrawGlassLists(shader, camPos);
				}
			}
		}
		windQueried = (flag3 & flag4) && !reuseGeometry && windQuerySlot >= 0 && ((foliageFaceMask == 63) | windQueryOnPartial);
		if (flag3)
		{
			shader.Uniform("dl_windPass", 1f);
			GL.Disable(EnableCap.CullFace);
			foliageStoreClear = false;
			if (windQueried)
			{
				GL.BeginQuery(QueryTarget.AnySamplesPassed, WindQuery(windQuerySlot));
			}
			try
			{
				for (int l = 0; l < 6; l++)
				{
					if ((foliageFaceMask & (1 << l)) == 0)
					{
						FoliageFacesSkipped++;
						continue;
					}
					shader.UniformMatrix("mvpMatrix", _faceMvp[l]);
					targets.AttachAndClearFoliage(tier, localLayer, l);
					DrawPoolLists(shader, camPos, _foliageByAtlas, foliage: true);
				}
				foliageStoreClear = !flag4 && foliageFaceMask == 63;
			}
			finally
			{
				if (windQueried)
				{
					GL.EndQuery(QueryTarget.AnySamplesPassed);
				}
			}
		}
		return flag & flag4;
	}

	private int WindQuery(int slot)
	{
		int num = _windQueries[slot];
		if (num == 0)
		{
			num = (_windQueries[slot] = GL.GenQuery());
		}
		return num;
	}

	internal bool TryReadWindQuery(int slot, out bool present)
	{
		present = true;
		int num = _windQueries[slot];
		if (num == 0)
		{
			return false;
		}
		GL.GetQueryObject(num, GetQueryObjectParam.QueryResultAvailable, out int @params);
		if (@params == 0)
		{
			return false;
		}
		GL.GetQueryObject(num, GetQueryObjectParam.QueryResult, out int params2);
		present = params2 != 0;
		return true;
	}

	internal void End()
	{
		if (_shader != null && ShaderProgramBase.CurrentShaderProgram == _shader)
		{
			_shader.Stop();
		}
		if (_guard.Held)
		{
			_guard.Release();
			GL.BindTexture(TextureTarget.Texture2D, 0);
		}
		_chunks = null;
		_camPos = null;
	}

	private void EnsureAtlasLists()
	{
		if (_solidByAtlas == null || _solidByAtlas.Length != _atlasCount)
		{
			_solidByAtlas = new List<TerrainSpatialIndex.PoolEntry>[_atlasCount];
			_foliageByAtlas = new List<TerrainSpatialIndex.PoolEntry>[_atlasCount];
			_transparentByAtlas = new List<TerrainSpatialIndex.PoolEntry>[_atlasCount];
			for (int i = 0; i < _atlasCount; i++)
			{
				_solidByAtlas[i] = new List<TerrainSpatialIndex.PoolEntry>();
				_foliageByAtlas[i] = new List<TerrainSpatialIndex.PoolEntry>();
				_transparentByAtlas[i] = new List<TerrainSpatialIndex.PoolEntry>();
			}
		}
	}

	private bool BuildInRangeGroups(double lx, double ly, double lz, float range, bool solidNeeded)
	{
		for (int i = 0; i < _atlasCount; i++)
		{
			_solidByAtlas[i].Clear();
			_foliageByAtlas[i].Clear();
			_transparentByAtlas[i].Clear();
		}
		return _index.StageInRange(lx, ly, lz, range, solidNeeded, in _lod, _solidByAtlas, _foliageByAtlas, _transparentByAtlas);
	}

	private bool HasGlassCasters()
	{
		for (int i = 0; i < _atlasCount; i++)
		{
			if (_transparentByAtlas[i].Count > 0 && _glassRects.Count(i) > 0)
			{
				return true;
			}
		}
		return false;
	}

	private void DrawGlassLists(ShaderProgram s, Vec3d camPos)
	{
		ChunkRenderer chunks = _chunks;
		for (int i = 0; i < _atlasCount; i++)
		{
			List<TerrainSpatialIndex.PoolEntry> list = _transparentByAtlas[i];
			int num = _glassRects.Count(i);
			if (list.Count != 0 && num != 0)
			{
				s.Uniforms4("dl_castRects", num, _glassRects.Rects(i));
				s.Uniform("dl_castRectCount", num);
				s.BindTexture2D("tex2d", chunks.textureIds[i], 0);
				for (int j = 0; j < list.Count; j++)
				{
					DrawPool(camPos, list[j]);
				}
			}
		}
		s.Uniform("dl_castRectCount", 0);
	}

	private void DrawPoolLists(ShaderProgram s, Vec3d camPos, List<TerrainSpatialIndex.PoolEntry>[] byAtlas, bool foliage)
	{
		ChunkRenderer chunks = _chunks;
		for (int i = 0; i < _atlasCount; i++)
		{
			List<TerrainSpatialIndex.PoolEntry> list = byAtlas[i];
			if (list.Count != 0)
			{
				s.BindTexture2D("tex2d", chunks.textureIds[i], 0);
				for (int j = 0; j < list.Count; j++)
				{
					DrawPool(camPos, list[j]);
				}
				if (foliage)
				{
					MeshDrawsFoliage += list.Count;
				}
			}
		}
	}

	private void DrawPool(Vec3d camPos, TerrainSpatialIndex.PoolEntry entry)
	{
		MeshDataPool pool = entry.Pool;
		Vec3i vec3i = EngineAccess.PoolOrigin(pool);
		int num = EngineAccess.DimensionId(pool);
		GL.Uniform3(_originLoc, (float)((double)vec3i.X - camPos.X), (float)((double)(vec3i.Y + num * 32768) - camPos.Y), (float)((double)vec3i.Z - camPos.Z));
		if (_ownBlockTest)
		{
			GL.Uniform3(_poolToLightLoc, (float)((double)vec3i.X - _lightX), (float)((double)(vec3i.Y + num * 32768) - _lightY), (float)((double)vec3i.Z - _lightZ));
		}
		_capi.Render.RenderMesh(EngineAccess.ModelRef(pool), entry.Starts, entry.Sizes, entry.Count);
		MeshDraws++;
	}

	private static float[][] CreateFaceMvps()
	{
		float[][] array = new float[6][];
		for (int i = 0; i < array.Length; i++)
		{
			array[i] = new float[16];
		}
		return array;
	}

	public void Dispose()
	{
		_capi.Event.BlockTexturesLoaded -= _glassRects.Invalidate;
		_shader?.Dispose();
		_shader = null;
		for (int i = 0; i < _windQueries.Length; i++)
		{
			if (_windQueries[i] != 0)
			{
				GL.DeleteQuery(_windQueries[i]);
				_windQueries[i] = 0;
			}
		}
	}
}
