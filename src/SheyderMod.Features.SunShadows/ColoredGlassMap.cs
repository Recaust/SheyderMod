using System;
using System.Diagnostics;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Core.Utils;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.SunShadows;

internal sealed class ColoredGlassMap : IDisposable
{
	private sealed class PoolStage
	{
		public int[] Starts = new int[32];

		public int[] Sizes = new int[16];

		public int Count;

		public void Add(int startByte, int size)
		{
			if (Count == Sizes.Length)
			{
				Array.Resize(ref Sizes, Count * 2);
				Array.Resize(ref Starts, Count * 4);
			}
			Starts[Count * 2] = startByte;
			Sizes[Count] = size;
			Count++;
		}
	}

	private struct RectI
	{
		public int X0;

		public int Y0;

		public int X1;

		public int Y1;

		public readonly bool IsEmpty
		{
			get
			{
				if (X0 < X1)
				{
					return Y0 >= Y1;
				}
				return true;
			}
		}

		public static RectI Union(RectI a, RectI b)
		{
			if (a.IsEmpty)
			{
				return b;
			}
			if (b.IsEmpty)
			{
				return a;
			}
			return new RectI
			{
				X0 = Math.Min(a.X0, b.X0),
				Y0 = Math.Min(a.Y0, b.Y0),
				X1 = Math.Max(a.X1, b.X1),
				Y1 = Math.Max(a.Y1, b.Y1)
			};
		}
	}

	private sealed class LevelMap(int budget)
	{
		public readonly int Budget = budget;

		public int OriginX;

		public bool On;

		public ShadowLevel? Box;

		public int DepthTex;

		public ChunkLodRule Lod0;

		public int Lod;

		public PoolStage?[] Stages = new PoolStage[16];

		public int[] Touched = new int[16];

		public int TouchedCount;

		public int Groups;

		private double _x0;

		private double _x1;

		private double _y0;

		private double _y1;

		private double _zTop;

		private double _zBottom;

		public double Cell = 1.0 / 32.0;

		public int Width;

		public int Height;

		public readonly float[] Mvp = new float[16];

		public float FragToMapX;

		public float FragToMapY;

		public float FragToMapOffX;

		public float FragToMapOffY;

		public float DepthLo;

		public float DepthInvRange;

		private double _rx0;

		private double _ry0;

		private RectI _cur;

		private RectI _prev;

		public RectI ClearRect;

		public bool Valid;

		public float BoxU0;

		public float BoxV0;

		public float BoxU1;

		public float BoxV1;

		public float TopDepth;

		public float RegionScaleX;

		public float RegionScaleY;

		public float RegionOffsetX;

		public float RegionOffsetY;

		public void Place(int originX, bool on)
		{
			if (originX != OriginX || on != On)
			{
				Invalidate();
			}
			OriginX = originX;
			On = on;
		}

		public void Begin(ShadowLevel box, int depthTex, ChunkLodRule lod)
		{
			Box = box;
			DepthTex = depthTex;
			Lod0 = lod;
			ResetStages();
			_x0 = (_y0 = (_zBottom = double.MaxValue));
			_x1 = (_y1 = (_zTop = double.MinValue));
		}

		public void Skip()
		{
			ResetStages();
			_cur = default;
			ClearRect = _prev;
			Valid = false;
		}

		private void ResetStages()
		{
			for (int i = 0; i < TouchedCount; i++)
			{
				Stages[Touched[i]].Count = 0;
			}
			TouchedCount = 0;
			Groups = 0;
		}

