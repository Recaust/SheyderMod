// SheyderMod: the Sun Shadows feature's sun/moon shadow lookup (fragment include), in two parts:
//
//   SS_MAPS    the near and far maps (the engine's two, drawn every frame). Looked up PER PIXEL, in the
//              deferred relight -- as the engine's forward shaders do: a shadow there is exact at every pixel
//              and steady while grass and leaves sway, which a reduced-resolution factor is not. With them the
//              colour the maps' glass gives the light (colored glass).
//   SS_BEYOND  what lies past the far map: the heightfield. Low-frequency and far away, so it is computed at
//              half resolution (deferredsunshadow.fsh, stabilised over frames) and upsampled by the relight.
//
// The includer defines which part(s) it wants before the include. The uniforms are pushed by
// SunShadowRenderer.PushRelightUniforms / PushFactorUniforms.
//
// Occlusion is in [0,1]: 0 = fully sunlit, 1 = fully shadowed, applied as the engine does,
// b = 1 - shadowIntensity * occ * 0.5. The levels each own a ring around the camera and crossfade into the next:
//   near map    (engine slot 12)  full weight up to 75% of its radius, gone by 95%;
//   far map     (engine slot 11)  full weight up to 85% of its radius, gone by 97%;
//   heightfield (ray march)       everything beyond, out to the view distance: per block column the height of
//                                 its top shadow caster, marched toward the light over a max-mipmap (Tevs et
//                                 al., "Maximum Mipmaps for Fast, Accurate, and Scalable Dynamic Height Field
//                                 Rendering"). No geometry is rendered for it, and the sun may move freely.
// The relight adds the two: occ = mapsOcc + rest * beyondOcc, rest being the share the maps leave over.
//
// Differences to the engine's lookup, all deliberate: the ring weighting above (the engine fades its near map
// out linearly from 15% of its radius on, mixing the coarse far map in right next to the player); each map's
// OWN texel size for the PCF offsets (the engine uses the far map's for both); a softness that spreads the
// near map's 3x3 PCF (ss_pcfSpread, 1 = the engine's; the far map keeps the engine's spacing, its texels are
// wide enough); where a map cannot answer (past its depth range) the next level takes over; and no depth bias
// for receivers with a normal (ss_mapOcclusion). The engine's bias of a few hundredths of a block was both too
// little (acne bands on flat ground under a low sun) and too much (a lit strip of floor along the foot of a
// wall turned away from the sun). Foliage, and geometry without a normal, keep it -- the same size in blocks at
// every distance level (ss_biasFar / ss_biasNear).
//
// SS_MAPS samples the maps through the includer's engine-bound shadowMapFar / shadowMapNear (fogandlight.fsh,
// included before this): the mod's levels are in the engine's two map slots, so these are the same textures.

// ----------------------------------------------------------------------------------------------------
#ifdef SS_MAPS

const float SS_RING_FADE_START = 0.85;   // far map: full weight up to this fraction of the radius ...
const float SS_RING_FADE_END   = 0.97;   // ... gone by this one

float ss_pcf(sampler2DShadow map, vec3 sc, vec2 texel)
{
    float lit = 0.0;
    for (int x = -1; x <= 1; x++) {
        for (int y = -1; y <= 1; y++) {
            lit += texture(map, vec3(sc.xy + vec2(x, y) * texel, sc.z));
        }
    }
    return 1.0 - lit / 9.0;
}

/// Whether a point's shadow-space coordinates lie on its map (inside it, and in front of its far plane).
bool ss_onMap(vec4 sc)
{
    return all(greaterThanEqual(sc.xy, vec2(0.0))) && all(lessThanEqual(sc.xy, vec2(1.0))) && sc.z < 0.999;
}

uniform mat4  ss_toShadowFar;
uniform vec2  ss_texelFar;
uniform float ss_radiusFar;     // the far map's radius in blocks

// The foliage receivers' depth bias per map, as a share of its depth range: the engine's 0.0009 / 0.0005 at
// distance level 0, scaled on wider levels so it stays the same size in blocks (SunShadowRenderer.LevelBias).
uniform float ss_biasFar;
uniform float ss_biasNear;

