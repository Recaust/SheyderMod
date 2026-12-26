using System;
using System.Collections.Generic;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Core;
using SheyderMod.Features.DynamicShadows.Casting;
using SheyderMod.Features.DynamicShadows.Diagnostics;
using SheyderMod.Features.DynamicShadows.Engine;
using SheyderMod.Features.DynamicShadows.Lights;
using SheyderMod.Features.DynamicShadows.Scheduling;
using SheyderMod.Features.DynamicShadows.Shading;
using SheyderMod.Gui;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.DynamicShadows;

public sealed class DynamicShadowRenderer : IModFeature, IDisposable, IRenderPass
{
	internal const string AssetDomain = "sheydermod";

	private const int TransparentFirstFreeUnit = 4;

	private readonly ICoreClientAPI _capi;

	private readonly Func<ConfigLoader> _getConfig;

	private readonly LightCollector _collector = new LightCollector();

	private readonly LightVisibility _visibility = new LightVisibility();

	private readonly ShadowSlots _slots = new ShadowSlots();

	private readonly TierPlanner _tiers = new TierPlanner();

	private readonly GeometryChangeTracker _geometry = new GeometryChangeTracker();

	private readonly ChangePairing _pairing = new ChangePairing();

	private readonly ProjectionMask _faceMask = new ProjectionMask();

	private readonly CubeTextures _targets;

	private readonly TerrainCaster _terrain;

	private readonly EntityCaster _entities;

	private readonly EntityPass _entityPass;

	private readonly LightTable _table = new LightTable();

	private readonly LightClusters _clusters = new LightClusters();

	private readonly ShadowStrength _strength = new ShadowStrength();

	private readonly UnshadowedLightVolume _unshadowed = new UnshadowedLightVolume();

	private Provider? _frame;

	private readonly ShadowLight[] _lights = new ShadowLight[384];

	private double _frameSeconds = 1.0 / 60.0;

	private readonly double[] _mvAtLightFill = Mat4d.Create();

	private bool _mvAtLightFillValid;

	private float _extra;

	private readonly Vec3f _windRef = new Vec3f();

	private ShaderProgram? _selfIdProgram;

	private int _selfIdValue;

	private bool _failedPermanently;

	private int _consecutiveFailures;

	private readonly PoolEditPatch.Handler _onPoolEdit;

	private readonly Action<ShaderProgram> _feedTransparent;

	private readonly ShadowProfile _prof = new ShadowProfile();

	private readonly SlotSanityCheck _sanity = new SlotSanityCheck();

	private readonly BlockPos _describePos = new BlockPos(0);

	private readonly RenderStep[] _steps;

	private string _reported = "";

	public string Id => "dynamicshadows";

	public GuiInterface? Page => null;

	public IReadOnlyList<RenderStep> Steps => _steps;

	internal int ActiveLightCount => _table.Count;

	internal DynamicShadowRenderer(ICoreClientAPI capi, Func<ConfigLoader> getConfig)
	{
		_capi = capi;
		_getConfig = getConfig;
		_targets = new CubeTextures(capi.Logger);
		_terrain = new TerrainCaster(capi);
		_entities = new EntityCaster(capi);
		_entityPass = new EntityPass(_entities);
		_prof.DescribeBlock = DescribeBlock;
		_capi.Event.ReloadShader += ReloadShaders;
		_capi.Event.ChunkDirty += OnChunkDirty;
		_capi.Event.BlockChanged += OnBlockChanged;
		_onPoolEdit = OnPoolEdit;
		PoolEditPatch.OnEdit = (PoolEditPatch.Handler)Delegate.Combine(PoolEditPatch.OnEdit, _onPoolEdit);
		_feedTransparent = PushTransparentUniforms;
		TransparentReceiverPatch.Feed = _feedTransparent;
		_steps = new RenderStep[2]
		{
			new RenderStep(EnumRenderStage.Before, 0.05, (float _, RenderScope _) =>
			{
				OnBefore();
			}),
			new RenderStep(EnumRenderStage.Opaque, 0.05, (float dt, RenderScope _) =>
			{
				OnOpaque(dt);
			})
		};
	}

	public bool IsEnabled(ConfigLoader c)
	{
		return true;
	}

	public void Register(ModContext ctx)
	{
		_frame = ctx.Frame;
	}

	private void OnBefore()
	{
		if (_getConfig().DynamicShadows.Enabled)
		{
			SnapshotLightFillMatrix();
		}
	}