		public void Add(int pool, ModelDataPoolLocation loc, double qx, double qy, double qz, double ex, double ey, double ez)
		{
			if (pool >= Stages.Length)
			{
				Array.Resize(ref Stages, Math.Max(pool + 1, Stages.Length * 2));
			}
			ref PoolStage reference = ref Stages[pool];
			PoolStage obj = reference ?? (reference = new PoolStage());
			if (obj.Count == 0)
			{
				if (TouchedCount == Touched.Length)
				{
					Array.Resize(ref Touched, TouchedCount * 2);
				}
				Touched[TouchedCount++] = pool;
			}
			obj.Add(loc.IndicesStart * 4, loc.IndicesEnd - loc.IndicesStart);
			Groups++;
			_x0 = Math.Min(_x0, qx - ex);
			_x1 = Math.Max(_x1, qx + ex);
			_y0 = Math.Min(_y0, qy - ey);
			_y1 = Math.Max(_y1, qy + ey);
			_zTop = Math.Max(_zTop, qz + ez);
			_zBottom = Math.Min(_zBottom, qz - ez);
		}

		public void Finish(Vec3d cam)
		{
			_cur = default;
			if (Groups > 0)
			{
				ShadowLevel box = Box;
				double x = _x0;
				double x2 = _x1;
				double y = _y0;
				double y2 = _y1;
				box.ClipToReceivers(ref x, ref x2, ref y, ref y2);
				if (x2 > x && y2 > y)
				{
					double extent = Math.Max(x2 - x, y2 - y);
					int i;
					for (i = 0; i < 4 && TexelsFor(extent, i) > Budget; i++)
					{
					}
					if (i > Lod)
					{
						Lod = i;
					}
					else if (i < Lod && (double)TexelsFor(extent, i) <= 0.75 * (double)Budget)
					{
						Lod = i;
					}
					double num = (double)(1 << Lod) / 32.0;
					box.AnchorLight(cam, out var ax, out var ay);
					double num2 = ax + (Math.Floor((x - ax) / num) - 2.0) * num;
					double num3 = ay + (Math.Floor((y - ay) / num) - 2.0) * num;
					int num4 = Math.Min(Budget, (int)Math.Ceiling((x2 - num2) / num - 1E-06) + 2);
					int num5 = Math.Min(Budget, (int)Math.Ceiling((y2 - num3) / num - 1E-06) + 2);
					Cell = num;
					Width = num4;
					Height = num5;
					_rx0 = num2;
					_ry0 = num3;
					box.RectMvp(num2, num2 + (double)num4 * num, num3, num3 + (double)num5 * num, Mvp);
					double num6 = box.Right - box.Left;
					double num7 = box.Top - box.Bottom;
					FragToMapX = (float)(num / num6);
					FragToMapY = (float)(num / num7);
					FragToMapOffX = (float)((num2 - box.Left) / num6 - (double)OriginX * num / num6);
					FragToMapOffY = (float)((num3 - box.Bottom) / num7);
					double num8 = box.ToMapDepth(_zTop);
					double num9 = box.ToMapDepth(_zBottom);
					DepthLo = (float)num8;
					DepthInvRange = (float)(1.0 / Math.Max(num9 - num8, 0.0001));
					_cur = new RectI
					{
						X0 = 0,
						Y0 = 0,
						X1 = num4,
						Y1 = num5
					};
				}
				if (_cur.IsEmpty)
				{
					ResetStages();
				}
			}
			ClearRect = RectI.Union(_cur, _prev);
		}

		private static int TexelsFor(double extent, int lod)
		{
			return (int)Math.Ceiling(extent * 32.0 / (double)(1 << lod)) + 4 + 1;
		}

		public void Publish(int atlasWidth, int atlasHeight)
		{
			_prev = _cur;
			Valid = !_cur.IsEmpty && Groups > 0;
			if (Valid)
			{
				ShadowLevel box = Box;
				double num = box.Right - box.Left;
				double num2 = box.Top - box.Bottom;
				box.ToMapUv(_rx0 + 0.5 * Cell, _ry0 + 0.5 * Cell, out var u, out var v);
				box.ToMapUv(_rx0 + ((double)Width - 0.5) * Cell, _ry0 + ((double)Height - 0.5) * Cell, out var u2, out var v2);
				BoxU0 = (float)u;
				BoxV0 = (float)v;
				BoxU1 = (float)u2;
				BoxV1 = (float)v2;
				TopDepth = (float)Math.Clamp(box.ToMapDepth(_zTop), 0.0, 1.0);
				RegionScaleX = (float)(num / (Cell * (double)atlasWidth));
				RegionScaleY = (float)(num2 / (Cell * (double)atlasHeight));
				RegionOffsetX = (float)(((double)OriginX + (box.Left - _rx0) / Cell) / (double)atlasWidth);
				RegionOffsetY = (float)((box.Bottom - _ry0) / Cell / (double)atlasHeight);
			}
		}

