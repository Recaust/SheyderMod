#version 330 core
#extension GL_ARB_explicit_attrib_location: enable

// SheyderMod: entity caster for the dynamic shadow cubes.
//
// Vendored from the engine's shadowmapentityanimated.vsh, and the attribute layout is the part that
// must not drift: the meshes handed to this program are the engine's own entity meshes, so every
// location below has to keep naming what the engine packed into it. Only the lines marked below are
// additions.
//
// ITEMS go through the same program (dl_itemMode): a held tool, a dropped stack. Their inventory meshes
// share locations 0 and 1 (position, uv) with the entity layout and have nothing at 5 (jointId), which
// is why item mode never reads the bone block.
//
// The engine's own entity shadow pass is what makes this possible at all. EntityShapeRenderer's
// shadow branch sets exactly ONE uniform -- modelViewMatrix -- fills the Animation UBO and draws;
// everything else about the program is the caller's business. So binding this one instead of the
// engine's, with the light's face pushed onto the matrix stacks, sends the same skinned meshes into
// our cube.

layout(location = 0) in vec3 vertexPositionIn;
layout(location = 1) in vec2 uvIn;
layout(location = 2) in vec4 colorIn;
layout(location = 3) in int flags;
layout(location = 4) in float damageEffectIn;
layout(location = 5) in int jointId;

uniform mat4 projectionMatrix;
uniform mat4 modelViewMatrix;

// UBO:Animation,0,4800
layout (std140) uniform Animation
{
	mat4 values[MAXANIMATEDELEMENTS];	// MAXANIMATEDELEMENTS is defined during engine shader loading.
} ElementTransforms;

out vec2 uv;

// SheyderMod: 1 while an item is drawn -- a rigid mesh posed whole by modelViewMatrix (face view times
// the item's model matrix). A real branch, not a select, so the bone block is never read for a vertex
// whose jointId names nothing.
uniform int dl_itemMode;

void main(void)
{
	vec4 localPos = vec4(vertexPositionIn, 1.0);
	if (dl_itemMode == 0) localPos = ElementTransforms.values[jointId] * localPos;
	vec4 cameraPos = modelViewMatrix * localPos;
	uv = uvIn;
	gl_Position = projectionMatrix * cameraPos;
}