// Per map, for the receivers with a normal (SunShadowRenderer.PlaneScale): x = how far (blocks) such a receiver
// steps off its surface per unit of |N.X| + |N.Y| in map space -- the PCF footprint's reach in texture units times
// the map edge squared; y = the map's depth range in blocks.
uniform vec2 ss_planeFar;
uniform vec2 ss_planeNear;

// The step's margin: SS_PLANE_MARGIN_STEPS steps of the 16-bit depth, plus the error of a position rebuilt from the
// depth buffer, which grows with the square of the distance (SS_POSITION_ERROR blocks per squared block: ~0.006
// blocks at 100). The reference then lies SS_CONTACT_STEPS past the receiver, toward the shadow, so the depth
// rounding cannot open a lit seam where an occluder touches it.
const float SS_DEPTH_STEP         = 1.0 / 65535.0;
const float SS_PLANE_MARGIN_STEPS = 4.0;
const float SS_CONTACT_STEPS      = 1.5;
const float SS_POSITION_ERROR     = 6e-7;

// Light arriving this flat (N.L) at a receiver with a normal: up to MIN it counts as shadowed -- the surface faces
// away, or lies in the light's own plane -- and up to MAX it fades in. Next to no light arrives there anyway.
const float SS_GRAZE_MIN = 0.001;
const float SS_GRAZE_MAX = 0.01;

/// One map's occlusion at a receiver: 0 = lit, 1 = shadowed. sc: the receiver in the map's space; plane: it has a
/// normal and is no foliage; tapStep: the PCF tap spacing; planeScale: the map's ss_plane*; bias: the foliage bias (a
/// share of the depth range); posError: the receiver's position error in blocks.
///
/// Foliage (a blade's normal is not its plane) and geometry without a normal: the engine's way, the bias alone.
/// Everything else is stepped off its surface along its normal, by just enough that its own plane stays clear of the
/// reference across the whole PCF footprint (solid blocks put their lit faces deeper into the map anyway, but fences,
/// doors and roofs are drawn two-sided, in place): a surface's depth runs on by (|N.X| + |N.Y|) / N.L per block of
/// light-space x/y, so k = reach x (|N.X| + |N.Y|) blocks along N clears it by k / N.L. The step moves the lookup
/// neither toward nor away from what shades the receiver, so contacts stay closed.
/// at: where on the map the lookup was made (the step included) -- the colored glass is read there too, so a pane's
/// colour and the shadow of its frame meet where they do in the map.
float ss_mapOcclusion(sampler2DShadow map, mat4 toShadow, vec4 sc, vec3 normal, bool plane, vec2 tapStep,
                      vec2 planeScale, float bias, float posError, out vec2 at)
{
    at = sc.xy;
    if (!plane) return ss_pcf(map, vec3(sc.xy, sc.z - bias), tapStep);

    vec3  ns     = mat3(toShadow) * normal;   // (N.X, N.Y) per map edge, -N.L per depth range
    float facing = clamp((-ns.z * planeScale.y - SS_GRAZE_MIN) / (SS_GRAZE_MAX - SS_GRAZE_MIN), 0.0, 1.0);
    if (facing <= 0.0) return 1.0;

    float k   = planeScale.x * (abs(ns.x) + abs(ns.y)) + SS_PLANE_MARGIN_STEPS * SS_DEPTH_STEP * planeScale.y + posError;
    vec3  p   = sc.xyz + k * ns;
    at = p.xy;
    float occ = ss_pcf(map, vec3(p.xy, p.z + SS_CONTACT_STEPS * SS_DEPTH_STEP), tapStep);
    return mix(1.0, occ, facing);
}

// The near map at every quality (the includer defines SS_MAPS only with shadows on): from quality 2 on the
// engine's near stage, at quality 1 the one the feature runs itself. Without a near map ss_rangeNear is too small
// to give it any weight.
// Where the near map hands over to the far map, as fractions of its radius.
const float SS_NEAR_FADE_START = 0.75;
const float SS_NEAR_FADE_END   = 0.95;