		public void Invalidate()
		{
			_cur = (_prev = (ClearRect = default));
			Valid = false;
		}
	}

	private sealed class Profile
	{
		private long _cullTicks;

		private long _cullMax;

		private long _glTicks;

		private long _glMax;

		private long _totalMax;

		private long _sinceTick = Stopwatch.GetTimestamp();

		private int _frames;

		private int _glFrames;

		private int _rebuilds;

		private int _nearLod = -1;

		private int _farLod;

		private long _parts;

		private long _candidates;

		private long _near;

		private long _far;

		private long _draws;

		public void Add(long cull, long gl, int parts, int candidates, int near, int far, int draws, int rebuilds, bool glWork, int nearLod, int farLod)
		{
			_cullTicks += cull;
			_cullMax = Math.Max(_cullMax, cull);
			_glTicks += gl;
			_glMax = Math.Max(_glMax, gl);
			_totalMax = Math.Max(_totalMax, cull + gl);
			_frames++;
			if (glWork)
			{
				_glFrames++;
			}
			_rebuilds += rebuilds;
			_parts += parts;
			_candidates += candidates;
			_near += near;
			_far += far;
			_draws += draws;
			_nearLod = nearLod;
			_farLod = farLod;
		}

		public void Report(ILogger log, int width, int height)
		{
			long timestamp = Stopwatch.GetTimestamp();
			if (timestamp - _sinceTick >= Stopwatch.Frequency)
			{
				if (_frames > 0)
				{
					double num = 1000000.0 / (double)Stopwatch.Frequency;
					int frames = _frames;
					string text = ((_nearLod >= 0) ? $"near {32.0 / (double)(1 << _nearLod):F0} / " : "") + $"far {32.0 / (double)(1 << _farLod):F0} texels per block";
					log.Notification("[SheyderMod] Colored glass (main thread): total mean {0:F1} us (max {1:F1}); cull mean {2:F1} us (max {3:F1}); GL mean {4:F1} us (max {5:F1}) in {6} of {7} frames; glass parts {8}, in a box {9}, drawn near {10} / far {11}, draw calls {12} per frame; part list rebuilds {13}; {16}; atlas {14}x{15}", (double)(_cullTicks + _glTicks) * num / (double)frames, (double)_totalMax * num, (double)_cullTicks * num / (double)frames, (double)_cullMax * num, (double)_glTicks * num / (double)frames, (double)_glMax * num, _glFrames, frames, _parts / frames, _candidates / frames, _near / frames, _far / frames, _draws / frames, _rebuilds, width, height, text);
				}
				_cullTicks = (_cullMax = (_glTicks = (_glMax = (_totalMax = 0L))));
				_parts = (_candidates = (_near = (_far = (_draws = 0L))));
				_frames = (_glFrames = (_rebuilds = 0));
				_sinceTick = timestamp;
			}
		}
	}

	internal const string ShaderName = "chunksunshadowtint";

	private const double FrontMarginBlocks = 0.6;

	private const double TexelsPerBlock = 32.0;

	private const int NearBudget = 1024;

	private const int FarBudget = 2048;

	private const int MaxLod = 4;

	private const double FinerMargin = 0.75;

	private const int Gutter = 2;

	private const int Pad = 2;

	private const float NoBox = 2f;

	private static readonly float[] ClearValue = new float[4] { 1f, 1f, 1f, 0f };

	private readonly ICoreClientAPI _capi;

	private readonly GlassTextureRects _glassRects = new GlassTextureRects();

