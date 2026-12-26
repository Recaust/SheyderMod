// SheyderMod: dynamic shadow cubes - application (fragment include).
//
// Every light owns six faces holding the depth of the nearest surface in that direction, as each face's
// own projection wrote it. Comparing is the whole of the visibility test: take the four texels around
// this pixel's direction, rebuild the receiving surface's depth at each of their centres in that
// projection, and blend the four pass/fails bilinearly (PCF) -- is the surface further away than what the
// light could reach there?
//
// THE PART THAT IS EASY TO GET WRONG. The pixel already contains these lights -- the engine folded
// them in per vertex (getPointLightRgbv inside applyLight) long before this pass ran. So nothing is
// added here, only taken away: the share of the pixel's brightness that came from a light the faces
// say is blocked. That makes the whole effect one multiply, and gives it its safety property -- the
// worst possible failure is a patch too dark or too bright, never a black or blown-out frame.
//
// How much to take away is the only real question, and with more than one light it is the question
// that decides whether this reads as shadow at all. applyLight does not ADD its terms, it normalises
// the mix to max(bGlow, bPoint, bSun, bBlock), and bPoint is itself the MAX over the point lights,
// not their sum. So the amount of brightness a set of shadows removes is
//
//     max(strength) - max(strength * visibility)
//
// which is zero exactly when the brightest light reaching the pixel is unblocked -- a torch stepping
// behind a pillar changes nothing while a second torch still lights the spot, and everything when it
// was the only one. No daylight test and no light-counting fall out of it either: where the sun or
// the block light is the maximum, the difference above is smaller than the mix and barely registers.
//
// TWO HALVES, split by DL_COMPUTE. The COMPUTE half (the cube/cluster samplers, the light arrays and
// the sampling loop) is the expensive part; only the half-res factor pass compiles it, and it does so
// by #defining DL_COMPUTE before including this file. The APPLY half (dl_applyFactor) plus the three
// shared scalars are compiled everywhere. The deferred relight includes this file WITHOUT DL_COMPUTE,
// so it never declares the cube/cluster samplers it does not use -- nothing to bind, nothing to leave
// dangling on unit 0. See DynamicShadowRenderer.PushRelightUniforms (relight) vs PushFactorUniforms
// (factor pass).

// Shared by both halves. dl_count / dl_extra are read by the compute loop AND by the relight's
// forward-pixel path; dl_debug by dl_applyFactor. Declared here, outside DL_COMPUTE, so both programs
// get them. dl_count == 0 is the whole safety story: the loop never runs and the apply is inert.
uniform int   dl_count;
uniform float dl_extra;     // the engine's near-source boost, 1 - sunlightIntensity
uniform float dl_debug;     // 1 = paint the shadow mask instead of shading with it


#ifdef DL_COMPUTE
// ===================================================================================================
// COMPUTE HALF -- compiled only by the half-res factor pass (deferredlightshadow.fsh). Everything the
// cube sampling needs: the face arrays, the packed light table, the froxel grid, and the loop.
// ===================================================================================================

// The engine discovers uniforms by regex over the raw shader source, and its type list knows
// sampler2D but not sampler2DArray -- handed the longer name it matches the prefix and registers a
// phantom sampler called "Array", which burns a texture unit and leaves the real one unmapped.
// Behind a macro the line matches nothing, and C# seeds the location and picks the unit itself
// (see LightTable.BindSampler). The arrays are depth textures read RAW (no compare mode, see
// CubeTextures.CreateArray): the compare happens here, one reference per texel.
#define DL_FACE_SAMPLER sampler2DArray
// RESOLUTION TIERS: three cube arrays, near (full resolution), mid (half) and far (a quarter). A light's
// tier rides in its flags (DL_FLAG_TIER_MASK) and the loop picks the sampler from it. The face
// coordinate is normalised, so one coordinate addresses any array
// whatever its resolution -- only the sampler and the texel scale differ.
uniform DL_FACE_SAMPLER dl_faces0;
uniform DL_FACE_SAMPLER dl_faces1;
uniform DL_FACE_SAMPLER dl_faces2;

// Entities (creatures, items) cast into a THIRD store six layers past the foliage one, in these same arrays
// -- not a fourth sampler, which would gamble on the texture-unit budget. A light gates it with its entity
// flag (DL_FLAG_ENTITIES), so the overwhelming majority of lights, which have none, never take the extra
// fetch. See EntityCaster.cs and DL_ENTITY_LAYER_OFFSET.

/// THE LIGHT TABLE -- a buffer texture, two RGBA32F texels per light, nearest to the player first. Not
/// uniform arrays: their length is a compile-time constant that counts against the fragment-uniform budget
/// of every program including this file (the engine's chunktransparent among them), which held the table to
/// 128 lights. Fetched, it is as long as LightTable.MaxPacked makes it. Behind a macro for the engine's
/// uniform regex, like the samplers below.
///
///   texel 2i   xyz = the light in the chunk render frame (the same frame worldPos is in): the position the
///                    faces were RENDERED from, which for a light whose cube is a few frames old is a fraction
///                    of a block behind where it is now -- deliberately so: a shadow read against any other
///                    point is the shadow of a light that was never there.
///              w   = the reach SQUARED.
///   texel 2i+1 x   = reach in blocks (the falloff's range AND the far plane the faces were projected with),
///              y   = the engine's own "bright" term (the mean of normalize(colour)), NEGATED when the light
///                    is a placed BLOCK rather than one of the engine's dynamic point lights -- which also says
///                    which near plane its faces were projected with (dl_nearPlaced / dl_nearCarried),
///              z   = the first layer of its cube in its tier's array (an exact integer),
///              w   = its flags (an exact small integer, the DL_FLAG_* bits below).
///   texel dl_fadeBase + i -- read only for a light flagged DL_FLAG_FADE, the cube a tier change is cross-fading
///                    out of: x = its first layer, y = its flags (tier and DL_FLAG_FOLIAGE), z = the weight of the
///                    NEW cube in [0,1). It was rendered from the same point with the same reach, so texels 2i and
///                    2i+1 address it too. A region of its own behind the table, so no other light pays for it.
///
/// The in-range test reads only the first texel, and the squared reach makes it a dot product against a
/// compare. Almost every light is out of range of almost every pixel, so that test is the one piece of this
/// file that really does run count-times per pixel -- one fetch, no square root, for every light it rejects.
#define DL_LIGHT_SAMPLER samplerBuffer
uniform DL_LIGHT_SAMPLER dl_lightData;
uniform int dl_fadeBase;   // first texel of the cross-fade region (LightTable.FadeTexelBase)