uniform mat4  ss_toShadowNear;
uniform float ss_rangeNear;
uniform vec2  ss_texelNear;
uniform float ss_pcfSpread;     // the near map's 3x3 PCF tap spacing in texels (1 = the engine's; more = softer)

// Colored glass (SunShadows/ColoredGlassMap.cs): per map, what the glass between a point and the light lets through,
// rgb in [0,1] (1 = no glass), in one colour map for both levels. Read only where a map's own lookup left light, and
// only inside the box this frame's glass was drawn in -- its x/y range in the map (x0, y0, x1, y1; empty without glass)
// and, deeper than the shallowest glass (map depth ss_tintTop*), since a point in front of every pane is passed by none.
//   ss_tintRegion*   a map coordinate -> the colour map: xy scale, zw offset
//   ss_tintDebug     1 = the relight paints the colour the direct light takes (deferredlighting.fsh)
//   ss_tintOn        1 = some glass this frame (either box not empty): the forward pixels look it up
uniform sampler2D ss_tintTex;
uniform int   ss_tintOn;
uniform vec4  ss_tintBoxNear;
uniform vec4  ss_tintBoxFar;
uniform float ss_tintTopNear;
uniform float ss_tintTopFar;
uniform vec4  ss_tintRegionNear;
uniform vec4  ss_tintRegionFar;
uniform int   ss_tintDebug;

// How the colour the glass lets through becomes the colour of the light (SunShadowsConfig.ColoredGlass*):
//   ss_tintStrength    how much of a sunlit pixel's light takes it, as a multiple of the share the sun brings
//   ss_tintSaturation  the glass hue (brightest channel at 1) raised to this power: deeper colours, white stays white
uniform float ss_tintStrength;
uniform float ss_tintSaturation;

/// A map's glass at a point: rgb = what it lets through - 1 (0 = nothing in the way), a = 1 inside the glass box.
vec4 ss_glass(vec4 sc, vec4 box, float top, vec4 region)
{
    if (sc.z <= top || any(lessThan(sc.xy, box.xy)) || any(greaterThan(sc.xy, box.zw))) return vec4(0.0);
    // Explicit level 0: sampled in a branch.
    return vec4(textureLod(ss_tintTex, sc.xy * region.xy + region.zw, 0.0).rgb - 1.0, 1.0);
}

/// The light's colour behind glass that lets <through> pass (1 = no glass): the glass hue (brightest channel at 1),
/// deepened -- the hue only, not the glass's dimming. One pane of Vintage Story's ~30 % opaque glass lets nearly white
/// light through; the hue's power is what makes it read as coloured.
vec3 ss_glassLight(vec3 through)
{
    float m = max(max(through.r, through.g), max(through.b, 1e-4));
    return pow(through / m, vec3(ss_tintSaturation));
}

/// What the glass between a point and the light lets through (1 = no glass), the near and far maps weighted as in
/// ss_occlusionMaps -- for a FORWARD pixel (entities, the player, items), whose sun shadow its own shader already took:
/// no occlusion here, no normal step (the lookup is where the point is).
vec3 ss_glassForward(vec4 worldPos, float len)
{
    vec3  dev  = vec3(0.0);
    float rest = 1.0;

    vec4  scNear = ss_toShadowNear * worldPos;
    float wNear  = 1.0 - smoothstep(SS_NEAR_FADE_START, SS_NEAR_FADE_END, len / ss_rangeNear);
    if (!ss_onMap(scNear)) wNear = 0.0;
    if (wNear > 0.0) dev += ss_glass(scNear, ss_tintBoxNear, ss_tintTopNear, ss_tintRegionNear).rgb * wNear;
    rest -= wNear;

    if (rest > 0.0)
    {
        vec4  scFar = ss_toShadowFar * worldPos;
        float wFar  = 1.0 - smoothstep(SS_RING_FADE_START, SS_RING_FADE_END, len / ss_radiusFar);
        if (!ss_onMap(scFar)) wFar = 0.0;
        if (wFar > 0.0) dev += ss_glass(scFar, ss_tintBoxFar, ss_tintTopFar, ss_tintRegionFar).rgb * (wFar * rest);
    }
    return vec3(1.0) + dev;
}