	private readonly TransparentPartIndex _parts;

	private int _tex;

	private int _fbo;

	private int _width;

	private int _height;

	private bool _fresh;

	private readonly LevelMap _near = new LevelMap(1024);

	private readonly LevelMap _far = new LevelMap(2048);

	private readonly LevelMap?[] _drawn = new LevelMap[2];

	private readonly Profile _profile = new Profile();

	private readonly Vec4f _fogBox = new Vec4f();

	private readonly Vec4f _fogRegion = new Vec4f();

	private readonly Vec2f _fogDepth = new Vec2f();

	internal ColoredGlassMap(ICoreClientAPI capi)
	{
		_capi = capi;
		_parts = new TransparentPartIndex(capi, _glassRects);
		_capi.Event.BlockTexturesLoaded += OnBlockTexturesLoaded;
	}

	private void OnBlockTexturesLoaded()
	{
		_glassRects.Invalidate();
		_parts.ForgetMeasurements();
	}

	internal void Track(bool on)
	{
		_parts.Tracking = on;
	}

	internal void Plan(bool nearOn)
	{
		int num = (nearOn ? 1026 : 0);
		int num2 = num + 2048;
		int num3 = 2048;
		_near.Place(0, nearOn);
		_far.Place(num, on: true);
		if (num2 != _width || num3 != _height)
		{
			ReleaseAtlas();
		}
		_width = num2;
		_height = num3;
	}

	internal void Render(ClientMain game, ChunkRenderer chunks, ShaderProgram prog, ShadowLevel far, int farDepthTex, bool farWithDetail, ShadowLevel? near, int nearDepthTex, bool profile)
	{
		long num = (profile ? Stopwatch.GetTimestamp() : 0);
		int num2 = 0;
		_far.Begin(far, farDepthTex, ChunkLodRule.For(game, farWithDetail));
		_drawn[num2++] = _far;
		if (near != null && _near.On)
		{
			_near.Begin(near, nearDepthTex, ChunkLodRule.For(game, withDetail: true));
			_drawn[num2++] = _near;
		}
		else
		{
			_near.Skip();
		}
		_parts.Sync(chunks);
		int candidates = Gather(game, chunks, num2);
		Vec3d cameraPos = game.EntityPlayer.CameraPos;
		bool flag = false;
		bool flag2 = false;
		for (int i = 0; i < num2; i++)
		{
			LevelMap levelMap = _drawn[i];
			levelMap.Finish(cameraPos);
			flag |= !levelMap.ClearRect.IsEmpty;
			flag2 |= levelMap.Groups > 0;
		}
		if (num2 < 2)
		{
			flag |= !_near.ClearRect.IsEmpty;
		}
		long num3 = (profile ? Stopwatch.GetTimestamp() : 0);
		int draws = 0;
		if (flag | flag2)
		{
			if (EnsureAtlas())
			{
				draws = Draw(game, chunks, prog, num2, flag2);
			}
			else
			{
				_far.Invalidate();
				_near.Invalidate();
			}
		}
		if (profile)
		{
			int rebuilds = _parts.Rebuilds;
			_parts.Rebuilds = 0;
			_profile.Add(num3 - num, Stopwatch.GetTimestamp() - num3, _parts.Count, candidates, _near.Groups, _far.Groups, draws, rebuilds, flag | flag2, _near.On ? _near.Lod : (-1), _far.Lod);
		}
	}