/// A sphere containing every light's reach: xyz = centre in the chunk render frame, w = radius
/// SQUARED. One rejection for the whole set, so a pixel with no light anywhere near it pays four
/// instructions instead of count times four. This is what keeps a big MaxLights from costing
/// anything across the parts of the frame that are nowhere near a torch.
uniform vec4 dl_bounds;

uniform float dl_strength;

/// The same, for light-emitting BLOCKS, and it wants to be lower.
///
/// A carried light's share of a pixel is a number the engine itself computed, so removing it is
/// exact. A placed lantern's share was flood-filled into the chunk mesh before any shader ran, and
/// all this file has is an analytic falloff standing in for it. The two agree in open space next to
/// the lantern -- which is where its shadows are -- and part company where the light only arrived
/// after bending round something, because there the baked value is already small while the estimate
/// is still large. Taking the estimate's word for it there would drive an already dim spot to black.
/// Applying a lower strength BEFORE the removal is clamped is what keeps that in hand.
uniform float dl_strengthPlaced;

/// Size of one face texel in the face coordinate's units (2 / face resolution), PER TIER: how far the
/// receiving surface runs on from one texel centre to the next, and where those centres are -- the far
/// tier's texels are bigger. The loop picks the one matching each light's tier.
uniform float dl_texelScale0;
uniform float dl_texelScale1;
uniform float dl_texelScale2;

/// The near planes the faces were projected with (CubeGeometry.NearPlaneFor): a placed light's, which
/// stays under half a block, and a carried light's. With the reach (the far plane), all the lookup needs
/// to rebuild the depth a face stores.
uniform float dl_nearPlaced;
uniform float dl_nearCarried;

/// 1 = grass/leaves cast (the second six layers are sampled and min'd in), 0 = the foliage store is
/// ignored entirely, so no grass shadow and no per-tap foliage sample. Matches DynamicShadowsConfig.
uniform float dl_foliageShadows;

// FAKED GRASS WIND (frozen lamps only). A FROZEN lamp's foliage was rendered upright; for those lamps
// (DL_FLAG_FAKE_SWAY) this pass shifts the foliage SAMPLE by the vegetation shader's own wind, so
// their grass shadow sways without a re-render. FLUID lamps carry their real bend in the cube and are not
// shifted. These mirror the engine's vertexwarp uniforms so the ported formula matches phase and noise.
uniform float dl_windWaveCounter;
uniform float dl_windWaveCounterHF;
uniform float dl_windSpeed;
uniform float dl_windIntensity;
uniform vec3  dl_windRef;   // playerReferencePos: turns wpos into the absolute coords the wind noise uses

// SheyderMod: froxel clustering -- a world-space light grid. A cubic grid anchored on
// the player divides the lit region into cells, and each cell owns a COMPACT LIST of the packed lights
// whose reach touches it: dl_cellIndex holds that list's (offset, count) into the flat dl_lightList, and
// the loop below walks exactly those `count` lights -- no per-light bit test over the whole set. So the
// per-pixel cost follows the lights actually reaching the cell, not the length of the packed list -- the
// difference between a torch-lit corner and a hundred-lantern town, with no wasted iterations. Screen-
// adjacent pixels share a cell, so the loop bound stays warp-coherent. See LightClusters.cs.
//
// Both samplers are declared behind a macro because the engine's uniform regex does not know usampler3D /
// usamplerBuffer (as with the face arrays); C# seeds their locations and units (LightClusters.Push).
// dl_gridDim = 0 means no grid was built this frame, and every light is evaluated -- the safe fallback
// that guarantees the grid can only ever make the pass FASTER, never drop a shadow.
//
// TWO GRIDS. The near one is tightened to the lights around the player; lights reaching past it (a cull
// radius of a few hundred blocks) also sit in a coarse FAR grid around it, whose cells are stored right
// above the near grid's in the same 3D texture (z offset = dl_gridDim). A pixel outside the near grid tries
// the far one; outside both it walks every light. dl_farGridDim = 0: every light fits the near grid.
#define DL_CELL_SAMPLER usampler3D
#define DL_LIST_SAMPLER usamplerBuffer
uniform DL_CELL_SAMPLER dl_cellIndex;   // per cell: r = first index into dl_lightList, g = light count
uniform DL_LIST_SAMPLER dl_lightList;   // flat packed-light indices, cell by cell (offset/count from above)
uniform vec3  dl_gridOrigin;    // low corner of the near grid, in the chunk render frame (same as wpos)
uniform float dl_invCellSize;   // 1 / near cell edge length in blocks
uniform int   dl_gridDim;       // near cells per axis, or 0 for "no grid -- evaluate every light"
uniform vec3  dl_farGridOrigin;  // low corner of the far grid, same frame
uniform float dl_farInvCellSize; // 1 / far cell edge length in blocks
uniform int   dl_farGridDim;     // far cells per axis, or 0 for "no far grid"

/// The per-light flag bits (light table, texel 2i+1 .w). Must match the Flag* constants in LightTable.cs.
/// A near or mid light owns twelve layers -- six solid, then six foliage (the static/dynamic split) -- or
/// eighteen with the entity store; a far light six, the solid store alone (its foliage and entity flags are
/// always off, so the loop never looks past them).
///   bits 0-1  the tier: which array to sample, and its texel size.
///   FOLIAGE   the foliage store holds something; off when it reads the far plane on every face (no two-sided
///             geometry in reach, or none of it wind geometry) -- its tap could only ever pass.
///   FAKE_SWAY a FROZEN lamp: the factor pass fakes its grass-wind sway by shifting the sample. A fluid lamp's
///             grass is truly bent in the cube.
///   ENTITIES  creatures or items stand near this light: take the entity store.
///   FADE      the light just changed tier: its old cube (texel dl_fadeBase + i) still blends out while the new
///             one blends in.
///   OWN       the own player's carried light: never shadows a pixel of the player's own body (dl_selfPixel).
#define DL_FLAG_TIER_MASK 3
#define DL_FLAG_FOLIAGE   4
#define DL_FLAG_FAKE_SWAY 8
#define DL_FLAG_ENTITIES  16
#define DL_FLAG_FADE      32
#define DL_FLAG_OWN       64

