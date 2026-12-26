#version 330 core

// SheyderMod: Water SSR - separable Gaussian blur.
// A 1D 9-tap Gaussian, run twice by the renderer (horizontal then vertical), that
// softens the low-resolution reflection buffer. Taps are weighted by each texel's
// validity (alpha), so empty texels -- land, sky, water the gate never traced --
// contribute no colour, and the validity itself is renormalised over the taps that DID
// contribute instead of being averaged against the empty ones.
//
// That renormalisation is what makes the blur dilate. Without it the colour spreads
// outward correctly but the validity fades to zero towards an empty region, and since
// the composite multiplies its output alpha by this value, a fragment whose
// wave-distorted fetch lands near a shoreline or an occluder silhouette loses its
// reflection -- the empty band that follows the water's distortion. With every tap
// valid the weights sum to 1 and the result is identical to a plain Gaussian, so this
// only ever acts at the boundary with genuinely missing data.

uniform sampler2D ssrTex;
uniform vec2  ssr_blurDir;
uniform float ssr_blurScale;

in  vec2 texcoord;
out vec4 outColor;

const float W[5] = float[5](0.204, 0.179, 0.124, 0.067, 0.028);

// Whatever the gen pass wrote carries validity >= SKY_VALIDITY (0.25); only the texels it
// rejected outright are exactly 0. So this separates "no data" from "data", and it still
// holds on the second pass: the alpha below is either 0 or a mean of values >= 0.25.
const float VALID = 1e-4;

void main(void){
    // Not named 'step': that would shadow the built-in of the same name for the whole function.
    vec2 stepUv = ssr_blurDir * ssr_blurScale;

    vec4  c      = texture(ssrTex, texcoord);
    float aSum   = c.a * W[0];
    vec3  rSum   = c.rgb * c.a * W[0];
    float validW = c.a > VALID ? W[0] : 0.0;

    for (int i = 1; i < 5; i++){
        vec4 sp = texture(ssrTex, texcoord + stepUv * float(i));
        vec4 sm = texture(ssrTex, texcoord - stepUv * float(i));
        aSum   += (sp.a + sm.a) * W[i];
        rSum   += (sp.rgb * sp.a + sm.rgb * sm.a) * W[i];
        validW += (sp.a > VALID ? W[i] : 0.0) + (sm.a > VALID ? W[i] : 0.0);
    }

    // One guard covers both divisions. validW is a sum of the exact W constants, so it is
    // either 0.0 or at least W[4]; and it being non-zero means some tap passed VALID, which
    // puts aSum at or above W[4] * VALID. Neither quotient can blow up, and rSum / aSum stays
    // a weighted mean of the tap colours however small aSum gets.
    if (validW <= 0.0){ outColor = vec4(0.0); return; }
    outColor = vec4(rSum / aSum, aSum / validW);
}