	private int Gather(ClientMain game, ChunkRenderer chunks, int levels)
	{
		TransparentPartIndex parts = _parts;
		int count = parts.Count;
		if (count == 0)
		{
			return 0;
		}
		Vec3d cameraPos = game.EntityPlayer.CameraPos;
		double x = cameraPos.X;
		double y = cameraPos.Y;
		double z = cameraPos.Z;
		int dimension = game.EntityPlayer.Pos.Dimension;
		int visibleBufIndex = ModelDataPoolLocation.VisibleBufIndex;
		int num = chunks.textureIds.Length;
		LevelMap levelMap = _drawn[0];
		LevelMap levelMap2 = ((levels > 1) ? _drawn[1] : null);
		ShadowLevel box = levelMap.Box;
		ShadowLevel shadowLevel = levelMap2?.Box;
		float[] x2 = parts.X;
		float[] y2 = parts.Y;
		float[] z2 = parts.Z;
		float[] r = parts.R;
		float[] rY = parts.RY;
		float[] rZ = parts.RZ;
		int num2 = 0;
		for (int i = 0; i < count; i++)
		{
			box.Project((double)x2[i] - x, (double)y2[i] - y, (double)z2[i] - z, r[i], rY[i], rZ[i], out var qx, out var qy, out var qz, out var ex, out var ey, out var ez);
			bool flag = box.Casts(qx, qy, qz, ex, ey, ez);
			bool flag2 = shadowLevel?.Casts(qx, qy, qz, ex, ey, ez) ?? false;
			if (!flag && !flag2)
			{
				continue;
			}
			num2++;
			ModelDataPoolLocation modelDataPoolLocation = parts.Location[i];
			if (modelDataPoolLocation.Hide || !modelDataPoolLocation.CullVisible[visibleBufIndex])
			{
				continue;
			}
			ref TransparentPartIndex.PoolInfo reference = ref parts.Pools[parts.PoolOf[i]];
			if (reference.Dimension != 1 && reference.Dimension == dimension && reference.Atlas < num)
			{
				if (flag && levelMap.Lod0.Draws(modelDataPoolLocation.LodLevel, in modelDataPoolLocation.FrustumCullSphere))
				{
					levelMap.Add(parts.PoolOf[i], modelDataPoolLocation, qx, qy, qz, ex, ey, ez);
				}
				if (flag2 && levelMap2.Lod0.Draws(modelDataPoolLocation.LodLevel, in modelDataPoolLocation.FrustumCullSphere))
				{
					levelMap2.Add(parts.PoolOf[i], modelDataPoolLocation, qx, qy, qz, ex, ey, ez);
				}
			}
		}
		return num2;
	}

