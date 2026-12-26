#version 330 core

// SheyderMod: dynamic-shadow factor blur (separable, depth-aware gaussian).
//
// Widens the hard half-res shadow edges of the dynamic point lights into a smooth gaussian penumbra IN SCREEN
// SPACE. Run twice (horizontal then vertical) on the shared RG16F factor target:
//   R = the dynamic point-light occlusion (deferredlightshadow.fsh's `blocked`) -- blurred,
//   G = view-space z.
// (The sun/moon occlusion past the far map lives in its own target and is not softened in screen space.)
//
// G is passed through unchanged, so the second pass and the relight's depth-aware upsample keep the
// TRUE depth at each texel. The gaussian is additionally weighted down across depth discontinuities (bilateral on z),
// so a shadow does not bleed across a silhouette onto geometry at another depth -- only same-surface
// neighbours soften the edge, which is the penumbra.
//
// Taps land on exact texel centres (same-size half-res target, integer texel offsets), so the NEAREST
// factor buffer is read without interpolation.

uniform sampler2D shadowTex;
uniform vec2  uTexel;      // 1 / half-res size
uniform vec2  uDir;        // (1,0) horizontal pass, (0,1) vertical pass
uniform float uSigma;      // gaussian std-dev in half-res texels

// Compile-time loop bound. The effective width is the sigma; keep sigma <= ~RADIUS/2.3 or the gaussian
// tail is clipped and the edge stops being smooth. Raise this (and rebuild) for a wider maximum penumbra.
const int   RADIUS  = 8;

// The taps this frame actually needs: 3 sigma (beyond that a tap weighs under 1.1%), set by the CPU. A small
// softness then costs half the taps or fewer.
uniform int uRadius;
// Bilateral falloff across the RELATIVE view-depth difference (tolerance scales with distance, since
// half-float z coarsens far out) -- mirrors the relight's upsample so the two agree at silhouettes.
const float DEPTH_K = 24.0;

in  vec2 texcoord;
layout(location = 0) out vec4 outFactor;

void main(void)
{
    vec4  c    = texture(shadowTex, texcoord);
    float zc   = c.g;

    // Centre tap: gaussian weight exp(0) = 1.
    float sumR = c.r, wR = 1.0;

    float twoSigma2 = max(2.0 * uSigma * uSigma, 1e-6);
    float invRel = DEPTH_K / max(abs(zc), 1.0);

    for (int i = 1; i <= RADIUS; i++)
    {
        if (i > uRadius) break;
        float gR  = exp(-float(i * i) / twoSigma2);   // gaussian weight for offset i
        vec2  off = uDir * uTexel * float(i);

        vec4  p  = texture(shadowTex, texcoord + off);
        float bp = exp(-abs(p.g - zc) * invRel);
        sumR += p.r * gR * bp; wR += gR * bp;

        vec4  n  = texture(shadowTex, texcoord - off);
        float bn = exp(-abs(n.g - zc) * invRel);
        sumR += n.r * gR * bn; wR += gR * bn;
    }

    // Blur only the dynamic-shadow factor; carry depth through unchanged.
    outFactor = vec4(sumR / max(wR, 1e-4), zc, 0.0, 0.0);
}