/// The near and far maps' part of the occlusion, each weighted by the share of the point it covers; <rest> is
/// the share left over for what lies beyond them (0 until the far map starts to fade out). normal: the point's
/// world normal, or vec3(0); wind: the G-buffer's wind flag (> 0 = grass, leaves, plants).
/// glass: colored glass, summed over the maps by the light each leaves -- rgb = sum of w (1 - occ) (through - 1), so the
/// colour of the direct light is 1 + rgb / (1 - total occlusion); a = the weight of the maps whose glass box holds the
/// point (the debug view).
float ss_occlusionMaps(vec4 worldPos, float len, vec3 normal, float wind, out float rest, out vec4 glass)
{
    float occ = 0.0;
    rest = 1.0;   // the weight no finer level has claimed yet
    glass = vec4(0.0);
    // Foliage = ANY wind: the flag is interpolated, and a plant's foot vertices carry none (cross shape windMode
    // [0,2,2,0]). A threshold above 0 sent the lower blade down the plane path, whose step along its unshaded UP
    // normal stays in the blade's own plane: self-shadow stripes. Geometry without wind writes exactly 0.
    bool  plane    = dot(normal, normal) > 0.5 && wind <= 0.0;
    float posError = SS_POSITION_ERROR * len * len;

    // The near map at FULL weight over most of its radius, then a short crossfade to the far map. The near map
    // is a light-space square around the sphere of this radius, so every point inside the radius lies on it;
    // the xy/z checks only catch the edge cases.
    vec4 scNear = ss_toShadowNear * worldPos;
    float wNear = 1.0 - smoothstep(SS_NEAR_FADE_START, SS_NEAR_FADE_END, len / ss_rangeNear);
    if (!ss_onMap(scNear)) wNear = 0.0;
    vec2 at;
    if (wNear > 0.0)
    {
        float o = ss_mapOcclusion(shadowMapNear, ss_toShadowNear, scNear, normal, plane, ss_texelNear * ss_pcfSpread,
                                  ss_planeNear, ss_biasNear, posError, at);
        occ += o * wNear;
        if (o < 1.0)
            glass += ss_glass(vec4(at, scNear.zw), ss_tintBoxNear, ss_tintTopNear, ss_tintRegionNear)
                   * vec4(vec3(wNear * (1.0 - o)), wNear);
    }
    rest -= wNear;

    if (rest > 0.0)
    {
        vec4 scFar = ss_toShadowFar * worldPos;
        float wFar = 1.0 - smoothstep(SS_RING_FADE_START, SS_RING_FADE_END, len / ss_radiusFar);
        if (!ss_onMap(scFar)) wFar = 0.0;
        wFar *= rest;
        if (wFar > 0.0)
        {
            float o = ss_mapOcclusion(shadowMapFar, ss_toShadowFar, scFar, normal, plane, ss_texelFar,
                                      ss_planeFar, ss_biasFar, posError, at);
            occ += o * wFar;
            if (o < 1.0)
                glass += ss_glass(vec4(at, scFar.zw), ss_tintBoxFar, ss_tintTopFar, ss_tintRegionFar)
                       * vec4(vec3(wFar * (1.0 - o)), wFar);
        }
        rest -= wFar;
    }
    return occ;
}

#endif // SS_MAPS

// ----------------------------------------------------------------------------------------------------
#ifdef SS_BEYOND

uniform float ss_beyondFrom;    // blocks from the camera where the far map starts to hand over: nothing nearer
                                // needs this part

// The distant heightfield (see SunShadows/HeightfieldShadow.cs): R16F, one texel per block column holding the
// top of its highest shadow caster (0 = none / not loaded), wrapped around the world (column x lives at
// texel x mod ss_hfSize), with max-mipmaps up to 32-block cells.
uniform sampler2D ss_hf;
uniform int   ss_hfSize;
uniform vec3  ss_hfCam;        // camera: x and z modulo ss_hfSize, y absolute
uniform vec3  ss_lightDir;     // unit, toward the sun / moon
uniform float ss_hfMaxH;       // nothing in the field is higher: a ray above this is lit
uniform float ss_hfReach;      // how far (blocks, horizontally) a ray is followed at most