	private int Draw(ClientMain game, ChunkRenderer chunks, ShaderProgram prog, int levels, bool draw)
	{
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);
		if (_fresh)
		{
			GL.ClearBuffer(ClearBuffer.Color, 0, ClearValue);
			_fresh = false;
		}
		else
		{
			GL.Enable(EnableCap.ScissorTest);
			ClearRegion(_far);
			ClearRegion(_near);
			GL.Disable(EnableCap.ScissorTest);
		}
		int result = (draw ? DrawGlass(game, chunks, prog, levels) : 0);
		for (int i = 0; i < levels; i++)
		{
			_drawn[i].Publish(_width, _height);
		}
		if (levels < 2)
		{
			_near.Publish(_width, _height);
		}
		return result;
	}

	private static void ClearRegion(LevelMap lv)
	{
		RectI clearRect = lv.ClearRect;
		if (!clearRect.IsEmpty)
		{
			GL.Scissor(lv.OriginX + clearRect.X0, clearRect.Y0, clearRect.X1 - clearRect.X0, clearRect.Y1 - clearRect.Y0);
			GL.ClearBuffer(ClearBuffer.Color, 0, ClearValue);
		}
	}

	private int DrawGlass(ClientMain game, ChunkRenderer chunks, ShaderProgram prog, int levels)
	{
		ShaderProgramBase currentShaderProgram = ShaderProgramBase.CurrentShaderProgram;
		ClientPlatformAbstract platform = game.Platform;
		Vec3d cameraPos = game.EntityPlayer.CameraPos;
		int[] textureIds = chunks.textureIds;
		TransparentPartIndex.PoolInfo[] pools = _parts.Pools;
		int num = 0;
		bool flag = false;
		try
		{
			currentShaderProgram?.Stop();
			prog.Use();
			prog.Uniform("subpixelPaddingX", _capi.BlockTextureAtlas.SubPixelPaddingX);
			prog.Uniform("subpixelPaddingY", _capi.BlockTextureAtlas.SubPixelPaddingY);
			int location = (prog.uniformLocations.TryGetValue("origin", out var value) ? value : (-1));
			GL.Enable(EnableCap.Blend);
			GL.BlendEquationSeparate(BlendEquationMode.FuncAdd, BlendEquationMode.Max);
			GL.BlendFuncSeparate(BlendingFactorSrc.DstColor, BlendingFactorDest.Zero, BlendingFactorSrc.One, BlendingFactorDest.One);
			GL.Enable(EnableCap.DepthClamp);
			int num2 = -1;
			for (int i = 0; i < levels; i++)
			{
				LevelMap levelMap = _drawn[i];
				if (levelMap.Groups == 0)
				{
					continue;
				}
				GL.Viewport(levelMap.OriginX, 0, levelMap.Width, levelMap.Height);
				prog.UniformMatrix("mvpMatrix", levelMap.Mvp);
				prog.Uniform("ss_tintMargin", (float)(0.6 / Math.Max(1.0, levelMap.Box.DepthSpan)));
				prog.Uniform("ss_fragToMap", levelMap.FragToMapX, levelMap.FragToMapY, levelMap.FragToMapOffX, levelMap.FragToMapOffY);
				prog.Uniform("ss_glassDepth", levelMap.DepthLo, levelMap.DepthInvRange);
				prog.BindTexture2D("ss_levelDepth", levelMap.DepthTex);
				for (int j = 0; j < levelMap.TouchedCount; j++)
				{
					int num3 = levelMap.Touched[j];
					PoolStage poolStage = levelMap.Stages[num3];
					ref TransparentPartIndex.PoolInfo reference = ref pools[num3];
					if (reference.Atlas != num2)
					{
						prog.BindTexture2D("tex2d", textureIds[reference.Atlas]);
						int num4 = _glassRects.Count(reference.Atlas);
						if (num4 > 0)
						{
							prog.Uniforms4("ss_glassRects", num4, _glassRects.Rects(reference.Atlas));
						}
						prog.Uniform("ss_glassRectCount", num4);
						num2 = reference.Atlas;
					}
					Vec3i vec3i = TerrainPoolAccess.PoolOrigin(reference.Pool);
					GL.Uniform3(location, (float)((double)vec3i.X - cameraPos.X), (float)((double)(vec3i.Y + reference.Dimension * 32768) - cameraPos.Y), (float)((double)vec3i.Z - cameraPos.Z));
					_capi.Render.RenderMesh(TerrainPoolAccess.ModelRef(reference.Pool), poolStage.Starts, poolStage.Sizes, poolStage.Count);
					num++;
				}
			}
			flag = true;
			return num;
		}
		finally
		{
			GL.Disable(EnableCap.DepthClamp);
			GL.BlendEquation(BlendEquationMode.FuncAdd);
			platform.GlToggleBlend(on: true);
			GL.ActiveTexture(TextureUnit.Texture0);
			if (!flag && ShaderProgramBase.CurrentShaderProgram == null)
			{
				currentShaderProgram?.Use();
			}
		}
	}

	internal void PushRelightUniforms(ShaderProgramBase s, bool on, bool debug, SunShadowsConfig cfg)
	{
		bool flag = on && _tex != 0;
		s.BindTexture2D("ss_tintTex", flag ? _tex : 0);
		PushLevel(s, flag ? _near : null, "ss_tintBoxNear", "ss_tintTopNear", "ss_tintRegionNear");
		PushLevel(s, flag ? _far : null, "ss_tintBoxFar", "ss_tintTopFar", "ss_tintRegionFar");
		s.Uniform("ss_tintStrength", Math.Clamp(cfg.ColoredGlassStrength, 0f, 4f));
		s.Uniform("ss_tintSaturation", Math.Clamp(cfg.ColoredGlassSaturation, 1f, 16f));
		s.Uniform("ss_tintDebug", (on & debug) ? 1 : 0);
		s.Uniform("ss_tintOn", (flag && (_near.Valid || _far.Valid)) ? 1 : 0);
	}

	private static void PushLevel(ShaderProgramBase s, LevelMap? lv, string box, string top, string region)
	{
		if (lv == null || !lv.Valid)
		{
			s.Uniform(box, 2f, 2f, -2f, -2f);
			s.Uniform(top, 1f);
			s.Uniform(region, 0f, 0f, 0f, 0f);
		}
		else
		{
			s.Uniform(box, lv.BoxU0, lv.BoxV0, lv.BoxU1, lv.BoxV1);
			s.Uniform(top, lv.TopDepth);
			s.Uniform(region, lv.RegionScaleX, lv.RegionScaleY, lv.RegionOffsetX, lv.RegionOffsetY);
		}
	}

	internal bool PushFogUniforms(IShaderProgram s, int unit, bool on, bool standard, bool room, float saturation)
	{
		bool flag = on && _tex != 0 && _far.Valid && (standard | room);
		s.BindTexture2D("vf_GlassTex", flag ? _tex : 0, unit);
		s.Uniform("vf_GlassStandard", (flag & standard) ? 1f : 0f);
		s.Uniform("vf_GlassRoom", (flag & room) ? 1f : 0f);
		if (!flag)
		{
			return false;
		}
		_fogBox.Set(_far.BoxU0, _far.BoxV0, _far.BoxU1, _far.BoxV1);
		_fogRegion.Set(_far.RegionScaleX, _far.RegionScaleY, _far.RegionOffsetX, _far.RegionOffsetY);
		_fogDepth.X = _far.DepthLo;
		_fogDepth.Y = 1f / Math.Max(_far.DepthInvRange, 1E-06f);
		s.Uniform("vf_GlassBox", _fogBox);
		s.Uniform("vf_GlassTop", _far.TopDepth);
		s.Uniform("vf_GlassRegion", _fogRegion);
		s.Uniform("vf_GlassDepth", _fogDepth);
		s.Uniform("vf_GlassSat", Math.Clamp(saturation, 1f, 32f));
		return true;
	}

	internal void ReportProfile(ILogger log)
	{
		_profile.Report(log, _width, _height);
	}

	private bool EnsureAtlas()
	{
		if (_tex != 0)
		{
			return true;
		}
		if (_width <= 0 || _height <= 0)
		{
			return false;
		}
		int integer = GL.GetInteger(GetPName.TextureBinding2D);
		_tex = GL.GenTexture();
		GL.BindTexture(TextureTarget.Texture2D, _tex);
		GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, _width, _height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, 9729);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, 9729);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, 33071);
		GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, 33071);
		GL.BindTexture(TextureTarget.Texture2D, integer);
		_fbo = GL.GenFramebuffer();
		GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);
		GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _tex, 0);
		GL.DrawBuffer(DrawBufferMode.ColorAttachment0);
		GL.ReadBuffer(ReadBufferMode.None);
		if (GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != FramebufferErrorCode.FramebufferComplete)
		{
			_capi.Logger.Error("[SheyderMod] Sun shadows: could not build the {0}x{1} colored glass map.", _width, _height);
			ReleaseAtlas();
			return false;
		}
		_fresh = true;
		_near.Invalidate();
		_far.Invalidate();
		return true;
	}

	private void ReleaseAtlas()
	{
		if (_fbo != 0)
		{
			GL.DeleteFramebuffer(_fbo);
		}
		if (_tex != 0)
		{
			GL.DeleteTexture(_tex);
		}
		_fbo = (_tex = 0);
		_fresh = false;
		_near.Invalidate();
		_far.Invalidate();
	}

	internal void Release()
	{
		ReleaseAtlas();
	}

	public void Dispose()
	{
		_capi.Event.BlockTexturesLoaded -= OnBlockTexturesLoaded;
		ReleaseAtlas();
		_parts.Dispose();
	}
}