	private void OnOpaque(float deltaTime)
	{
		DynamicShadowsConfig dynamicShadows = _getConfig().DynamicShadows;
		ShadowProfile.LogEnabled = SheyderModSystem.Debug && dynamicShadows.DebugProfileLog;
		if (deltaTime > 0f)
		{
			_frameSeconds += (Math.Min(deltaTime, 0.1) - _frameSeconds) * 0.05;
		}
		_strength.Update(dynamicShadows, _frame?.PlayerUnderground ?? false, deltaTime);
		_table.Clear();
		_clusters.Clear();
		if (!dynamicShadows.Enabled)
		{
			_failedPermanently = false;
			_consecutiveFailures = 0;
			if (_targets.Allocated)
			{
				ReleaseTargets();
			}
			_unshadowed.Release();
			Report("off");
			return;
		}
		if (_failedPermanently)
		{
			Report("off (disabled after repeated failures)");
			return;
		}
		if (!_getConfig().Deferred.Usable || ClientSettings.SSAOQuality <= 0)
		{
			if (_targets.Allocated)
			{
				ReleaseTargets();
			}
			_unshadowed.Release();
			Report("off (needs Deferred Lighting with engine SSAO on)");
			return;
		}
		if (!_terrain.Ready)
		{
			Report("off (caster unavailable)");
			return;
		}
		if (!(_capi.World is ClientMain clientMain))
		{
			Report("waiting for the world");
			return;
		}
		ChunkRenderer chunkRenderer = EngineAccess.ChunkRenderer(clientMain);
		if (chunkRenderer?.poolsByRenderPass == null || chunkRenderer.textureIds == null)
		{
			Report("off (terrain pools unavailable)");
			return;
		}
		if (!_mvAtLightFillValid)
		{
			Report("waiting for the first frame");
			return;
		}
		Vec3d vec3d = clientMain.EntityPlayer?.CameraPos;
		if (vec3d == null || clientMain.EntityPlayer?.Pos == null)
		{
			Report("waiting for the player");
			return;
		}
		PushSelfEntityId(clientMain.EntityPlayer);
		try
		{
			RenderFrame(clientMain, chunkRenderer, vec3d, dynamicShadows, deltaTime);
		}
		catch (Exception ex)
		{
			_table.Clear();
			_capi.Logger.Warning("[SheyderMod] Dynamic shadows failed: " + ex.Message);
			if (++_consecutiveFailures >= 5)
			{
				_capi.Logger.Error("[SheyderMod] Dynamic shadows disabled after repeated failures.");
				_failedPermanently = true;
				ReleaseTargets();
			}
		}
	}

