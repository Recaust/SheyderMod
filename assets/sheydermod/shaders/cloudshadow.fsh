// SheyderMod: Cloud Shadows -- the receiver lookup (fragment include): the deferred relight (terrain and the forward
// pixels it passes through) and the water (chunkliquid.fsh). Declares its own sampler, so include it only where it is
// fed -- every program gets a texture unit for it.
//
// The transmittance map (cloudshadowmap.fsh, built this frame) holds, per ray toward the sun/moon, how much of its
// light the clouds let through; it is indexed by where the ray crosses the cloud deck's height. A receiver finds its
// ray by sliding along the light direction up to that height -- one bilinear tap. The uniforms are pushed by
// CloudShadowRenderer.PushReceiverUniforms; with cs_on = 0 nothing is looked up and the light gets through whole.
//
// The map assumes the receiver lies below every cloud box. Where terrain reaches up toward the lowest box bottom
// (cs_heightFade, camera-relative heights) the shadow fades out instead of counting boxes beneath it; past the
// map's edge there is no shadow, faded over its outer ring.

uniform sampler2D cs_map;
uniform int   cs_on;
uniform vec2  cs_shear;       // light direction xz / y
uniform float cs_deckRel;     // the deck's height minus the camera's (blocks)
uniform float cs_scale;       // blocks -> map uv
uniform vec2  cs_offset;      // the camera's ray on the map (uv)
uniform vec2  cs_heightFade;  // camera-relative heights over which the shadow fades out below the clouds
uniform float cs_strength;    // how much of the direct light a fully opaque cloud takes away

// The map's outer 4% fades to "no cloud".
const float CS_EDGE_FADE = 25.0;

/// The share of the sun/moon light the clouds let through to a camera-relative point: 1 = clear, 0 = fully behind
/// cloud.
float cs_transmittance(vec3 rel)
{
    if (cs_on <= 0) return 1.0;

    vec2 uv = (rel.xz + cs_shear * (cs_deckRel - rel.y)) * cs_scale + cs_offset;
    vec2 edgeDist = min(uv, 1.0 - uv);
    float weight = clamp(min(edgeDist.x, edgeDist.y) * CS_EDGE_FADE, 0.0, 1.0)
                 * (1.0 - smoothstep(cs_heightFade.x, cs_heightFade.y, rel.y));
    if (weight <= 0.0) return 1.0;

    // Explicit level 0: called inside branches, where implicit derivatives are undefined (the map has no mips).
    float t = textureLod(cs_map, uv, 0.0).r;
    return mix(1.0, t, weight);
}

/// How far a sun shadow brightness (the engine's b, block light NOT folded in) moves toward the full-shadow value
/// for a cloud transmittance t: a cloud between the point and the light takes the direct light away, so the point
/// turns as dark as a cast shadow -- and a cast shadow under it takes nothing more away (occlusion
/// 1 - (1 - map) * (1 - cloud)).
float cs_applyToSunShadow(float sunBright, float t)
{
    return mix(sunBright, 1.0 - shadowIntensity * 0.5, (1.0 - t) * cs_strength);
}

/// Whether a cloud can darken this sun shadow brightness at all: cloud shadows are on, and the point is not in full
/// shadow already. Lets a receiver skip the lookup on the forest floor, indoors and in caves.
bool cs_canDarken(float sunBright)
{
    return cs_on > 0 && sunBright > 1.0 - shadowIntensity * 0.5 + 1e-3;
}
