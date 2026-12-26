using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.Client.NoObf;

namespace SheyderMod.Features.SunShadows.Engine;

internal sealed class EngineTerrainShadowPass
{
	private const string FarName = "ShadowFar-ret-sf";

	private const string NearName = "ShadowNear-ret-sn";

	private RenderHandler? _far;

	private RenderHandler? _near;

	private ClientEventManager? _owner;

	internal bool Suppress(ClientMain game)
	{
		ClientEventManager eventManager = game.eventManager;
		if (eventManager?.renderersByStage == null)
		{
			return false;
		}
		if (_far != null && _owner == eventManager)
		{
			return true;
		}
		_far = (_near = null);
		_owner = eventManager;
		_far = Take(eventManager, EnumRenderStage.ShadowFar, "ShadowFar-ret-sf");
		_near = Take(eventManager, EnumRenderStage.ShadowNear, "ShadowNear-ret-sn");
		if (_far != null && _near != null)
		{
			return true;
		}
		Restore();
		return false;
	}

	internal void Restore()
	{
		if (_owner?.renderersByStage != null)
		{
			if (_far != null)
			{
				Put(_owner, EnumRenderStage.ShadowFar, _far);
			}
			if (_near != null)
			{
				Put(_owner, EnumRenderStage.ShadowNear, _near);
			}
		}
		_far = (_near = null);
		_owner = null;
	}

	private static RenderHandler? Take(ClientEventManager events, EnumRenderStage stage, string name)
	{
		List<RenderHandler> list = events.renderersByStage[(int)stage];
		for (int i = 0; i < list.Count; i++)
		{
			if (!(list[i]?.ProfilingName != name))
			{
				RenderHandler result = list[i];
				list.RemoveAt(i);
				return result;
			}
		}
		return null;
	}

	private static void Put(ClientEventManager events, EnumRenderStage stage, RenderHandler handler)
	{
		List<RenderHandler> list = events.renderersByStage[(int)stage];
		if (!list.Contains(handler))
		{
			double renderOrder = handler.Renderer.RenderOrder;
			int i;
			for (i = 0; i < list.Count && renderOrder > list[i].Renderer.RenderOrder; i++)
			{
			}
			list.Insert(i, handler);
		}
	}
}