const int SS_HF_TOP_LEVEL = 5;   // 32-block cells
// Upper bound on march steps. Tested on the CPU against a brute-force march (1280-column field, 1500-block
// reach, sun 3..83 degrees): 96 left 1 in 3000 rays unfinished, 128 none; most rays leave far earlier.
const int SS_HF_STEPS     = 128;

/// The highest caster of a cell at a mip level. The texture repeats (NEAREST), so the wrap around the world is
/// the sampler's: the cell's centre in texture units, no integer modulo per step. Exact: cells stay below ~5
/// field sizes, where a float still resolves a thousandth of a texel.
float ss_hfHeight(ivec2 cell, int level)
{
    return textureLod(ss_hf, (vec2(cell) + 0.5) / float(ss_hfSize >> level), float(level)).r;
}

/// 1 when a caster in the heightfield stands between the point and the light, else 0. The ray climbs toward
/// the light; a cell whose highest caster is below the ray where it enters the cell is skipped whole (the ray
/// only rises inside it), otherwise the march drops a level, down to single columns.
/// rel: the point relative to the camera; normal: its world normal, or vec3(0); len: its distance.
float ss_heightfield(vec3 rel, vec3 normal, float len)
{
    if (ss_lightDir.y <= 0.0) return 0.0;

    // Off the surface along its normal, more with distance, so a lit top face does not find its own column
    // above it: the position comes from the depth buffer, whose error grows with the SQUARE of the distance
    // (~0.15 blocks at 500). 0.4 blocks there, 1.15 at 1000 -- a one-block step still casts.
    vec3 p = rel + normal * (0.15 + 1e-6 * len * len);

    // The march runs relative to the start column: its index as an integer (exact at any distance; shifted by
    // twice the field size, so every column a ray can reach is non-negative and its cells are found by a
    // shift) plus a small offset. In absolute positions, thousands of blocks out, a float's step grows as
    // large as the nudge that carries the ray over a cell edge.
    vec2  start = ss_hfCam.xz + p.xz;
    vec2  startFloor = floor(start);
    ivec2 base = ivec2(startFloor) + 2 * ss_hfSize;
    vec2  off  = start - startFloor;          // [0, 1): the start within its column
    float y0   = ss_hfCam.y + p.y;
    const float tolerance = 0.05;

    float horiz = length(ss_lightDir.xz);
    if (horiz < 1e-4)
    {
        // Straight overhead: only the point's own column can shade it.
        return ss_hfHeight(base, 0) > y0 + tolerance ? 1.0 : 0.0;
    }

    vec2  dir  = ss_lightDir.xz / horiz;
    float tanE = ss_lightDir.y / horiz;
    float sMax = min(ss_hfReach, (ss_hfMaxH - y0) / tanE);
    if (sMax < 0.0) return 0.0;   // above everything there is

    // Per axis, fixed along the ray: the cell side it leaves by (1 = the high one; also where it runs parallel,
    // with a step so large that the other axis always decides) and the inverse direction.
    vec2 exitSide = step(vec2(-1e-6), dir);
    vec2 invDir   = vec2(abs(dir.x) > 1e-6 ? 1.0 / dir.x : 1e9, abs(dir.y) > 1e-6 ? 1.0 / dir.y : 1e9);

    float s = 0.0;
    int level = 0;
    for (int i = 0; i < SS_HF_STEPS; i++)
    {
        if (s > sMax) return 0.0;
        vec2  q    = off + dir * s;                        // relative to the start column's corner
        float rayH = y0 + s * tanE;
        ivec2 cell = (base + ivec2(floor(q))) >> level;    // non-negative: the shift is a floor division

        if (ss_hfHeight(cell, level) > rayH + tolerance)
        {
            if (level == 0) return 1.0;
            level--;
            continue;
        }

        // Past this cell: to the nearer of its two exit sides along the ray.
        vec2 exitAt = vec2((cell << level) - base) + exitSide * float(1 << level);
        vec2 t = (exitAt - q) * invDir;
        s += min(t.x, t.y) + 1e-3;
        if (level < SS_HF_TOP_LEVEL) level++;
    }
    return 0.0;
}

#endif // SS_BEYOND
