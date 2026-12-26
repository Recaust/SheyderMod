#version 330 core

// SheyderMod: Mechanical-power shadow pass (fragment). Depth-only shadow write with an
// alpha-tested cutout: samples the block atlas and discards transparent texels so gears
// and axles cast their real silhouette. Colour output is unused.
//
// Stands in for the engine's "instanced" program, the one MechNetworkRenderer hands to its
// sub-renderers, so it keeps that program's names: the sampler is "tex" (a sub-renderer may
// bind its own atlas page to it) and the cutout uses the same alpha test (0.1), so the
// shadow has the shape that is drawn.

uniform sampler2D tex;

in vec2 uv;
out vec4 outColor;

void main()
{
	outColor = texture(tex, uv);
	if (outColor.a < 0.1) discard;
}