	private void RenderFrame(ClientMain game, ChunkRenderer chunks, Vec3d camPos, DynamicShadowsConfig cfg, float deltaTime)
	{
		int num = (cfg.PlacedLightShadows ? Math.Clamp(cfg.MaxPlacedLights, 1, 384) : 0);
		int num2 = (cfg.HandheldLightShadows ? Math.Clamp(cfg.HandheldLightCount, 1, 32) : 0);
		int maxLights = Math.Clamp(num + num2, 1, 384);
		bool logEnabled = ShadowProfile.LogEnabled;
		_prof.BeginFrame(logEnabled);
		_terrain.ClearProfile();
		_entities.ClearProfile();
		_geometry.TrackSources = logEnabled;
		_pairing.Clear();
		_geometry.Process(chunks, _slots, _terrain);
		_prof.Mark(ShadowProfile.Phase.Geometry);
		EntityPos pos = game.EntityPlayer.Pos;
		_unshadowed.Update(game, pos.X, pos.Y, pos.Z, camPos, !cfg.PlacedLightShadows, _capi.Logger);
		int num3 = _collector.Collect(_capi, game, _mvAtLightFill, cfg.HeightOffset, Math.Clamp(cfg.HandSideOffset, 0f, 0.2f), num, num2, cfg.RadiusBlocks, _lights);
		_prof.Mark(ShadowProfile.Phase.Collect);
		if (num3 <= 0)
		{
			Report("idle (no dynamic light in view)");
			return;
		}
		bool entityLayers = (cfg.EntityShadows || cfg.PlayerShadows || (cfg.ItemShadows && EntityCaster.ItemsAvailable)) && _entities.Ready;
		if (!_tiers.Apply(cfg, maxLights, entityLayers, _targets, _slots, out var rebuilt))
		{
			Report("off (shadow framebuffer unavailable)");
			return;
		}
		if (rebuilt)
		{
			ReportAllocation();
		}
		if (num3 > _slots.Capacity)
		{
			num3 = _slots.Capacity;
		}
		_visibility.MarkOnScreen(game, _lights, num3, _slots);
		_slots.Advance();
		_slots.BeginAssign(num3);
		_tiers.AssignTiers(_lights, num3, pos.X, pos.Y, pos.Z, cfg.NearTierDistance, cfg.MidTierDistance, _targets, _slots);
		_slots.Assign(_lights, num3, (cfg.TierFadeSeconds > 0f) ? (Math.Max(0f, deltaTime) / cfg.TierFadeSeconds) : 1f);
		_visibility.MarkFluid(game, _lights, num3, camPos, cfg, _slots, _targets);
		ResolveWindQueries();
		int num4 = _slots.ChooseRefreshes(_lights, num3, Math.Clamp(cfg.RefreshBudget, 1, 384), cfg.AnimatedShadowInterval, cfg.WorldChangeRedrawsPerFrame, FramesFor(cfg.DistantWorldChangeInterval), cfg.FarFreshCubesPerFrame);
		_prof.Mark(ShadowProfile.Phase.Assign);
		_faceMask.BeginFrame(game.PerspectiveProjectionMat, game.PerspectiveViewMat);
		if (num4 > 0)
		{
			RedrawCubes(game, chunks, camPos, num4);
		}
		_prof.Mark(ShadowProfile.Phase.Redraw);
		_entityPass.Render(game, camPos, _lights, num3, cfg, entityLayers, FramesPerRefresh(cfg.EntityShadowRate), _slots, _targets, _faceMask);
		_prof.Mark(ShadowProfile.Phase.Entities);
		_table.Pack(_slots, _lights, num3, camPos, _targets);
		_table.Upload();
		_clusters.Build(_table.Table, _table.Count, pos.X, pos.Y, pos.Z, camPos);
		_prof.Mark(ShadowProfile.Phase.Pack);
		_prof.EndFrame(_terrain, _entities, _slots, _geometry, num4, num3, _table.Count, _capi.Logger);
		if (SheyderModSystem.Debug)
		{
			_sanity.Run(_lights, num3, _slots, _targets, _table, camPos, _capi.Logger, logEnabled);
		}
		_extra = ComputeNearSourceBoost();
		_consecutiveFailures = 0;
		Report("rendering");
	}

	private void RedrawCubes(ClientMain game, ChunkRenderer chunks, Vec3d camPos, int redraws)
	{
		try
		{
			_terrain.Begin(game, chunks, camPos);
			int[] renderList = _slots.RenderList;
			for (int i = 0; i < redraws; i++)
			{
				int num = renderList[i];
				int num2 = _slots.RenderSlot(num);
				if (num2 < 0)
				{
					continue;
				}
				ref ShadowLight reference = ref _lights[num];
				bool flag = _slots.IsFluid(num);
				bool flag2 = _slots.GeometryUnchanged(num2, in reference);
				int num3 = (flag2 ? 63 : _slots.SolidFacesToDraw(num2, in reference));
				int foliageFaceMask = 63;
				if (flag2 || num3 != 63)
				{
					int num4 = ((flag2 | flag) ? _faceMask.NeededFaces(reference.WorldX, reference.WorldY, reference.WorldZ, reference.Range) : 0);
					if (flag2 && num4 == 0)
					{
						num4 = 63;
					}
					foliageFaceMask = (flag2 ? num4 : (num3 | num4));
				}
				bool windQueryOnPartial = _slots.WindNone(num2);
				_slots.BeginDraw(num2, in reference);
				bool foliage = _terrain.DrawCube(_targets, _slots.TierOf(num2), _slots.LocalLayer(num2), flag2, reference.WorldX, reference.WorldY, reference.WorldZ, reference.Range, reference.Placed, flag, num3, foliageFaceMask, num2, windQueryOnPartial, ref _slots[num2].FoliageStoreClear, out var windQueried);
				_slots.EndDraw(num2, foliage);
				if (windQueried)
				{
					_slots.WindQueryIssued(num2);
				}
			}
		}
		finally
		{
			_terrain.End();
		}
	}

	private int FramesPerRefresh(float rateHz)
	{
		if (rateHz <= 0f)
		{
			return 1;
		}
		double num = 1.0 / Math.Max(_frameSeconds, 0.0001);
		return Math.Max(1, (int)Math.Round(num / (double)rateHz));
	}

