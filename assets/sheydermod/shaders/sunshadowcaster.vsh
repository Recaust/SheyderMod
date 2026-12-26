// SheyderMod: shared vertex stage of the sun/moon shadow casters (included by chunksunshadow.vsh and
// chunksunshadowdepth.vsh, which differ only in whether they pass the texture coordinate on).
//
// Vendored from the engine's chunkshadowmap.vsh, because two of its details are not optional. The USESSBO
// branch reads the vertex data out of faceDataBuf by gl_VertexID -- drop it and the map comes out empty on
// every machine that uses SSBOs, with no error anywhere. And the vertex warping has to be applied exactly as
// the main pass applies it, or grass and leaves stand still here while they wave on screen and their shadows
// detach from them. Re-sync on game updates.
//
// The includer's file name must start with "chunk": only then does the engine raise #version 330 to 430 for
// the SSBO path (Shader.UsesSSBOs decides by file name).

 #if USESSBO > 0
// rgb = block light, a = sun light level
layout(location = 0) in vec4 rgbaLightIn;
 #else
layout(location = 0) in vec3 xyz;
layout(location = 1) in vec2 uvIn;
layout(location = 2) in vec4 rgbaLightIn;
layout(location = 3) in int renderFlagsIn;
 #endif

uniform vec3 origin;
uniform mat4 mvpMatrix;

// Depth (NDC) added to the faces turned TOWARD the light: half a block for the solid passes, 0 for the cutout
// passes (SunTerrainCaster.DrawSolid). A lit solid surface then lies deeper in the map than where it is, so it
// never shadows itself or the lit faces next to it, while every face turned away from the light -- the first
// occluder on any ray toward it -- stays exact.
uniform float ss_frontPush;

#ifdef SS_GLASS_ONLY
// The colored glass pass (chunksunshadowtint.vsh) draws only faces with a glass texture: the transparent pass also
// holds ice, webs, glowworms, clutter and plant parts. With the face data every vertex tests its face once -- the
// middle of the face's texture rectangle against the glass textures' atlas rectangles (GlassTextureRects) -- and moves a
// face without glass out of the view, so none of its fragments run. The classic vertex path has no face data and leaves
// the test to the fragments: ss_faceTested tells them which.
uniform int  ss_glassRectCount;
uniform vec4 ss_glassRects[SS_MAX_GLASS_RECTS];
flat out int ss_faceTested;
#endif

 #if USESSBO == 0
// The magnitude fields unpackNormal() reads: a vertex without any has no normal (unpackNormal would be NaN).
const int SS_NORMAL_MAG_BITS = (0x7 << 14) | (0x7 << 18) | (0x7 << 22);
 #endif

#ifdef SS_WITH_UV
uniform float subpixelPaddingX;
uniform float subpixelPaddingY;
out vec2 uv;
#endif

#include vertexflagbits.ash
#include vertexwarp.vsh

 #if USESSBO > 0
layout(binding = 3, std430) readonly buffer faceDataBuf { FaceData faces[]; };
 #endif

void main(void)
{
 #if USESSBO > 0
	FaceData vdata = faces[gl_VertexID / 4];
	int vIndex = gl_VertexID & 0x03;
	vec3 xyz = vdata.xyz + ((vIndex + 1) & 2) * vdata.xyzA + (vIndex & 2) * vdata.xyzB;
 #endif

	vec4 worldPos = vec4(xyz + origin, 1.0);
 #if USESSBO > 0
	worldPos = applyVertexWarping(vdata.flags[vIndex], worldPos);
 #else
	worldPos = applyVertexWarping(renderFlagsIn, worldPos);
 #endif
	worldPos = applyGlobalWarping(worldPos);

	gl_Position = mvpMatrix * worldPos;

	if (ss_frontPush > 0.0)
	{
		// The side the face shows: from its edges, as the quad index buffer winds it (0,1,2 / 0,2,3: the
		// counter-clockwise side is cross(xyzA, xyzB), the side the camera's back-face culling keeps); without
		// the face data, the packed normal.
 #if USESSBO > 0
		vec3 faceDir = cross(vdata.xyzA, vdata.xyzB);
 #else
		vec3 faceDir = (renderFlagsIn & SS_NORMAL_MAG_BITS) != 0 ? unpackNormal(renderFlagsIn) : vec3(0.0);
 #endif
		// Toward the light = the map's depth falls along it (its z row).
		if (dot(vec3(mvpMatrix[0][2], mvpMatrix[1][2], mvpMatrix[2][2]), faceDir) < 0.0)
			gl_Position.z += ss_frontPush * gl_Position.w;
	}

#ifdef SS_WITH_UV
 #if USESSBO > 0
	uv = UnpackUv(vdata, vIndex, subpixelPaddingX, subpixelPaddingY);
 #else
	uv = uvIn;
 #endif
#endif

#ifdef SS_GLASS_ONLY
 #if USESSBO > 0
	// Corners 0 and 2 are opposite (UnpackUv): their middle lies inside the face's texture.
	vec2 faceUv = 0.5 * (UnpackUv(vdata, 0, 0.0, 0.0) + UnpackUv(vdata, 2, 0.0, 0.0));
	bool glass = false;
	for (int i = 0; i < ss_glassRectCount; i++)
	{
		vec4 r = ss_glassRects[i];
		if (all(greaterThanEqual(faceUv, r.xy)) && all(lessThan(faceUv, r.zw))) { glass = true; break; }
	}
	// Outside the view in x/y: clipped whole (the pass draws with depth clamp, so a z outside would not be).
	if (!glass) gl_Position = vec4(2.0, 2.0, 0.0, 1.0);
	ss_faceTested = 1;
 #else
	ss_faceTested = 0;
 #endif
#endif
}
