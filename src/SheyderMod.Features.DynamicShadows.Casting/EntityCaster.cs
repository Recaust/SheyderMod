using System;
using System.Collections.Generic;
using System.Diagnostics;
using OpenTK.Graphics.OpenGL;
using SheyderMod.Core;
using SheyderMod.Features.DynamicShadows.Engine;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

namespace SheyderMod.Features.DynamicShadows.Casting;

internal sealed class EntityCaster : IDisposable
{
	private struct ItemDraw
	{
		internal MultiTextureMeshRef Mesh;

		internal float[] Model;
	}

	private struct Candidate
	{
		internal EntityShapeRenderer Renderer;

		internal double X;

		internal double Y;

		internal double Z;

		internal double CX;

		internal double CY;

		internal double CZ;

		internal double Radius;

		internal bool IsSelf;

		internal bool Posed;

		internal int HeldFirst;

		internal int HeldCount;
	}

	private struct Drop
	{
		internal EntityItemRenderer Renderer;

		internal EntityItem Entity;

		internal double X;

		internal double Y;

		internal double Z;

		internal bool OffScreen;

		internal int Item;
	}

	private const string ShaderName = "dynshadowentity";

	private readonly ICoreClientAPI _capi;

	private readonly CubeGeometry _faces = new CubeGeometry();

	private readonly GlStateGuard _guard = new GlStateGuard();

	private readonly double[] _proj = Mat4d.Create();

	private readonly double[] _viewRel = Mat4d.Create();

	private readonly float[] _projFloats = new float[16];

	private readonly float[] _viewFloats = new float[16];

	private readonly float[] _itemMv = new float[16];

	private readonly Matrixf _heldMat = new Matrixf();

	private ShaderProgram? _shader;

	private ClientMain? _game;

	private Vec3d? _camPos;

	private ItemDraw[] _items = new ItemDraw[16];

	private int _itemCount;

	private readonly HeldItemCapturePatch.Sink _heldSink;

	private int _captureTarget;

	private BoneAtlasUbo? _bones;

	internal int EntityDraws;

	internal int ItemDraws;

	internal int ItemPoses;

	internal int BoneUploads;

	internal double CaptureMs;

	internal int LightsDrawn;

	internal int LightsKept;

	internal int LightsAtPlayerRate;

	internal int LightsStatic;

	private const double CarrierExcludeDist = 0.7;

	private const double DropCarrierBelow = 2.5;

	private const double DropCarrierAbove = 0.5;

	private const double BodyCullMargin = 1.5;

	private const double BodyCullFallbackRadius = 2.0;

	private const double DropCullLift = 0.25;

	private const double DropCullRadius = 1.0;

	private const double SignaturePosScale = 64.0;

	private const double PlayerMargin = 2.0;

	private long _selfId;

	private bool _castHeld;

	private Candidate[] _candidates = new Candidate[32];

	private int _candidateCount;

	private const int Unposed = -1;

	private const int NoMesh = -2;

	private Drop[] _drops = new Drop[32];

	private int _dropCount;

	private readonly HashSet<(long Cell, int Item)> _dropCells = new HashSet<(long, int)>();

	private readonly List<int> _casters = new List<int>();

	private readonly List<double> _casterDist = new List<double>();

	private readonly List<int> _casterFaces = new List<int>();

	private readonly List<int> _dropSel = new List<int>();

	private readonly List<double> _dropDist = new List<double>();

	private readonly List<int> _dropFaces = new List<int>();

	private readonly List<(double X, double Y, double Z)> _players = new List<(double, double, double)>();

	internal bool Ready
	{
		get
		{
			if (_shader != null)
			{
				return EngineAccess.EntitiesOk;
			}
			return false;
		}
	}

	internal static bool ItemsAvailable
	{
		get
		{
			if (!EngineCompat.IsAvailable(ModFeature.ShadowHeldItems))
			{
				return EngineCompat.IsAvailable(ModFeature.ShadowDroppedItems);
			}
			return true;
		}
	}

	internal int SelectedBodies => _casters.Count;

	internal EntityCaster(ICoreClientAPI capi)
	{
		_capi = capi;
		_heldSink = OnHeldItem;
	}

	internal void ClearProfile()
	{
		EntityDraws = (LightsDrawn = (LightsKept = (LightsAtPlayerRate = (LightsStatic = (BoneUploads = 0)))));
		ItemDraws = (ItemPoses = 0);
		CaptureMs = 0.0;
	}

