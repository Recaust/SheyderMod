using System.Collections.Generic;

namespace SheyderMod.Core;

public interface IRenderPass
{
	IReadOnlyList<RenderStep> Steps { get; }
}
