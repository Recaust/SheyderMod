#version 330 core

// SheyderMod: entity caster for the dynamic shadow cubes.
//
// Writes what the terrain caster writes -- nothing but depth, through the same projection the terrain
// store of the light was drawn with -- so the lookup cannot tell an entity's shadow from a wall's.
//
// Entity meshes are drawn two-sided and record their NEAR side, the same side the terrain caster's
// solid store holds. What is stored only has to be their silhouette.

in vec2 uv;

uniform sampler2D entityTex;

void main()
{
	// The engine's own entity shadow cutout, kept at its threshold: without it every transparent
	// texel of a mob's texture casts, and a seraph throws the shadow of a signboard.
	if (texture(entityTex, uv).a < 0.01) discard;
}
