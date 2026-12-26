using System.Collections.Generic;

namespace SheyderMod.Core;

public interface IPostEffect
{
	IReadOnlyList<PostStep> Steps { get; }
}
