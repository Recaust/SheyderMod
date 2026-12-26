#version 330 core

// SheyderMod: half-resolution SUN/MOON shadow factor past the far map (Sun Shadows feature).
//
// The near and far maps are looked up per pixel in the relight (sunshadowlookup.fsh, SS_MAPS). What lies past
// them -- the distant heightfield -- is far away and low-frequency, so it is computed here,
// ONCE per half-res pixel, and stored instead of applied: in this frame's history target (R), which the
// relight upsamples with the same taps and weights as the shared half-res factor target (RG16F: R =
// dynamic-shadow occlusion, G = view z). Pixels well inside the far map, which never use it, write 0 without
// any lookup -- and without reading the G-buffer normal.
//
// TEMPORAL STABILISATION: the heightfield answers per block column, hard, and each half-res pixel lands on a
// different leaf or a different spot of a face every frame the camera moves -- so moving, distant crowns
// flickered between lit and shadowed. The shadow itself is fixed in the world, so last frame's result is
// carried over: re-projected to where this point was then, and blended in (SS_HIST_FEEDBACK). It is accepted
// only where last frame saw a surface at this point's distance, so whatever just came into view, or out from
// behind something, starts from this frame's answer.

uniform sampler2D gNormal;
uniform sampler2D gDepth;

// The opaque pass's position target (NEAREST). Read only for the first-person hands and held item, whose
// pulled depth cannot be turned back into a position (see deferredlightshadow.fsh).
uniform sampler2D gPositionIn;

uniform mat4 invProjectionMatrix;
uniform mat4 invModelViewMatrix;

#define SS_BEYOND
#include sunshadowlookup.fsh

// Last frame's distant occlusion (R) and the distance of the surface it belongs to from that frame's camera
// (G, 0 = none), and how to find a point in it.
uniform sampler2D ss_history;
uniform int   ss_historyOn;
uniform mat4  ss_prevViewProj;   // last frame's projection x camera-relative view
uniform vec3  ss_camDelta;       // the camera now minus the camera then (blocks)

// Share of last frame's result in this frame's: ~10 frames of memory, the flicker averages out.
const float SS_HIST_FEEDBACK = 0.9;
// A history texel belongs to this point when its distance is within this share of the expected one: tight
// enough to tell a crown from the ground behind it, loose enough for the leaves of one crown to share.
const float SS_HIST_DEPTH_TOL = 0.02;

in vec2 texcoord;

// The shared factor target (RG16F), drawn only when the dynamic-shadow pass did not run this frame (its draw
// buffer is NONE otherwise, keeping that pass's R and G): R = 0, G = this pass's view z for the relight's
// depth weights.
layout(location = 0) out vec4 outFactor;
// This frame's history: the (stabilised) occlusion and the distance it was found at, 0 where none was. Its R
// is also what the relight reads as this frame's distant sun occlusion.
layout(location = 1) out vec2 outHistory;

// Squared distance (blocks, from the camera origin) inside which a pixel may be a first-person hand: their
// pulled depth rebuilds to a point inside the player's head, well within this.
const float SS_HAND_RADIUS2 = 64.0;

/// Last frame's distant occlusion where this point (camera-relative) was then, or -1 where there is none: off
/// screen then, or no texel of the bilinear footprint at this point's distance (covered by something else, or
/// not past the far map then).
float historyAt(vec3 rel)
{
    vec3 relPrev = rel + ss_camDelta;
    vec4 clip = ss_prevViewProj * vec4(relPrev, 1.0);
    if (clip.w <= 0.0) return -1.0;
    vec2 uv = clip.xy / clip.w * 0.5 + 0.5;
    if (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0)))) return -1.0;

    float expected = length(relPrev);
    float tol = expected * SS_HIST_DEPTH_TOL;
    ivec2 size = textureSize(ss_history, 0);
    vec2  p  = uv * vec2(size) - 0.5;
    vec2  fl = floor(p);
    vec2  f  = p - fl;
    ivec2 i0 = ivec2(fl);

    float sum = 0.0, wsum = 0.0;
    for (int y = 0; y <= 1; y++)
    {
        for (int x = 0; x <= 1; x++)
        {
            vec2  h = texelFetch(ss_history, clamp(i0 + ivec2(x, y), ivec2(0), size - 1), 0).rg;
            float w = (x == 1 ? f.x : 1.0 - f.x) * (y == 1 ? f.y : 1.0 - f.y);
            if (h.g <= 0.0 || abs(h.g - expected) > tol) w = 0.0;
            sum  += h.r * w;
            wsum += w;
        }
    }
    return wsum > 1e-3 ? sum / wsum : -1.0;
}

void main(void)
{
    ivec2 px = ivec2(texcoord * vec2(textureSize(gPositionIn, 0)));

    // The position from the depth buffer -- right for everything but the hands (below).
    float projZ = texture(gDepth, texcoord).r;
    vec4 ndcPos = vec4(vec3(texcoord, projZ) * 2.0 - 1.0, 1.0);
    vec4 viewPos = invProjectionMatrix * ndcPos;
    viewPos.xyz /= viewPos.w;
    vec4  worldPos = invModelViewMatrix * vec4(viewPos.xyz, 1.0);
    float len = length(worldPos.xyz);

    // The sky casts and receives nothing; the hands are well inside the far map.
    float occ  = 0.0;
    float dist = 0.0;   // the history's distance: 0 = nothing worth carrying over

    // The G-buffer normal (and with it the hand flag) only where it is used: on the distant surfaces the
    // heightfield shades, and within SS_HAND_RADIUS2 of the camera, where the first-person hands are (their
    // pulled depth rebuilds to a point inside the player's head). Everything between needs neither, and on most
    // frames that is most of the screen -- the full-res normal fetch was the bulk of this pass's traffic.
    bool distant = projZ < 1.0 && len >= ss_beyondFrom;
    if (distant || len * len < SS_HAND_RADIUS2)
    {
        vec4 nrmPx = texelFetch(gNormal, px, 0);

        // FIRST-PERSON HANDS AND HELD ITEM: their depth is pulled toward the eye, so their real view-space
        // position comes from the position target (flagged by normal .w = -1), exactly as in the dynamic-shadow
        // factor pass -- the two must agree on G, which both write. The -1 band only: -2 marks the own body
        // (entityanimated.fsh), a plain entity here.
        if (nrmPx.w < -0.5 && nrmPx.w > -1.5)
        {
            viewPos = vec4(texelFetch(gPositionIn, px, 0).xyz, 1.0);
        }
        else if (distant)
        {
            // The surface normal in world space (vec3(0) where the G-buffer carries none -- no offset then), for
            // the heightfield's offset off the surface.
            vec3  nrmWorld = (invModelViewMatrix * vec4(nrmPx.xyz, 0.0)).xyz;
            float nrmLen2  = dot(nrmWorld, nrmWorld);
            vec3  normal   = nrmLen2 > 1e-8 ? nrmWorld * inversesqrt(nrmLen2) : vec3(0.0);

            occ  = ss_heightfield(worldPos.xyz, normal, len);
            dist = len;

            if (ss_historyOn > 0)
            {
                float hist = historyAt(worldPos.xyz);
                if (hist >= 0.0) occ = mix(occ, hist, SS_HIST_FEEDBACK);
            }
        }
    }

    outFactor  = vec4(0.0, viewPos.z, 0.0, 0.0);
    outHistory = vec2(occ, dist);
}