	internal bool Reload()
	{
		ReleaseShader();
		ShaderProgram shaderProgram = CasterProgram.Compile(_capi, "dynshadowentity");
		if (shaderProgram == null)
		{
			return false;
		}
		_bones = new BoneAtlasUbo(shaderProgram.ProgramId, "Animation", GlobalConstants.MaxAnimatedElements * 16 * 4);
		shaderProgram.UBOs["Animation"] = _bones;
		_shader = shaderProgram;
		return EngineAccess.EnsureEntities(_capi.Logger);
	}

	internal void Begin(ClientMain game, Vec3d camPos)
	{
		_game = game;
		_camPos = camPos;
		int textureId = game.EntityAtlasManager.AtlasTextures[0].TextureId;
		if (game.EntityPlayer != null)
		{
			game.EntityPlayer.selfNowShadowPass = true;
		}
		_bones?.BeginFrame(_candidateCount);
		long timestamp = Stopwatch.GetTimestamp();
		_guard.Capture();
		CaptureMs += Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;
		GL.Disable(EnableCap.Blend);
		GL.Enable(EnableCap.DepthTest);
		GL.DepthMask(flag: true);
		GL.Disable(EnableCap.CullFace);
		GL.Disable(EnableCap.ScissorTest);
		_shader.Use();
		_shader.BindTexture2D("entityTex", textureId, 0);
		_shader.Uniform("dl_itemMode", 0);
		game.GlMatrixModeModelView();
		game.GlPushMatrix();
	}

	internal bool DrawLight(CubeTextures targets, int tier, int localLayer, double lx, double ly, double lz, float range, bool placed, int faceMask, ref int facesClear)
	{
		LightsDrawn++;
		int num = 0;
		_casterFaces.Clear();
		for (int i = 0; i < _casters.Count; i++)
		{
			int num2 = _casters[i];
			ref Candidate reference = ref _candidates[num2];
			int num3 = CubeGeometry.FacesTouchedBySphere(reference.CX - lx, reference.CY - ly, reference.CZ - lz, reference.Radius) & faceMask;
			_casterFaces.Add(num3);
			if (num3 != 0)
			{
				PoseBody(num2);
				num |= num3;
			}
		}
		_dropFaces.Clear();
		for (int j = 0; j < _dropSel.Count; j++)
		{
			int num4 = _dropSel[j];
			ref Drop reference2 = ref _drops[num4];
			int num5 = CubeGeometry.FacesTouchedBySphere(reference2.X - lx, reference2.Y + 0.25 - ly, reference2.Z - lz, 1.0) & faceMask;
			if (num5 != 0)
			{
				PoseDrop(num4);
				if (reference2.Item < 0)
				{
					num5 = 0;
				}
			}
			_dropFaces.Add(num5);
			num |= num5;
		}
		if ((num | (faceMask & ~facesClear)) == 0)
		{
			return false;
		}
		ClientMain game = _game;
		ShaderProgram shader = _shader;
		Vec3d camPos = _camPos;
		double eyeX = lx - camPos.X;
		double eyeY = ly - camPos.Y;
		double eyeZ = lz - camPos.Z;
		double near = CubeGeometry.NearPlaneFor(placed);
		Mat4d.Perspective(_proj, Math.PI / 2.0, 1.0, near, range);
		for (int k = 0; k < 16; k++)
		{
			_projFloats[k] = (float)_proj[k];
		}
		shader.UniformMatrix("projectionMatrix", _projFloats);
		targets.BindTier(tier);
		for (int l = 0; l < 6; l++)
		{
			int num6 = 1 << l;
			if ((faceMask & num6) == 0)
			{
				continue;
			}
			if ((num & num6) == 0)
			{
				if ((facesClear & num6) == 0)
				{
					targets.AttachAndClearEntity(tier, localLayer, l);
					facesClear |= num6;
				}
				continue;
			}
			facesClear &= ~num6;
			targets.AttachAndClearEntity(tier, localLayer, l);
			_faces.BuildView(l, eyeX, eyeY, eyeZ, _viewRel);
			game.GlLoadMatrix(_viewRel);
			bool flag = false;
			for (int m = 0; m < _casters.Count; m++)
			{
				if ((_casterFaces[m] & num6) != 0)
				{
					ref Candidate reference3 = ref _candidates[_casters[m]];
					reference3.Renderer.DoRender3DOpaqueBatched(0f, isShadowPass: true);
					EntityDraws++;
					if (reference3.HeldCount > 0)
					{
						flag = true;
					}
				}
			}
			for (int n = 0; n < _dropFaces.Count; n++)
			{
				if (flag)
				{
					break;
				}
				if ((_dropFaces[n] & num6) != 0)
				{
					flag = true;
				}
			}
			if (flag)
			{
				DrawItems(shader, num6);
			}
		}
		return num != 0;
	}

