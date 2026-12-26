// SheyderMod: Shadow Color (fragment include) -- shared by the deferred relight (terrain) and the instanced
// shader (the mechanical power network), so both tint their shadows alike.
//
// Where the sun is blocked, the light that is left is sky light, so the shadow takes the sky's hue: the colour is
// multiplied toward sc_tint by how far the engine darkened the pixel for want of sun. sc_tint is built on the CPU
// (ShadowColorFeature): the sky hue over the engine's ambient light hue, scaled by strength, sun height and weather,
// luminance-neutral. sc_on = 0: nothing. sc_debug = 1: the per-pixel weight is painted as grey. Declared outside the
// quality gate so the push never meets a missing uniform; only read with shadow maps (below that there is no sun
// shadow term, and the deferred fills write no block brightness).

uniform int  sc_on;
uniform vec3 sc_tint;
uniform int  sc_debug;

#if SHADOWQUALITY > 0
// How much of the shadow colour a pixel takes, 0..1:
//   shade    -- how far the engine darkened it for want of sun: the cast shadow (sunShade, block light NOT
//               folded in) or the face turned from the sun (nbShade), whichever is darker. 0.95 is where the
//               engine counts a face as fully lit (its sky boost for up-facing faces), 0.5 a full shadow.
//   skyShare -- the share of the pixel's light that is sky light at all. The block brightness is
//               max(glow, point, block) - sun/2 (fogandlight.vsh); where block light outshines the sky,
//               sun = 2 * (mean - blockBright), i.e. a share of 2 * (1 - blockBright / mean); where the sky
//               outshines it, that reads >= 1. Keeps caves lit only by the minimum brightness grey.
//   the last term takes the tint off a lamp's, torch's or glowing block's own light directly.
float sc_weight(float sunShade, float nbShade, float lightMean, float blockBright)
{
    float shade    = clamp((0.95 - min(sunShade, nbShade)) / 0.45, 0.0, 1.0);
    float skyShare = clamp(2.0 * (1.0 - blockBright / max(lightMean, 1e-3)), 0.0, 1.0);
    return shade * skyShare * (1.0 - clamp(2.0 * blockBright, 0.0, 1.0));
}

/// Tints a lit albedo (albedo x vertex light, before the shadow darkens it) toward the sky hue by its sc_weight, and
/// returns that weight for the debug view (0 while both are off -- nothing is computed then).
float sc_apply(inout vec3 litAlbedo, float sunShade, float nbShade, float lightMean, float blockBright)
{
    float w = 0.0;
    if (sc_on > 0 || sc_debug > 0) {
        w = sc_weight(sunShade, nbShade, lightMean, blockBright);
        if (sc_on > 0) litAlbedo *= mix(vec3(1.0), sc_tint, w);
    }
    return w;
}
#endif
