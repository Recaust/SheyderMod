using System;

namespace SheyderMod.Features.BlockLight.Rays;

[Flags]
internal enum LightBlockerKind : byte
{
	None = 0,
	Door = 1,
	Trapdoor = 2
}
