using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace SheyderMod.Gui.Dashboard;

public sealed class NewsFeed
{
	private static readonly AssetLocation Location = new AssetLocation("sheydermod", "config/news.json");

	public List<NewsEntry> Entries { get; set; } = new List<NewsEntry>();

	public static NewsFeed Load(ICoreClientAPI capi)
	{
		try
		{
			return capi.Assets.TryGet(Location)?.ToObject<NewsFeed>() ?? new NewsFeed();
		}
		catch (Exception ex)
		{
			capi.Logger.Warning($"[SheyderMod] Could not read {Location}: {ex.Message}");
			return new NewsFeed();
		}
	}
}