	private int FramesFor(float seconds)
	{
		if (!(seconds <= 0f))
		{
			return Math.Max(1, (int)Math.Round((double)seconds / Math.Max(_frameSeconds, 0.0001)));
		}
		return 1;
	}

	private void ResolveWindQueries()
	{
		for (int i = 0; i < _slots.Capacity; i++)
		{
			if (_slots.WindQueryDue(i))
			{
				if (_terrain.TryReadWindQuery(i, out var present))
				{
					_slots.SetWind(i, present);
				}
				else
				{
					_slots.AbandonStaleWindQuery(i);
				}
			}
		}
	}

	private void SnapshotLightFillMatrix()
	{
		if (_capi.World is ClientMain clientMain)
		{
			Array.Copy(clientMain.CurrentModelViewMatrixd, _mvAtLightFill, 16);
			_mvAtLightFillValid = true;
			_collector.SnapshotPlayer(clientMain);
		}
	}

	private void PushSelfEntityId(EntityPlayer player)
	{
		ShaderProgram entityanimated = ShaderPrograms.Entityanimated;
		if (entityanimated == null || entityanimated.ProgramId == 0)
		{
			return;
		}
		int num = (int)player.EntityId;
		if (entityanimated != _selfIdProgram || num != _selfIdValue)
		{
			int uniformLocation = GL.GetUniformLocation(entityanimated.ProgramId, "dl_selfEntityId");
			if (uniformLocation >= 0)
			{
				int integer = GL.GetInteger(GetPName.CurrentProgram);
				GL.UseProgram(entityanimated.ProgramId);
				GL.Uniform1(uniformLocation, num);
				GL.UseProgram(integer);
			}
			_selfIdProgram = entityanimated;
			_selfIdValue = num;
		}
	}

	private float ComputeNearSourceBoost()
	{
		float num = 1f;
		Vec3f vec3f = _capi.Ambient?.BlendedAmbientColor;
		if (vec3f != null)
		{
			num = (vec3f.X + vec3f.Y + vec3f.Z) / 3f;
		}
		float num2 = _capi.World?.Calendar?.DayLightStrength ?? 1f;
		return Math.Clamp(1f - num * num2, 0f, 1f);
	}

	private void OnBlockChanged(BlockPos pos, Block oldBlock)
	{
		DynamicShadowsConfig dynamicShadows = _getConfig().DynamicShadows;
		if (dynamicShadows.Enabled && pos.dimension == 0)
		{
			_pairing.BlockChanged(pos.X >> 5, pos.Y >> 5, pos.Z >> 5);
			_geometry.RecordBlock(pos.X, pos.Y, pos.Z);
			_unshadowed.RecordBlock(pos.X, pos.Y, pos.Z);
			if (dynamicShadows.PlacedLightShadows)
			{
				_collector.RecordBlockChange(pos.X, pos.Y, pos.Z);
			}
		}
	}

	private void OnChunkDirty(Vec3i chunkCoord, IWorldChunk chunk, EnumChunkDirtyReason reason)
	{
		DynamicShadowsConfig dynamicShadows = _getConfig().DynamicShadows;
		if (!dynamicShadows.Enabled)
		{
			return;
		}
		int num;
		if (reason == EnumChunkDirtyReason.MarkedDirty)
		{
			num = (_pairing.TakeChunk(chunkCoord.X, chunkCoord.Y, chunkCoord.Z) ? 1 : 0);
			if (num != 0 && dynamicShadows.PlacedLightShadows)
			{
				goto IL_0066;
			}
		}
		else
		{
			num = 0;
		}
		_collector.InvalidateChunk(chunkCoord.X, chunkCoord.Y, chunkCoord.Z);
		goto IL_0066;
		IL_0066:
		if (num == 0)
		{
			_geometry.RecordChunk(chunkCoord.X, chunkCoord.Y, chunkCoord.Z);
			_unshadowed.RecordChunk(chunkCoord.X, chunkCoord.Y, chunkCoord.Z);
		}
	}

	private void OnPoolEdit(MeshDataPool pool, ModelDataPoolLocation location, MeshData? mesh, bool added, int chunkX, int chunkY, int chunkZ)
	{
		if (_getConfig().DynamicShadows.Enabled)
		{
			_geometry.RecordEdit(pool, location, added, chunkX, chunkY, chunkZ);
		}
	}

	internal void PushFactorUniforms(ShaderProgram s)
	{
		PushFactorUniforms(s, 0);
	}

