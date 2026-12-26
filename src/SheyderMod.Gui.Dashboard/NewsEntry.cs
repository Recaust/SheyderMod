using System.Collections.Generic;

namespace SheyderMod.Gui.Dashboard;

public sealed class NewsEntry
{
	public string Version { get; set; } = "";

	public string Summary { get; set; } = "";

	public List<string> Items { get; set; } = new List<string>();
}
