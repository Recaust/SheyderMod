using Newtonsoft.Json;
using SheyderMod.Core;

namespace SheyderMod.Features.Deferred;

public class DeferredConfig
{
	public bool Enabled { get; set; } = true;

	[JsonIgnore]
	public bool Usable
	{
		get
		{
			if (Enabled)
			{
				return !ConflictReport.TerrainConflict;
			}
			return false;
		}
	}

	public bool Debug { get; set; }

	public bool DebugBakedBlockLight { get; set; }

	public bool DebugRelightFloor { get; set; }
}