/// The pixel belongs to the own player's body (or first-person hands and held item). Set by the factor pass
/// (deferredlightshadow.fsh, from the G-buffer normal's .w marker) before dl_computeBlocked; false for every other
/// caller. There the light flagged DL_FLAG_OWN counts as fully visible: the player casts no shadow from their own
/// lantern onto themselves.
bool dl_selfPixel = false;

/// Squared distance from the own carried light inside which nothing takes its shadow: the lantern held in third
/// person hangs round the light but is drawn by the item shader, which carries no entity id to mark it by. Only
/// something nearer still could shadow such a point -- the hand and the lantern themselves -- so this costs no real
/// shadow, and the distance is one the loop has already worked out.
const float DL_OWN_NEAR2 = 0.25;

/// Foliage layers sit six past the solid ones for the same light, so a face's foliage store is its solid
/// layer plus this. Matches the face count (CubeTextures.AttachAndClearFoliage).
#define DL_FOLIAGE_LAYER_OFFSET 6.0

/// Entity (creature, item) layers sit twelve past the solid ones -- the third six-layer store. Sampled only
/// for a light flagged DL_FLAG_ENTITIES, so a light with none never touches them. The store exists only in
/// near/mid slots while entity casting is on, which is exactly when that flag is ever set, so the two can
/// never disagree. Matches 2 * the face count in CubeTextures.
#define DL_ENTITY_LAYER_OFFSET 12.0

/// Representative grass bend height for the faked wind: vertexwarp scales the bend by each vertex's height
/// within its block, which the relight cannot know, so it stands in with one average value. Bigger = the
/// faked shadow sways wider. Tuned to a mid grass blade.
#define DL_GRASS_BEND 0.4

/// THE LOOKUP OFFSETS. NOT settings. The faces store the NEAR side of everything (the caster culls back
/// faces), so a lit surface is compared against its own depth -- and the per-texel receiver-plane
/// reference (dl_accumulate) already makes that comparison exact across a flat surface. These only cover
/// what is left: the rounding of a 16-bit depth and float error. Small on purpose: a shadow starts where its
/// caster touches the ground, and every bit of offset is a gap there.
const float DL_TOWARD_LIGHT = 0.01;            // blocks, back along the ray toward the light
const float DL_ALONG_NORMAL = 0.003;           // blocks, off the surface along its normal
const float DL_DEPTH_EPS    = 2.0 / 65535.0;   // two steps of the 16-bit depth

/// Light arriving this flat (N.L) at a surface with a normal: up to MIN it counts as blocked -- the surface
/// faces away, or lies in the light's own plane, where the receiver plane has no usable slope -- and up to
/// MAX it fades in. A lit flat surface is lit by next to nothing there anyway.
const float DL_GRAZE_MIN = 0.001;
const float DL_GRAZE_MAX = 0.01;

/// How much nearer a foliage caster has to be before it shadows foliage, in blocks. Sized to clear a
/// blade's own plane and nothing more: a neighbouring tuft stands a full block away and still casts.
const float DL_FOLIAGE_SEPARATION = 0.25;

#ifdef DL_LAMP_SPEC
// LAMP SPECULAR (factor pass only, which #defines DL_LAMP_SPEC). The loop already knows, per light, the
// direction to it, how much it gives this pixel and whether it is blocked -- exactly what a lamp highlight
// needs. So it also keeps the strongest VISIBLE lamp glint (Blinn-Phong, the sun specular's exponent), and
// the relight adds it where the specular map says the surface is shiny: a highlight from the lamp, gone
// wherever the cube says the lamp is blocked. The caller sets dl_specView (unit vector to the eye) and reads
// dl_specLamp back -- RELATIVE to the strongest light arriving here (see the tail of dl_accumulate): the
// highlight's shape and each lamp's weight, while its brightness comes from the G-buffer in the relight.
uniform float dl_lampSpecular;   // > 0 = compute the glint; 0 skips the maths (lamp specular off)
vec3  dl_specView = vec3(0.0);
float dl_specLamp = 0.0;

/// One lamp's glint at this pixel, kept if it is the strongest so far. sLit: the light that actually ARRIVES
/// (s * vis -- bounced light makes no highlight); L: light -> pixel; N: the world normal (callers pass one only).
void dl_keepLampGlint(vec3 N, vec3 L, float sLit)
{
	if (dl_lampSpecular <= 0.0 || sLit <= 0.0) return;
	vec3  toLamp = -L;
	float sNdl   = dot(N, toLamp);
	if (sNdl <= 0.0) return;
	float ndh = max(dot(N, normalize(toLamp + dl_specView)), 0.0);
	float e = ndh * ndh;   // ^64 by repeated squaring, as the sun specular
	e *= e; e *= e; e *= e; e *= e; e *= e;
	dl_specLamp = max(dl_specLamp, sLit * e * smoothstep(0.0, 0.15, sNdl));
}
#endif


#include noise3d.ash

/// The vegetation shader's horizontal wind displacement (vertexwarp.vsh, normal-grass mode), ported for a
/// world position. Same bend + wiggle, driven by the same counters and the same gnoise, so a frozen
/// upright foliage shadow shifted by this sways in step with the lit grass. The per-blade height is a
/// single representative value (the relight cannot know each caster's height), so amplitude is uniform
/// while phase, direction and spatial noise all match. Evaluated once per shaded pixel, not per tap.
vec3 dl_grassSway(vec3 wpos)
{
	float x = wpos.x + dl_windRef.x;
	float y = wpos.y + dl_windRef.y;
	float z = wpos.z + dl_windRef.z;

	float strength = 0.005 + 0.015 * dl_windSpeed;
	float bend = dl_windSpeed * DL_GRASS_BEND * dl_windIntensity;
	if (bend != 0.0)
	{
		float bendNoise = dl_windSpeed * 0.2
		                + 1.4 * gnoise(vec3(x * 0.1, z * 0.1, mod(dl_windWaveCounter, 1024.0) * 0.25));
		bend = min(4.0, bend * (0.8 + bendNoise));
	}

	float xh = x + dl_windWaveCounterHF * 1.2;
	float yh = y + dl_windWaveCounterHF * 1.2;
	float zh = z + dl_windWaveCounterHF * 1.2;

	vec3 o;
	o.x = bend + strength * (2.0 * sin(xh * 0.5) + sin(xh + yh) + sin(0.5 + 4.0*xh + 2.0*yh) + sin(1.0 + 6.0*xh + 3.0*yh) / 3.0);
	// The blade tips over as it bends, so the tip drops -- vertexwarp's -bend*vbendMul plus its y wiggle.
	// This vertical part is what, projected through an angled light, tilts the shadow's motion to the lamp.
	o.y = -bend * 0.26 + strength * (sin(5.0*yh)/15.0 + cos(10.0*xh)/10.0 + sin(3.0*zh)/2.0 + cos(xh*2.0)/2.2);
	o.z = strength * (2.0 * sin(zh * 0.25) + sin(zh + 3.0*yh) + sin(0.5 + 4.0*zh + 2.0*yh) + sin(1.0 + 6.0*zh + yh) / 3.0);
	return o;
}