	private void DrawItems(ShaderProgram s, int bit)
	{
		for (int i = 0; i < 16; i++)
		{
			_viewFloats[i] = (float)_viewRel[i];
		}
		s.Uniform("dl_itemMode", 1);
		for (int j = 0; j < _casters.Count; j++)
		{
			if ((_casterFaces[j] & bit) != 0)
			{
				ref Candidate reference = ref _candidates[_casters[j]];
				for (int k = 0; k < reference.HeldCount; k++)
				{
					DrawItem(s, reference.HeldFirst + k);
				}
			}
		}
		for (int l = 0; l < _dropSel.Count; l++)
		{
			if ((_dropFaces[l] & bit) != 0)
			{
				DrawItem(s, _drops[_dropSel[l]].Item);
			}
		}
		s.Uniform("dl_itemMode", 0);
	}

	private void DrawItem(ShaderProgram s, int index)
	{
		ref ItemDraw reference = ref _items[index];
		Mat4f.Mul(_itemMv, _viewFloats, reference.Model);
		s.UniformMatrix("modelViewMatrix", _itemMv);
		_capi.Render.RenderMultiTextureMesh(reference.Mesh, "entityTex");
		ItemDraws++;
	}

	internal void End()
	{
		BoneUploads += _bones?.Uploads ?? 0;
		if (_game?.EntityPlayer != null)
		{
			_game.EntityPlayer.selfNowShadowPass = false;
		}
		if (_game != null)
		{
			_game.GlMatrixModeModelView();
			_game.GlPopMatrix();
		}
		if (_shader != null && ShaderProgramBase.CurrentShaderProgram == _shader)
		{
			_shader.Stop();
		}
		if (_guard.Held)
		{
			_guard.Release();
			GL.BindTexture(TextureTarget.Texture2D, 0);
		}
		_game = null;
		_camPos = null;
	}

	private void PoseBody(int index)
	{
		ref Candidate reference = ref _candidates[index];
		if (reference.Posed)
		{
			return;
		}
		reference.Posed = true;
		reference.HeldFirst = _itemCount;
		reference.HeldCount = 0;
		EntityShapeRenderer renderer = reference.Renderer;
		if (renderer is EntityPlayerShapeRenderer entityPlayerShapeRenderer)
		{
			if (reference.IsSelf)
			{
				entityPlayerShapeRenderer.OriginPos.Set(0f, 0f, 0f);
			}
			entityPlayerShapeRenderer.loadModelMatrixForPlayer(entityPlayerShapeRenderer.entity, reference.IsSelf, 0f, isShadowPass: true);
		}
		else
		{
			renderer.loadModelMatrix(renderer.entity, 0f, isShadowPass: true);
		}
		if (_castHeld)
		{
			CaptureHeld(index);
		}
	}

