#version 330 core

// SheyderMod: sun/moon shadow caster for the CUTOUT passes. The same alpha test as the engine's
// chunkshadowmap.fsh -- without it a leaf block casts as a solid cube. No colour output: the shadow target
// has no colour attachment, only depth is written.

uniform sampler2D tex2d;

in vec2 uv;

void main()
{
	if (texture(tex2d, uv).a < 0.02) discard;
}
