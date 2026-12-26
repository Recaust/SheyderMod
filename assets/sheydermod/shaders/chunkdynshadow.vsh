#version 330 core
// code will change the version to 430 if USESSBO > 0
#extension GL_ARB_explicit_attrib_location: enable

// SheyderMod: terrain caster pass for the dynamic shadow cubes (carried and placed lights).
//
// THE FILENAME IS LOAD-BEARING. It has to start with "chunk". The engine only rewrites
// "#version 330" to "#version 430" when Shader.UsesSSBOs() says so, and that method decides by
// FILENAME: `Filename.StartsWith("chunk") || Filename.Equals("decals.vsh")`. The USESSBO define, on
// the other hand, is injected from the platform flag for every shader alike. Name this file anything
// else and the two disagree: the SSBO branch below is compiled in while the version stays at 330,
// where `buffer` is not a keyword, and the whole shader dies on a syntax error that points at a line
// nobody wrote. Renaming it is not cosmetic.
//
// Vendored from the engine's chunkshadowmap.vsh, because two of its details are not optional.
// The USESSBO branch reads the vertex data out of faceDataBuf by gl_VertexID -- drop it and the
// shadow map comes out EMPTY on every machine that uses SSBOs, with no error anywhere. And the
// vertex warping has to be applied exactly as the main pass applies it, or grass and leaves stand
// still here while they wave on screen, and their shadows detach from them. Re-sync on updates.
//
// The world frame stays camera-relative, because the pool sets `origin` to poolOrigin minus whatever
// reference position the draw passed -- and it has to, since vertexwarp.vsh reconstructs absolute world
// coordinates for its noise as worldPos + playerpos. The additions (marked) are what the fragment's
// own-block test and wind split need; the depth the cube stores is the plain rasterised one.

 #if USESSBO > 0
// rgb = block light, a=sun light level
layout(location = 0) in vec4 rgbaLightIn;
 #else
layout(location = 0) in vec3 xyz;
layout(location = 1) in vec2 uvIn;
layout(location = 2) in vec4 rgbaLightIn;
layout(location = 3) in int renderFlagsIn;
 #endif

uniform vec3 origin;
uniform mat4 mvpMatrix;
uniform float subpixelPaddingX;
uniform float subpixelPaddingY;

// SheyderMod: this pool's origin relative to the LIGHT (a placed light: its block centre), set per pool
// beside `origin` while a placed light's cube is drawn. Pool origin and block centre are whole blocks and
// a half, so xyz + this is the vertex's offset from the light without the rounding the camera-relative
// pair carries -- the fragment's own-block test compares it against the cell boundary at 0.5.
uniform vec3 dl_poolToLight;

// SheyderMod: 1 = sway foliage with the wind (a FLUID cube: near the player or looked at, redrawn on the wind
// cadence), 0 = freeze it upright (a FROZEN cube). A frozen cube is cached, so a swaying phase would only jump
// on every world-change redraw -- upright it cannot judder, and the factor pass fakes its sway. Solid geometry
// is unaffected either way: applyVertexWarping only moves what carries a wind flag.
uniform float dl_windEnabled;

out vec2 uv;

// SheyderMod: the vertex's offset from the light from exact coordinates, BEFORE any warping -- the
// own-block test asks where the mesher put the geometry, not where the wind bent it.
out vec3 dl_cellRel;

// SheyderMod: 1 = this vertex carries a wind mode (grass, leaves), 0 = it does not (solid blocks that
// merely render in a no-cull pass -- roofs, doors, fences). The fragment uses it to split a foliage pass
// into the wind geometry (the faked/fluid grass store) and the non-wind geometry (the static solid store).
// Flat: it is a per-vertex flag, constant across a face, never interpolated.
flat out float dl_hasWind;

#include vertexflagbits.ash
#include vertexwarp.vsh

 #if USESSBO > 0
layout(binding = 3, std430) readonly buffer faceDataBuf  { FaceData faces[]; };
 #endif


void main(void)
{
 #if USESSBO > 0
	FaceData vdata = faces[gl_VertexID / 4];
	int vIndex = gl_VertexID & 0x03;
	vec3 xyz = vdata.xyz + ((vIndex + 1) & 2) * vdata.xyzA + (vIndex & 2) * vdata.xyzB;
 #endif

	vec4 worldPos = vec4(xyz + origin, 1.0);
	dl_cellRel = xyz + dl_poolToLight;
	// SheyderMod: the wind sway is gated -- on for a fluid cube so grass matches the live wave, off for
	// a frozen far cube so its cached phase cannot jump. Global warping (world curvature) always applies
	// so the geometry sits where it belongs.
	if (dl_windEnabled > 0.5) {
 #if USESSBO > 0
		worldPos = applyVertexWarping(vdata.flags[vIndex], worldPos);
 #else
		worldPos = applyVertexWarping(renderFlagsIn, worldPos);
 #endif
	}
	worldPos = applyGlobalWarping(worldPos);

	gl_Position = mvpMatrix * worldPos;

 #if USESSBO > 0
	uv = UnpackUv(vdata, vIndex, subpixelPaddingX, subpixelPaddingY);
	// PER-QUAD, not per-vertex: OR the whole quad's four flags. A grass blade anchors its BASE vertices
	// with windMode 0 (so vertexwarp leaves them still) while its higher vertices sway -- so every grass
	// quad has at least one wind vertex and the whole quad counts as wind, never split at the base. A
	// roof/door/fence quad has windMode 0 on ALL four, so it alone counts as non-wind and goes to the
	// static solid store. This is what a per-vertex test could not tell apart (a grass base looks like a
	// roof), and it is only possible here because the SSBO path carries all four flags in the FaceData.
	int dl_quadFlags = vdata.flags[0] | vdata.flags[1] | vdata.flags[2] | vdata.flags[3];
	dl_hasWind = ((dl_quadFlags & WindModeBitMask) != 0) ? 1.0 : 0.0;
 #else
	uv = uvIn;
	// Non-SSBO fallback: only this vertex's flags are available, so grass anchored bases (windMode 0)
	// cannot be told from solids -- but this path is not the one in use on the SSBO platforms here.
	dl_hasWind = ((renderFlagsIn & WindModeBitMask) != 0) ? 1.0 : 0.0;
 #endif
}