	private void CaptureHeld(int index)
	{
		EntityShapeRenderer renderer = _candidates[index].Renderer;
		if (!renderer.DoRenderHeldItem || HeldItemCapturePatch.IsSpectator(renderer))
		{
			return;
		}
		IAnimationManager animManager = renderer.entity.AnimManager;
		if (animManager != null && animManager.ActiveAnimationsByAnimCode?.ContainsKey("lie") == true)
		{
			return;
		}
		_captureTarget = index;
		HeldItemCapturePatch.Capture = _heldSink;
		try
		{
			HeldItemCapturePatch.RenderHeldItem(renderer, 0f, arg3: true, arg4: false);
			HeldItemCapturePatch.RenderHeldItem(renderer, 0f, arg3: true, arg4: true);
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.ShadowHeldItems, e);
		}
		finally
		{
			HeldItemCapturePatch.Capture = null;
		}
	}

	private void OnHeldItem(EntityShapeRenderer holder, ItemStack stack, AttachmentPointAndPose apap, ItemRenderInfo renderInfo)
	{
		AttachmentPoint attachmentPoint = apap?.AttachPoint;
		if (renderInfo?.Transform != null && renderInfo.ModelRef != null && attachmentPoint != null)
		{
			ItemPoses++;
			ModelTransform modelTransform = renderInfo.Transform.EnsureDefaultValues();
			FastVec3f origin = modelTransform.Origin;
			FastVec3f translation = modelTransform.Translation;
			FastVec3f rotation = modelTransform.Rotation;
			FastVec3f scaleXYZ = modelTransform.ScaleXYZ;
			_heldMat.Set(holder.ModelMat).Mul(apap.AnimModelMatrix).Translate(origin.X, origin.Y, origin.Z)
				.Scale(scaleXYZ.X, scaleXYZ.Y, scaleXYZ.Z)
				.Translate(attachmentPoint.PosX / 16.0 + (double)translation.X, attachmentPoint.PosY / 16.0 + (double)translation.Y, attachmentPoint.PosZ / 16.0 + (double)translation.Z)
				.Rotate((float)(attachmentPoint.RotationX + (double)rotation.X) * ((float)Math.PI / 180f), (float)(attachmentPoint.RotationY + (double)rotation.Y) * ((float)Math.PI / 180f), (float)(attachmentPoint.RotationZ + (double)rotation.Z) * ((float)Math.PI / 180f))
				.Translate(0f - origin.X, 0f - origin.Y, 0f - origin.Z);
			AddItem(renderInfo.ModelRef, _heldMat.Values);
			_candidates[_captureTarget].HeldCount++;
		}
	}

	private void PoseDrop(int index)
	{
		ref Drop reference = ref _drops[index];
		if (reference.Item != -1)
		{
			return;
		}
		reference.Item = -2;
		EntityItemRenderer renderer = reference.Renderer;
		try
		{
			ItemRenderInfo itemStackRenderInfo = _capi.Render.GetItemStackRenderInfo(reference.Entity.Slot, EnumItemRenderTarget.Ground, 0f);
			ItemPoses++;
			if (itemStackRenderInfo.ModelRef == null || itemStackRenderInfo.Transform == null)
			{
				return;
			}
			if (reference.OffScreen)
			{
				Vec3d vec3d = DroppedItemAccess.LerpedPos(renderer);
				double x = vec3d.X;
				double y = vec3d.Y;
				double z = vec3d.Z;
				vec3d.Set(reference.X, reference.Y, reference.Z);
				try
				{
					DroppedItemAccess.LoadModelMatrix(renderer, itemStackRenderInfo, arg3: true, 0f);
				}
				finally
				{
					vec3d.Set(x, y, z);
				}
			}
			else
			{
				DroppedItemAccess.LoadModelMatrix(renderer, itemStackRenderInfo, arg3: true, 0f);
			}
			reference.Item = AddItem(itemStackRenderInfo.ModelRef, renderer.ModelMat);
		}
		catch (Exception e)
		{
			EngineCompat.Failed(ModFeature.ShadowDroppedItems, e);
		}
	}

	private int AddItem(MultiTextureMeshRef mesh, float[] model)
	{
		if (_itemCount == _items.Length)
		{
			Array.Resize(ref _items, _items.Length * 2);
		}
		ref ItemDraw reference = ref _items[_itemCount];
		ref float[] model2 = ref reference.Model;
		if (model2 == null)
		{
			model2 = new float[16];
		}
		Array.Copy(model, reference.Model, 16);
		reference.Mesh = mesh;
		return _itemCount++;
	}

	public void Dispose()
	{
		ReleaseShader();
	}

	private void ReleaseShader()
	{
		if (_shader == null)
		{
			return;
		}
		foreach (UBORef value in _shader.UBOs.Values)
		{
			value?.Dispose();
		}
		_shader.UBOs.Clear();
		_shader.Dispose();
		_shader = null;
		_bones = null;
	}

	internal void Gather(ClientMain game, bool castEntities, bool castPlayer, bool castItems, double fullRateRadius, double minX, double minY, double minZ, double maxX, double maxY, double maxZ)
	{
		_candidateCount = 0;
		_dropCount = 0;
		_itemCount = 0;
		_players.Clear();
		_dropCells.Clear();
		_castHeld = castItems && EngineCompat.IsAvailable(ModFeature.ShadowHeldItems);
		bool flag = castItems && EngineCompat.IsAvailable(ModFeature.ShadowDroppedItems);
		if (!EngineAccess.EntitiesOk)
		{
			return;
		}
		EntityPos entityPos = game.EntityPlayer?.Pos;
		if (entityPos == null)
		{
			return;
		}
		_selfId = game.EntityPlayer.EntityId;
		double num = fullRateRadius * fullRateRadius;
		foreach (KeyValuePair<long, EntityRenderer> item in EngineAccess.EntityRenderers(game))
		{
			if (item.Value is EntityShapeRenderer { entity: var entity } entityShapeRenderer)
			{
				if (entity == null)
				{
					continue;
				}
				bool flag2 = entity.EntityId == _selfId;
				if (flag2 ? (!castPlayer) : (!castEntities))
				{
					continue;
				}
				double x = entity.Pos.X;
				double internalY = entity.Pos.InternalY;
				double z = entity.Pos.Z;
				if (entityShapeRenderer is EntityPlayerShapeRenderer)
				{
					double num2 = x - entityPos.X;
					double num3 = internalY - entityPos.InternalY;
					double num4 = z - entityPos.Z;
					if (flag2 || num2 * num2 + num3 * num3 + num4 * num4 <= num)
					{
						_players.Add((x, internalY, z));
					}
				}
				if (!(x < minX) && !(x > maxX) && !(internalY < minY) && !(internalY > maxY) && !(z < minZ) && !(z > maxZ))
				{
					AddBody(entityShapeRenderer, entity, x, internalY, z, flag2);
				}
			}
			else if (flag && item.Value is EntityItemRenderer renderer)
			{
				AddDrop(renderer, minX, minY, minZ, maxX, maxY, maxZ);
			}
		}
	}

	private void AddBody(EntityShapeRenderer renderer, Entity e, double x, double y, double z, bool isSelf)
	{
		double cX = x;
		double cY = y + 1.0;
		double cZ = z;
		double radius = 2.0;
		Cuboidf selectionBox = e.SelectionBox;
		if (selectionBox != null)
		{
			cX = x + (double)(selectionBox.X1 + selectionBox.X2) * 0.5;
			cY = y + (double)(selectionBox.Y1 + selectionBox.Y2) * 0.5;
			cZ = z + (double)(selectionBox.Z1 + selectionBox.Z2) * 0.5;
			double num = (double)selectionBox.XSize * 0.5;
			double num2 = (double)selectionBox.YSize * 0.5;
			double num3 = (double)selectionBox.ZSize * 0.5;
			radius = Math.Sqrt(num * num + num2 * num2 + num3 * num3) + 1.5;
		}
		if (_candidateCount == _candidates.Length)
		{
			Array.Resize(ref _candidates, _candidates.Length * 2);
		}
		_candidates[_candidateCount++] = new Candidate
		{
			Renderer = renderer,
			X = x,
			Y = y,
			Z = z,
			CX = cX,
			CY = cY,
			CZ = cZ,
			Radius = radius,
			IsSelf = isSelf
		};
	}

	private void AddDrop(EntityItemRenderer renderer, double minX, double minY, double minZ, double maxX, double maxY, double maxZ)
	{
		if (!(renderer.entity is EntityItem { Alive: not false, Slot: var slot } entityItem))
		{
			return;
		}
		ItemStack itemStack = slot?.Itemstack;
		if (itemStack?.Collectible?.Code == null)
		{
			return;
		}
		bool flag = !entityItem.IsRendered;
		double x;
		double num;
		double z;
		if (flag)
		{
			x = entityItem.Pos.X;
			num = entityItem.Pos.InternalY;
			z = entityItem.Pos.Z;
		}
		else
		{
			Vec3d obj = DroppedItemAccess.LerpedPos(renderer);
			x = obj.X;
			num = obj.Y;
			z = obj.Z;
		}
		if (x < minX || x > maxX || num < minY || num > maxY || z < minZ || z > maxZ)
		{
			return;
		}
		long item = CellKey.Pack((int)Math.Floor(x), (int)Math.Floor(num), (int)Math.Floor(z));
		if (_dropCells.Add((item, (itemStack.Class == EnumItemClass.Block) ? itemStack.Id : (~itemStack.Id))))
		{
			if (_dropCount == _drops.Length)
			{
				Array.Resize(ref _drops, _drops.Length * 2);
			}
			_drops[_dropCount++] = new Drop
			{
				Renderer = renderer,
				Entity = entityItem,
				X = x,
				Y = num,
				Z = z,
				OffScreen = flag,
				Item = -1
			};
		}
	}

	internal int Select(in ShadowLight light, int bodyCap, int dropCap, out ulong signature)
	{
		_casters.Clear();
		_casterDist.Clear();
		_dropSel.Clear();
		_dropDist.Clear();
		double num = (double)light.Range * (double)light.Range;
		bool isMovable = light.IsMovable;
		for (int i = 0; i < _candidateCount; i++)
		{
			ref Candidate reference = ref _candidates[i];
			double num2 = reference.X - light.WorldX;
			double num3 = reference.Y - light.WorldY;
			double num4 = reference.Z - light.WorldZ;
			double num5 = num2 * num2 + num3 * num3 + num4 * num4;
			if (!(num5 > num) && (!isMovable || !(num2 * num2 + num4 * num4 < 0.48999999999999994)))
			{
				InsertNearest(_casters, _casterDist, i, num5, bodyCap);
			}
		}
		if (dropCap > 0)
		{
			for (int j = 0; j < _dropCount; j++)
			{
				ref Drop reference2 = ref _drops[j];
				double num6 = reference2.X - light.WorldX;
				double num7 = reference2.Y - light.WorldY;
				double num8 = reference2.Z - light.WorldZ;
				double num9 = num6 * num6 + num7 * num7 + num8 * num8;
				if (!(num9 > num) && (!isMovable || !(num6 * num6 + num8 * num8 < 0.48999999999999994) || !(num7 > -2.5) || !(num7 < 0.5)))
				{
					InsertNearest(_dropSel, _dropDist, j, num9, dropCap);
				}
			}
		}
		signature = ((_casters.Count == 0 && _dropSel.Count > 0) ? DropSignature() : 0);
		return _casters.Count + _dropSel.Count;
	}

	private static void InsertNearest(List<int> ids, List<double> dists, int index, double distSq, int cap)
	{
		int count = ids.Count;
		if (count < cap || !(distSq >= dists[count - 1]))
		{
			int num = count;
			while (num > 0 && dists[num - 1] > distSq)
			{
				num--;
			}
			ids.Insert(num, index);
			dists.Insert(num, distSq);
			if (ids.Count > cap)
			{
				ids.RemoveAt(ids.Count - 1);
				dists.RemoveAt(dists.Count - 1);
			}
		}
	}

	private ulong DropSignature()
	{
		ulong num = 14695981039346656037uL;
		for (int i = 0; i < _dropSel.Count; i++)
		{
			ref Drop reference = ref _drops[_dropSel[i]];
			EntityItemRenderer renderer = reference.Renderer;
			num = Mix(num, reference.Entity.EntityId);
			num = Mix(num, (long)Math.Floor(reference.X * 64.0));
			num = Mix(num, (long)Math.Floor(reference.Y * 64.0));
			num = Mix(num, (long)Math.Floor(reference.Z * 64.0));
			num = Mix(num, (long)MathF.Round(DroppedItemAccess.XAngle(renderer)));
			num = Mix(num, (long)MathF.Round(DroppedItemAccess.YAngle(renderer)));
			num = Mix(num, (long)MathF.Round(DroppedItemAccess.ZAngle(renderer)));
		}
		return num;
	}

	private static ulong Mix(ulong h, long v)
	{
		h = (h ^ (ulong)v) * 1099511628211L;
		return h ^ (h >> 31);
	}

	internal bool AnyPlayerNear(in ShadowLight light)
	{
		double num = (double)light.Range + 2.0;
		double num2 = num * num;
		for (int i = 0; i < _players.Count; i++)
		{
			(double X, double Y, double Z) tuple = _players[i];
			double item = tuple.X;
			double item2 = tuple.Y;
			double item3 = tuple.Z;
			double num3 = item - light.WorldX;
			double num4 = item2 - light.WorldY;
			double num5 = item3 - light.WorldZ;
			if (num3 * num3 + num4 * num4 + num5 * num5 <= num2)
			{
				return true;
			}
		}
		return false;
	}
}