	private void PushTransparentUniforms(ShaderProgram s)
	{
		PushFactorUniforms(s, 4);
	}

	private void PushFactorUniforms(ShaderProgram s, int minUnit)
	{
		DynamicShadowsConfig dynamicShadows = _getConfig().DynamicShadows;
		int firstUnit = _table.Push(s, _targets, dynamicShadows, _strength, _extra, minUnit);
		_clusters.Push(s, firstUnit);
		if (dynamicShadows.GrassShadows)
		{
			DefaultShaderUniforms shaderUniforms = _capi.Render.ShaderUniforms;
			bool animatedShadows = dynamicShadows.AnimatedShadows;
			s.Uniform("dl_windWaveCounter", animatedShadows ? shaderUniforms.WindWaveCounter : 0f);
			s.Uniform("dl_windWaveCounterHF", animatedShadows ? shaderUniforms.WindWaveCounterHighFreq : 0f);
			s.Uniform("dl_windSpeed", shaderUniforms.WindSpeed);
			s.Uniform("dl_windIntensity", shaderUniforms.WindWaveIntensity);
			Vec3d playerReferencePos = shaderUniforms.playerReferencePos;
			_windRef.Set((float)playerReferencePos.X, (float)playerReferencePos.Y, (float)playerReferencePos.Z);
			s.Uniform("dl_windRef", _windRef);
		}
	}

	internal void PushRelightUniforms(ShaderProgram s)
	{
		DynamicShadowsConfig dynamicShadows = _getConfig().DynamicShadows;
		s.Uniform("dl_count", _table.Count);
		s.Uniform("dl_extra", _extra);
		s.Uniform("dl_debug", dynamicShadows.Debug ? 1f : 0f);
		_unshadowed.Push(s, SheyderModSystem.Debug && dynamicShadows.DebugUnshadowedLight);
	}

	private void ReleaseTargets()
	{
		_targets.Dispose();
		_slots.Reset(TierPlanner.NoSlots);
		_table.Clear();
		_terrain.InvalidateIndex();
		_geometry.Clear();
		_unshadowed.Release();
	}

	private bool ReloadShaders()
	{
		bool result = _terrain.Reload();
		_entities.Reload();
		return result;
	}

	public void Dispose()
	{
		_capi.Event.ReloadShader -= ReloadShaders;
		_capi.Event.ChunkDirty -= OnChunkDirty;
		_capi.Event.BlockChanged -= OnBlockChanged;
		PoolEditPatch.OnEdit = (PoolEditPatch.Handler)Delegate.Remove(PoolEditPatch.OnEdit, _onPoolEdit);
		if ((Delegate?)TransparentReceiverPatch.Feed == (Delegate?)_feedTransparent)
		{
			TransparentReceiverPatch.Feed = null;
		}
		_terrain.Dispose();
		_entities.Dispose();
		_targets.Dispose();
		_clusters.Dispose();
		_table.Dispose();
		_unshadowed.Dispose();
		GC.SuppressFinalize(this);
	}

	private void Report(string state)
	{
		if (!(state == _reported))
		{
			_reported = state;
			if (ShadowProfile.LogEnabled)
			{
				_capi.Logger.Notification("[SheyderMod] Dynamic shadows: {0}.", state);
			}
		}
	}

	private void ReportAllocation()
	{
		if (ShadowProfile.LogEnabled)
		{
			_capi.Logger.Notification("[SheyderMod] Dynamic shadows: near {0}x{1}/{2}L + mid {3}x{4}/{5}L + far {6}x{7}/{8}L, {9:F1} MB.", _targets.SlotCount(0), _targets.FaceSize(0), _targets.LayersPerSlot(0), _targets.SlotCount(1), _targets.FaceSize(1), _targets.LayersPerSlot(1), _targets.SlotCount(2), _targets.FaceSize(2), _targets.LayersPerSlot(2), _targets.MegabytesHeld);
		}
	}

	private string DescribeBlock(int x, int y, int z)
	{
		IBlockAccessor blockAccessor = _capi.World?.BlockAccessor;
		if (blockAccessor == null)
		{
			return "?";
		}
		_describePos.Set(x, y, z);
		string text = blockAccessor.GetBlock(_describePos)?.Code?.ToString() ?? "?";
		BlockEntity blockEntity = blockAccessor.GetBlockEntity(_describePos);
		if (blockEntity != null)
		{
			return text + " [" + blockEntity.GetType().Name + "]";
		}
		return text;
	}
}