/// A direction from a light -> the face it lands on and the coordinate inside it: xy = the face coordinate,
/// z = the face index (0..5; the caller adds the store's first layer). `den` is the distance along the face's
/// axis -- what that face's projection divides by, so its stored depth follows from it -- and `nSt` the vector
/// `n` (the receiver plane's normal) along the face's two screen axes, signed like the coordinate: how the
/// plane's depth runs across the face (see the receiver plane in dl_accumulate).
///
/// Derived, not guessed. Each face was rasterised through a 90-degree LookAt down a world axis, so
/// its basis vectors are signed unit axes: the view transform collapses to picking two components
/// for the screen axes and one for the depth axis, and the perspective divide (focal length 1 at 90
/// degrees) collapses to dividing by the latter. The axes below are exactly the ones Mat4d.LookAt
/// builds from CubeGeometry's Dir/Up tables -- they are the same OpenGL cube-map orientation, and if
/// those tables ever change this has to change with them.
vec3 dl_faceCoord(vec3 d, vec3 n, out float den, out vec2 nSt)
{
	vec3 a = abs(d);
	// Initialised even though every branch below assigns them: a driver that cannot prove that is
	// entitled to reject the function, and this file has to compile on all of them.
	float face = 0.0;
	vec2 st = vec2(0.0);
	den = 1.0;
	nSt = vec2(0.0);

	if (a.x >= a.y && a.x >= a.z) {
		den = a.x;
		if (d.x > 0.0) { face = 0.0; st = vec2(-d.z, -d.y); nSt = vec2(-n.z, -n.y); }
		else           { face = 1.0; st = vec2( d.z, -d.y); nSt = vec2( n.z, -n.y); }
	} else if (a.y >= a.z) {
		den = a.y;
		if (d.y > 0.0) { face = 2.0; st = vec2( d.x,  d.z); nSt = vec2( n.x,  n.z); }
		else           { face = 3.0; st = vec2( d.x, -d.z); nSt = vec2( n.x, -n.z); }
	} else {
		den = a.z;
		if (d.z > 0.0) { face = 4.0; st = vec2( d.x, -d.y); nSt = vec2( n.x, -n.y); }
		else           { face = 5.0; st = vec2(-d.x, -d.y); nSt = vec2(-n.x, -n.y); }
	}

	return vec3(clamp(st / max(den, 1e-6) * 0.5 + 0.5, 0.0, 1.0), face);
}

/// Size of one face texel in a tier's array, in face-coordinate units (dl_texelScale0..2).
float dl_texelScale(int tier)
{
	return tier == 0 ? dl_texelScale0 : (tier == 1 ? dl_texelScale1 : dl_texelScale2);
}

/// THE FOUR TEXELS a bilinear tap at coord.xy would blend, on layer coord.z, as raw stored depths -- in
/// textureGather's order: (i0,j1), (i1,j1), (i1,j0), (i0,j0). One fetch where the gather exists (GLSL 4.00 or
/// GL_ARB_texture_gather, enabled at the top of the shaders that include this file), four texelFetch where it
/// does not -- the same texels, clamped at the face's edges like the gather. The tier is the same for every tap
/// of a light, so the branch is coherent across the pixels shading it.
#if __VERSION__ >= 400 || defined(GL_ARB_texture_gather)
vec4 dl_gatherTier(int tier, vec3 coord)
{
	if (tier == 0) return textureGather(dl_faces0, coord);
	if (tier == 1) return textureGather(dl_faces1, coord);
	return textureGather(dl_faces2, coord);
}
#else
vec4 dl_gather4(DL_FACE_SAMPLER s, vec3 coord)
{
	int   size = textureSize(s, 0).x;
	ivec2 i0   = ivec2(floor(coord.xy * float(size) - 0.5));
	ivec2 lo   = clamp(i0, ivec2(0), ivec2(size - 1));
	ivec2 hi   = clamp(i0 + 1, ivec2(0), ivec2(size - 1));
	int   l    = int(coord.z + 0.5);
	return vec4(texelFetch(s, ivec3(lo.x, hi.y, l), 0).r, texelFetch(s, ivec3(hi.x, hi.y, l), 0).r,
	            texelFetch(s, ivec3(hi.x, lo.y, l), 0).r, texelFetch(s, ivec3(lo.x, lo.y, l), 0).r);
}
vec4 dl_gatherTier(int tier, vec3 coord)
{
	if (tier == 0) return dl_gather4(dl_faces0, coord);
	if (tier == 1) return dl_gather4(dl_faces1, coord);
	return dl_gather4(dl_faces2, coord);
}
#endif

/// THE RECEIVER PLANE AT EACH OF THOSE FOUR TEXEL CENTRES, as 1/w (w = the distance along the face's axis), in
/// the gather's order; `f` gets the bilinear weights. `invW` is the looked-up point's own, `g` how much the plane's
/// 1/w changes per texel along the face's two axes. A face rasterises each texel at its centre, so what a texel
/// holds for a lit surface is exactly that surface's depth at its centre -- and the plane's 1/w is affine in the
/// face coordinate, so these are exact too: each texel is compared against the reference that is right for IT,
/// with no slack. Texels past the face's edge are the clamped edge texel (as the gather returns them), so their
/// centre is the clamped one too.
vec4 dl_footprintInvW(vec2 uv, float size, float invW, vec2 g, out vec2 f)
{
	vec2 x  = uv * size - 0.5;
	vec2 i0 = floor(x);
	f = x - i0;
	// The texel centres in texels from the point, per axis, times the plane's run along that axis: the four
	// corners are then sums of one column term and one row term (per axis first: fewer values live at once).
	vec2 lo = (clamp(i0,       vec2(0.0), vec2(size - 1.0)) - x) * g;
	vec2 hi = (clamp(i0 + 1.0, vec2(0.0), vec2(size - 1.0)) - x) * g;
	return invW + vec4(lo.x + hi.y, hi.x + hi.y, hi.x + lo.y, lo.x + lo.y);
}

