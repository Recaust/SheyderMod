// SheyderMod: Volumetric fog - composite (included into the engine final pass).
// Bilinearly upscales the half-resolution scatter buffer (rgb = in-scatter S, a = transmittance
// T), applies a depth-aware (bilateral) 3x3 tent blur to smooth away raymarch step structure, and
// composes scene * T + S on the post-colour-grade scene. Gated off by vf_Enabled; pixels with no
// fog within the blur's reach skip the blur.

uniform sampler2D vfScatterTex;
uniform sampler2D vfDepthTex;      // full-res scene depth: this pixel's own (centre weight, sky test)
uniform sampler2D vfDepthMipTex;   // the scatter pass's half-res scene depth, mip-mapped like vfScatterTex
uniform float     vf_Enabled = 0.0;

// Blur radius in HALF-res texels (the scatter buffer's own grid), 0 = no blur taps at all.
// This used to be a hard-coded 0.5, i.e. a quarter of a FULL-res texel - inside the bilinear
// footprint the upscale already covers, so the blur did next to nothing. Values at or above 1
// actually reach neighbouring scatter texels.
uniform float vf_BlurRadius = 5.0;

// The blur's per-frame constants, resolved on the CPU -- this runs at full resolution, where per-pixel
// arithmetic adds up:
//   vf_BlurTexel    the tap spacing in uv (radius / scatter buffer size)
//   vf_BlurLod      the taps' mip level, log2(max(radius, 1))
//   vf_BlurEnvLod   the level one read of which answers for the whole kernel (see the early-out below)
//   vf_ScatterSize  the scatter buffer's size in texels
uniform vec2  vf_BlurTexel   = vec2(0.0);
uniform float vf_BlurLod     = 0.0;
uniform float vf_BlurEnvLod  = 3.0;
uniform vec2  vf_ScatterSize = vec2(1.0);

const float VF_BLEED_REJECT = 50.0;

// The scatter pass's mark for a sky texel that holds room fog (see vfscatter.fsh, same literal).
const float VF_ROOM_SKY_DEPTH = 0.99999994;

float vf_depthWeight(float sd, float cd) { return exp(-abs(sd - cd) * VF_BLEED_REJECT); }

// One blur tap: S and T are both linear in the medium, so they are filtered together with the
// same weight. The depth term keeps the fog of a near silhouette from bleeding into the
// background and back. Every texel holds a valid (S, T) pair now -- sky texels carry the
// closed-form sky fog and "no medium" is (0, 0, 0, 1) -- so no validity renormalisation is needed.
// The tap's depth is the scatter pass's own, read at the same uv and lod: the depth averaged over
// the very box the scatter tap averages, from a texture a fraction of the screen's size -- where it
// used to be one full-res depth texel per tap, eight scattered fetches into the depth buffer per pixel.
void vf_tap(inout vec4 acc, inout float tw, vec2 uv, vec2 o, float cd, float w0, float lod) {
    vec4  s  = textureLod(vfScatterTex, uv + o, lod);
    float sd = textureLod(vfDepthMipTex, uv + o, lod).r;
    float w  = w0 * vf_depthWeight(sd, cd);
    acc += s * w;
    tw  += w;
}

vec3 vf_compositeVolumetric(vec3 sceneColor, vec2 uv) {
    if (vf_Enabled < 0.5) return sceneColor;

    // Nothing to compose: no fog anywhere a blur tap reaches. A mip texel averages S >= 0 and T <= 1, so it
    // is exactly (0, 0, 0, 1) only if every half-res texel under it is -- one bilinear read at a level
    // coarse enough to cover the whole kernel answers for all of its taps (vf_BlurEnvLod: a tap at offset R
    // reads level floor(log2 R) + 1 at the coarsest, touching texels up to R + 1.5 x that level's texel size
    // away; a bilinear read at level L covers at least half a level-L texel round uv). The result is the
    // full path's with no fog (scene x 1 + 0, clamped alike), without its 17 reads -- wherever the air in
    // view holds no lit fog, which is most of the screen when only the room fog is on. Should the driver's
    // mip filter round an average of 1.0 below 1, the check only fails to skip.
    vec4 vf_env = textureLod(vfScatterTex, uv, vf_BlurEnvLod);
    if (vf_env.a >= 1.0 && max(vf_env.r, max(vf_env.g, vf_env.b)) <= 0.0) return min(sceneColor, vec3(1.0));

    vec4 f = texture(vfScatterTex, uv);

    float cd = texture(vfDepthTex, uv).r;

    // Cleared depth = sky: it skips the 18 blur taps (a saving; its fog is faint). Not where the scatter
    // pass marked a ray through a room box -- room fog in front of a window or rooflight that shows the
    // sky (glass writes no depth) -- which is blurred like room fog in front of a wall: one exact texel
    // read, sky pixels only. If the sky ever writes depth the skip simply never triggers - only the saving
    // is lost.
    bool vf_blur = cd < 1.0 || texelFetch(vfDepthMipTex, ivec2(uv * vf_ScatterSize), 0).r == VF_ROOM_SKY_DEPTH;
    if (vf_BlurRadius > 0.0 && vf_blur) {
        // 3x3 tent (centre 4, axial 2, diagonal 1) over the half-res grid, read from the scatter
        // buffer's MIP CHAIN. Nine taps spaced vf_BlurRadius texels apart would leave gaps between
        // them once the radius grows past ~2 - the result stops getting smoother and starts
        // getting blotchy. Taking each tap at lod = log2(radius) makes it average a box the same
        // size as the spacing, so the kernel stays gapless at any radius and the tap count never
        // has to grow. Skipped entirely at radius 0 (uniform branch), which leaves the raw
        // bilinear upscale. Spacing and level come from the CPU (vf_BlurTexel, vf_BlurLod).
        vec2  texel = vf_BlurTexel;
        float lod   = vf_BlurLod;

        // The centre tap at its full weight: its depth is this pixel's own (cd), so its depth weight is
        // exactly 1 -- as it always was.
        vec4  acc = textureLod(vfScatterTex, uv, lod) * 4.0;
        float tw  = 4.0;

        vf_tap(acc, tw, uv, vec2( texel.x, 0.0), cd, 2.0, lod);
        vf_tap(acc, tw, uv, vec2(-texel.x, 0.0), cd, 2.0, lod);
        vf_tap(acc, tw, uv, vec2(0.0,  texel.y), cd, 2.0, lod);
        vf_tap(acc, tw, uv, vec2(0.0, -texel.y), cd, 2.0, lod);
        vf_tap(acc, tw, uv, vec2( texel.x,  texel.y), cd, 1.0, lod);
        vf_tap(acc, tw, uv, vec2(-texel.x,  texel.y), cd, 1.0, lod);
        vf_tap(acc, tw, uv, vec2( texel.x, -texel.y), cd, 1.0, lod);
        vf_tap(acc, tw, uv, vec2(-texel.x, -texel.y), cd, 1.0, lod);

        // The centre tap's depth weight is 1, so tw >= 4; the guard is only for safety.
        f = acc / max(tw, 1e-4);
    }

    // T <= 1 and S <= light * (1 - T): the result moves toward the fog light, it cannot pile up
    // the way the old additive composite did, so no highlight protection is needed. The clamp
    // only catches a fog light above 1 (the phase function peaks well above 1 toward the sun).
    return min(sceneColor * f.a + f.rgb, vec3(1.0));
}