/// One PCF tap: the four texels' stored depths against their own references (gather order), each a pass or a
/// fail, blended bilinearly -- 1 = lit, 0 = blocked, in between along an edge that falls between texel centres.
float dl_compare4(int tier, vec3 coord, vec4 ref, vec2 f)
{
	vec4 lit = step(ref, dl_gatherTier(tier, coord));   // lit where the receiver is not past what is stored
	return mix(mix(lit.w, lit.z, f.x), mix(lit.x, lit.y, f.x), f.y);
}

/// Accumulates the engine's point-light brightness (bPoint) and the same after occlusion (bPointVis) for
/// this pixel -- the whole of the cube sampling, the expensive half. Depends only on geometry and the
/// light cubes, so it runs once at reduced resolution (dl_computeBlocked below).
///   wpos    -- the pixel in the chunk render frame (the frame the light positions are in).
///   N       -- world normal, or vec3(0) for geometry that carries none. The receiver plane: it has to be
///              the surface's own (the factor pass reads one exact G-buffer texel, never a blend).
///   foliage -- the G-buffer's wind flag (gnormal.w): grass/leaf/plant. Takes the light-facing plane and
///              raises how much nearer another piece of foliage must be before it shadows this one
///              (self-shadow guard).
///   withEntities -- whether the entity store may shadow this pixel. False for the first-person hands
///              and held item: the store holds the player's own third-person body, wrapped round the very
///              spot the hands are drawn at, so it would shadow them from every lamp it stands between.
void dl_accumulate(vec3 wpos, vec3 N, float foliage, bool withEntities, out float bPoint, out float bPointVis)
{
	bPoint = 0.0;
	bPointVis = 0.0;

	if (dl_count <= 0) return;

	// One test for the whole light set. Most of a lit frame is terrain that no torch comes near, and
	// that terrain should not be paying per light to find that out.
	vec3 toBounds = wpos - dl_bounds.xyz;
	if (dot(toBounds, toBounds) >= dl_bounds.w) return;

	bool hasN = dot(N, N) > 0.5;

	// Faked grass wind: the vegetation's 3D wind displacement at this pixel. It is projected per light below
	// (perpendicular to that light's ray) into the actual shadow shift -- so a single wind field lands
	// correctly for every lamp angle. Evaluated at most once per pixel, by the first light that fakes its
	// sway AND has foliage to sway: a pixel lit only by grass-free lamps never pays for the noise.
	vec3 dl_windSway3 = vec3(0.0);
	bool dl_swayReady = false;

	// bPoint / bPointVis are out-params, already zeroed at entry. Both are maxima rather than sums
	// because pointColSum.w is (see getPointLightRgbv).

	// Froxel clustering: find this pixel's cell once and read its compact light list -- (offset, count)
	// into dl_lightList. The loop below then walks ONLY that cell's lights, so the per-pixel cost follows
	// the local light density instead of the packed count, with no per-light bit test. Outside the grid
	// (only ever beyond the furthest light's reach) it falls back to the whole packed set, so a shadow can
	// never be dropped -- the grid only saves work, never changes the result.
	int  dl_listBase = 0;
	int  dl_iter     = dl_count;   // fallback: the whole packed set
	bool dl_useList  = false;
	if (dl_gridDim > 0)
	{
		ivec3 dl_cell = ivec3(floor((wpos - dl_gridOrigin) * dl_invCellSize));
		if (all(greaterThanEqual(dl_cell, ivec3(0))) && all(lessThan(dl_cell, ivec3(dl_gridDim))))
		{
			uvec2 dl_slice = texelFetch(dl_cellIndex, dl_cell, 0).rg;
			dl_listBase = int(dl_slice.x);
			dl_iter     = int(dl_slice.y);
			dl_useList  = true;
		}
		else if (dl_farGridDim > 0)
		{
			// Past the near grid: the coarse far grid, whose cells sit dl_gridDim layers above the near ones.
			ivec3 dl_far = ivec3(floor((wpos - dl_farGridOrigin) * dl_farInvCellSize));
			if (all(greaterThanEqual(dl_far, ivec3(0))) && all(lessThan(dl_far, ivec3(dl_farGridDim))))
			{
				uvec2 dl_slice = texelFetch(dl_cellIndex, dl_far + ivec3(0, 0, dl_gridDim), 0).rg;
				dl_listBase = int(dl_slice.x);
				dl_iter     = int(dl_slice.y);
				dl_useList  = true;
			}
		}
	}

	for (int k = 0; k < dl_iter; k++)
	{
		// The list preserves packed (nearest-first) order within a cell, so the brightness early-out below
		// still bites. Outside the grids, k IS the packed index.
		int   i       = dl_useList ? int(texelFetch(dl_lightList, dl_listBase + k).r) : k;
		vec4  lp      = texelFetch(dl_lightData, 2 * i);   // position, reach squared
		vec3  toLight = wpos - lp.xyz;
		float d2      = dot(toLight, toLight);
		// Squared throughout, so the rejected majority never pays for a square root -- or a second fetch.
		if (d2 >= lp.w || d2 < 1e-8) continue;
		vec4  par     = texelFetch(dl_lightData, 2 * i + 1);   // reach, signed brightness, first layer, flags

		float rawDist = sqrt(d2);
		float range   = par.x;

		// What the light gives this pixel, by the engine's own falloff. rawDist, not the offset one
		// below: the offset exists only to make the lookup land on the right texel, while the amount
		// of light being removed has to match what was actually put there.
		float s = abs(par.y) * (max(1.0 - rawDist / range, 0.0)
		                        + min(range / 15.0, 1.0 / rawDist) * dl_extra);

		// Exact early-out, not an approximation. Both terms above are maxima, and a light no
		// stronger than the strongest UNBLOCKED one found so far can raise neither: bPointVis is
		// already at least s, and bPoint is at least bPointVis. So its taps would be paid for an
		// answer that is known. This is what keeps a crowd of lights from costing a lookup each on
		// every pixel, and it bites hardest because C# hands the lights over nearest-first. Everything
		// below -- the flags included -- is only decoded for a light that gets past it.
		if (s <= bPointVis) continue;

		// The light's flags: its tier (which array, which texel size) and which stores to look at.
		int   dl_flags      = int(par.w);

		// The own lantern on the own body, or right at the lantern: fully visible, no taps. Counted, not skipped --
		// left out, a weaker lamp blocked behind the player would become the brightest light here and take the
		// lantern's light with it.
		if ((dl_flags & DL_FLAG_OWN) != 0 && (dl_selfPixel || d2 < DL_OWN_NEAR2))
		{
			bPoint    = max(bPoint, s);
			bPointVis = max(bPointVis, s);
#ifdef DL_LAMP_SPEC
			// Its glint too, fully visible: the lantern shines on the item in the other hand and on the own gear.
			if (hasN) dl_keepLampGlint(N, toLight / rawDist, s);
#endif
			continue;
		}
		int   dl_tier       = dl_flags & DL_FLAG_TIER_MASK;
		bool  dl_lampFake   = (dl_flags & DL_FLAG_FAKE_SWAY) != 0;   // frozen lamp -> fake its wind sway below
		bool  hasEntities   = withEntities && (dl_flags & DL_FLAG_ENTITIES) != 0;
		float layer0        = par.z;

		// The sign of the brightness says which kind of light this is, and therefore how much of
		// its share may be taken away. See dl_strengthPlaced.
		float strength = par.y < 0.0 ? dl_strengthPlaced : dl_strength;

		vec3  L     = toLight / rawDist;   // light -> pixel

		// A FROZEN lamp's foliage sample is shifted by the wind (see the foliage tap below). The wind noise behind it
		// is worked out HERE, before any of the lookup's own values exist: it is the heaviest code in this loop, and
		// the fewer values live across it, the fewer registers the whole factor pass needs. For a light whose foliage
		// store may be tapped -- its own cube's, or (in a tier fade) the old cube's, only known inside the cube loop.
		if (!dl_swayReady && dl_lampFake && dl_foliageShadows > 0.5 && (dl_flags & (DL_FLAG_FOLIAGE | DL_FLAG_FADE)) != 0)
		{
			dl_windSway3 = dl_grassSway(wpos);
			dl_swayReady = true;
		}

		// THE RECEIVER PLANE. The faces hold the NEAR side of everything, so a lit surface is compared against its
		// own depth -- and a PCF tap reads four texels around the point, across which the surface runs on in depth.
		// Over a flat surface that run is exact: a face's 1/w is affine in the face coordinate on a plane, so each of
		// the four texels gets the surface's depth at ITS centre as its reference (dl_footprintInvW). Not one
		// reference pulled in by a texel of slope, as a hardware compare would need: at the flat angles a lamp on
		// the floor lights its floor with, that slack grows with the square of the distance and lifts every shadow
		// off its caster. Nothing is guessed from the slope and nothing is moved sideways, so a shadow's edges stay
		// where its caster's are -- down to the contact. Foliage and geometry without a normal take the plane facing
		// the light: a blade has no one-sided plane, and grass gets the foliage separation instead.
		bool  dl_plane = hasN && foliage <= 0.0;
		float ndl      = dl_plane ? -dot(N, L) : 1.0;
		float vis      = 0.0;

		// Facing away, or so flat to the light that its plane has no usable slope: blocked, and no tap paid for.
		if (ndl > DL_GRAZE_MIN)
		{
			// Everything else the lookup needs -- the point it looks from, the plane's distance, the foliage
			// separation -- is rebuilt per pass below from rawDist, ndl, L and N, not kept: the fewer values live
			// through the cube loop, the fewer registers the whole factor pass needs, and the second pass only ever
			// runs for a light in a tier fade.

			// The depth a face stores for a point at axis distance w: its projection (near plane n by the kind of
			// light -- the sign of the brightness -- far plane f = the reach) maps it to f/(f-n) * (1 - n/w), 0 at
			// the near plane and 1 at the reach. Folded into ref = dl_refA - dl_refB * (1/w), with two steps of the
			// 16-bit depth (the rounding it was stored with) taken off up front.
			float dl_near = par.y < 0.0 ? dl_nearPlaced : dl_nearCarried;
			float dl_cA   = range / (range - dl_near);
			float dl_refA = dl_cA - DL_DEPTH_EPS;
			float dl_refB = dl_cA * dl_near;

			// The cube looked up: the light's own -- and, for a light flagged DL_FLAG_FADE (a TIER CROSS-FADE, see
			// below), then the one it is fading out of. The foliage tap runs only with grass shadows on and something
			// in that cube's foliage store.
			int   dl_cTier     = dl_tier;
			float dl_cLayer    = layer0;
			bool  dl_cFoliage  = (dl_flags & DL_FLAG_FOLIAGE) != 0 && dl_foliageShadows > 0.5;
			bool  dl_cEntities = hasEntities;
			float dl_visEntity = 1.0;

			// A TIER CROSS-FADE: the light just moved to another resolution tier, and its old cube (rendered from this
			// same point with this same reach, so through the same projection) still blends out while the new one
			// blends in, so the change of sharpness -- and of grass shadow, which the far tier has none of -- does not
			// pop. Both go through ONE copy of the lookup, a second pass of this loop, not a second copy of the code:
			// the fade must not cost the shader its size and registers for the lights that never fade (measured: the
			// second copy took the factor pass from 838 to 1105 instructions and 18 to 21 registers; the loop 887 and
			// 20). A fading light's old cube is read from its texel only in that second pass, so nothing about the
			// fade is live through the first. Both cubes look along the same direction through the same projection;
			// only the layer and the texel size differ.
			int dl_cubes = (dl_flags & DL_FLAG_FADE) != 0 ? 2 : 1;
			for (int c = 0; c < dl_cubes; c++)
			{
				float dl_wNew = 1.0;
				if (c > 0)
				{
					// The old cube: its first layer, its flags, and the weight of the NEW cube. It never taps its own
					// entity layers -- they stopped being drawn when it stopped being sampled -- but takes the new
					// cube's creatures, already in dl_visEntity.
					vec4 dl_fade  = texelFetch(dl_lightData, dl_fadeBase + i);
					int  dl_fFlag = int(dl_fade.y);
					dl_cTier      = dl_fFlag & DL_FLAG_TIER_MASK;
					dl_cLayer     = dl_fade.x;
					dl_cFoliage   = (dl_fFlag & DL_FLAG_FOLIAGE) != 0 && dl_foliageShadows > 0.5;
					dl_cEntities  = false;
					dl_wNew       = dl_fade.z;
				}

				// The point looked up from: a centimetre back toward the light, a hair off the surface. Its face, the
				// spot in it, the four texels around that spot in THIS cube's tier, and the receiver plane's 1/w at
				// each of their centres: the plane's normal across the face over its signed distance from the light
				// (-ndl * rawDist, the surface's own plane -- the offsets must not tilt it), one texel's worth.
				// One PCF tap per store: the soft penumbra is produced afterwards in SCREEN SPACE by the separable
				// depth-aware blur of the combined half-res factor (deferredlightshadowblur.fsh), which is smoother
				// and light-count-independent, so no per-light ring is sampled here.
				vec3  Np   = dl_plane ? N : -L;
				float dl_den;
				vec2  dl_nSt, dl_f;
				vec3  dl_uvf = dl_faceCoord(L * (rawDist - DL_TOWARD_LIGHT) + Np * DL_ALONG_NORMAL, Np, dl_den, dl_nSt);
				float dl_ts  = dl_texelScale(dl_cTier);   // after the face pick: one value fewer live through it
				vec4  dl_invW4 = dl_footprintInvW(dl_uvf.xy, 2.0 / dl_ts, 1.0 / dl_den,
				                                  dl_nSt * (-dl_ts / (ndl * rawDist)), dl_f);
				vec3  coordS   = vec3(dl_uvf.xy, dl_cLayer + dl_uvf.z);
				vec4  refS     = dl_refA - dl_refB * dl_invW4;

				// THREE STORES, three taps, and the point is lit only as far as all three let it through.
				//
				// The FOLIAGE store (second six layers) -- only when grass shadows are on and this cube's store holds
				// anything, so turning them off costs neither the tap nor a rebuild, and a grass-free lamp pays for one
				// tap, not two. Its references: for a foliage RECEIVER they sit DL_FOLIAGE_SEPARATION nearer along each
				// ray (1/w scales with it, so the reference moves toward dl_refA by that factor) -- the self case sits
				// at a depth difference of about zero, while the tuft standing a block away clears it easily and still
				// casts; a rule that simply let foliage ignore foliage could not tell those two apart, and a solid
				// occluder in the same direction still shadows.
				float v = 1.0;
				if (dl_cFoliage)
				{
					float dl_folScale = foliage > 0.0 ? rawDist / max(rawDist - DL_FOLIAGE_SEPARATION, 1e-3) : 1.0;
					vec3  coordF = coordS + vec3(0.0, 0.0, DL_FOLIAGE_LAYER_OFFSET);
					vec4  refF   = dl_refA - (dl_refA - refS) * dl_folScale;
					vec2  dl_fF  = dl_f;
					if (dl_lampFake)
					{
						// A FROZEN lamp's foliage sample is shifted by the wind (un-sway the receiver), so its upright
						// grass shadow appears to sway with the lit grass. Only the part of the sway across this light's
						// ray shifts where the shadow lands; motion along the ray does not -- this tilts the sway to the
						// lamp's angle instead of a flat, water-like horizontal slide. A FLUID lamp's foliage is truly
						// bent in the cube and is read along the solid store's own direction (coordF/refF as set above).
						//
						// The swayed direction: its own face, spot and four texels, against ONE reference -- the swayed
						// point's. That is all this store needs: it never holds the surface a non-foliage receiver lies
						// on (the floor under the grass is solid), so no texel can meet the receiver's own depth, and a
						// foliage receiver has the separation, a quarter block, against its own blade.
						vec3  foliageSway = dl_windSway3 - dot(dl_windSway3, L) * L;
						float dl_denF;
						vec2  dl_nStF;   // unused: no plane here
						vec3  dl_uvfF = dl_faceCoord(L * rawDist - foliageSway, L, dl_denF, dl_nStF);
						coordF = vec3(dl_uvfF.xy, dl_cLayer + DL_FOLIAGE_LAYER_OFFSET + dl_uvfF.z);
						refF   = vec4(dl_refA - dl_refB * dl_folScale / dl_denF);
						dl_fF  = fract(dl_uvfF.xy * (2.0 / dl_ts) - 0.5);
					}
					v = dl_compare4(dl_cTier, coordF, refF, dl_fF);
				}

				// The SOLID store (first six layers) always. The per-texel references matter in the store the
				// receiving surface itself is in -- this one, and the entity store for a creature -- where the surface
				// meets its own depth.
				v = min(v, dl_compare4(dl_cTier, coordS, refS, dl_f));

				// The ENTITY store (third six) only for a light with creatures near it. Its result is kept in
				// dl_visEntity: a tier cross-fade's OLD cube does not tap its own entity layers -- they stopped being
				// drawn when it stopped being sampled -- and gets the new cube's creatures through it.
				if (dl_cEntities)
					dl_visEntity = dl_compare4(dl_cTier, coordS + vec3(0.0, 0.0, DL_ENTITY_LAYER_OFFSET), refS, dl_f);
				v = min(v, dl_visEntity);

				vis = c == 0 ? v : mix(v, vis, dl_wNew);
			}

			// The last stretch toward grazing fades in rather than switching.
			vis *= smoothstep(DL_GRAZE_MIN, DL_GRAZE_MAX, ndl);
		}

		// Strength folded in HERE rather than applied to the finished sum, which is what lets the
		// two kinds of light carry different ones. It also puts the clamp further down in the right
		// place: what may not exceed the pixel's own brightness is the amount actually removed, not
		// the amount before the strength scaled it back.
		float sVis = s * mix(1.0, vis, strength);
		bPoint    = max(bPoint, s);
		bPointVis = max(bPointVis, sVis);

#ifdef DL_LAMP_SPEC
		// The lamp's glint, at the light that actually ARRIVES here: s * vis, not sVis. sVis keeps the
		// strength's bounce floor (s * (1 - strength) through a fully blocked cube), and bounced light
		// makes no highlight -- with it, a lamp glinted at a quarter strength inside its own shadow.
		// Only lights past the early-out above take part -- the strongest reaching lamps, which are the
		// ones whose highlight shows.
		if (hasN) dl_keepLampGlint(N, L, s * vis);
#endif
	}

#ifdef DL_LAMP_SPEC
	// The glint goes out RELATIVE to the strongest light arriving here (bPointVis), in [0,1] -- every term
	// of the max is at most its own sLit, which is at most bPointVis. That keeps the highlight's shape and
	// each lamp's weight against the others, but drops this file's analytic brightness: s is the engine's
	// DYNAMIC-light falloff, which for a placed lamp is only a stand-in for its flood-filled light (a sphere
	// where the fill steps block by block and bends round corners, a night 1/d boost, and no dependence on
	// the light level -- a candle came out as bright as a lantern). The relight multiplies the brightness
	// back in from the G-buffer instead, the block light the engine really put on the pixel, together with
	// (1 - blocked) = bPointVis / bPoint measured on the blurred factor. Both factors give back sLit * e of
	// the glinting lamp, so a weaker lamp glinting inside a brighter one's shadow keeps its own strength
	// rather than being dimmed twice.
	//
	// SHADOWQUALITY 0: the fills write no block brightness there, so the analytic brightness of the
	// strongest reaching light (bPoint) stays the stand-in and is folded in here instead.
	if (dl_specLamp > 0.0)
	{
		dl_specLamp /= max(bPointVis, 1e-4);
#if SHADOWQUALITY == 0
		dl_specLamp *= bPoint;
#endif
	}
#endif
}

/// The occlusion fraction of the brightest light reaching this pixel, in [0,1]: 0 = fully lit OR no light
/// reaches here at all (the two are indistinguishable once shaded, and both mean "remove nothing"), 1 =
/// the brightest reaching light is fully blocked. This is what the half-res factor pass writes out.
float dl_computeBlocked(vec3 wpos, vec3 N, float foliage, bool withEntities)
{
	float bPoint, bPointVis;
	dl_accumulate(wpos, N, foliage, withEntities, bPoint, bPointVis);

	float lost = bPoint - bPointVis;
	if (bPoint <= 0.0 || lost <= 0.0) return 0.0;
	return clamp(lost / max(bPoint, 1e-3), 0.0, 1.0);
}

#endif  // DL_COMPUTE


// ===================================================================================================
// APPLY HALF -- compiled everywhere. Takes an already-computed (upsampled) occlusion factor and folds
// it into the finished pixel. Cheap and colour-dependent, so it stays full-resolution in the relight.
// ===================================================================================================

/// Apply an already-computed (upsampled) `blocked` in [0,1] against the finished pixel, with a
/// sun-preserving lantern-share clamp. Fed the full-resolution block-light share and mixed brightness, so
/// the crossfade that keeps sunlight standing stays exact even though `blocked` came from a coarser pass.
//
// lanternFrac derivation: blockShare = blockBrightness = maxNonSun - bSun/2; mixLum is the mixed
// brightness -- the mean of the vertex light, ~1.05*bMax after fogandlight.vsh's contrast lift.
// Normalising blockShare by the same 1.05 and solving the max-mix for the SUN FLOOR gives
// lanternFrac = 2*blockShareNorm - 1: 0 while the sun out-brightens the lamp, rising to 1 for a lamp-only
// pixel. That is what stops a lit-AND-sunlit spot from being darkened below its sun-only brightness while
// a fully blocked lamp-only pixel still reaches 0.
//
// THE KEPT LIGHT -- a layer under the shadow. keepLight is the light this pass does NOT shadow at the pixel --
// lava, glowworms, embers (the relight's unshadowed-light map, in the colour the mesher gives baked block light), 0
// where there is none. The pixel's light is read as two layers: K = that light as the engine renders block light on
// its own (x1.05 contrast), and the rest above it, L - K -- the lamps. The shadow takes only from the rest:
//
//     L' = K + (L - K) * (1 - blocked * fr)
//
// so in full shadow what is left is the kept light in its OWN colour (a glowworm's teal, not the lamp's warm tint
// dimmed). fr stops the rest at the sun floor as before: the brightness may fall to max(sun floor, |K|), never below.
// As a per-channel factor on the finished colour: 1 - blocked * fr * (1 - K/L). With K = 0 that is exactly the
// sun-floor removal above (fr = lanternFrac) -- the short path most shadowed pixels take, since no unshadowed emitter
// reaches them. Where the kept light is as bright as everything together, nothing is taken.
void dl_applyFactor(inout vec3 color, float blocked, vec3 vtxLight, float mixLum, float fade, float blockShare,
                    vec3 keepLight)
{
	if (dl_debug > 0.0) { color = vec3(1.0 - blocked); return; }
	if (blocked <= 0.0 || fade >= 1.0) return;

	const float DL_MIX_CONTRAST = 1.05;   // keep in sync with fogandlight.vsh applyLight's contrast
#if SHADOWQUALITY > 0
	float lanternFrac = clamp(2.0 * blockShare * DL_MIX_CONTRAST / max(mixLum, 1e-3) - 1.0, 0.0, 1.0);
#else
	float lanternFrac = 1.0;
#endif
	float take = blocked * (1.0 - fade);

	vec3  kept    = keepLight * DL_MIX_CONTRAST;
	float keptLum = dot(kept, vec3(1.0 / 3.0));
	if (keptLum <= 0.0) { color *= 1.0 - take * lanternFrac; return; }

	float rest = mixLum - keptLum;
	if (rest <= 1e-4) return;
	float fr    = clamp((mixLum - max(mixLum * (1.0 - lanternFrac), keptLum)) / rest, 0.0, 1.0);
	vec3  share = clamp(1.0 - kept / max(vtxLight, vec3(1e-4)), 0.0, 1.0);
	color *= 1.0 - take * fr * share;
}

/// A glowing surface -- a glowworm, lava, a lamp's flame -- is a light itself, and a shadow does not land on it: the
/// share of the shadow a pixel of this glow level (glow.r) still takes. None from 0.1 up, so a glowworm (0.39) stays
/// exempt even where its semi-transparent texel blended that value down against what lay behind it.
float dl_emissiveExempt(float glow)
{
	return 1.0 - clamp(glow * 10.0, 0.0, 1.0);
}
