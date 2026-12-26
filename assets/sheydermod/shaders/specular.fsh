// SheyderMod: Specular sun highlight from a parallel R8 specular atlas, fragment include.
// The specular atlas mirrors the terrain atlas layout, so the fragment's existing uv also
// samples it; pages without data fall back to black, so non-specular pixels cost nothing.
// For specular pixels in direct sun it adds a Blinn-Phong highlight (fixed exponent),
// gated by the sun-only shadow factor and the normal-to-sun angle, faded by fog, tinted
// toward the surface hue, and fed into the bloom mask. Sun height, weather and master
// strength are folded into specularStrength on the CPU. All uniforms arrive at the program's
// diffuse bind (SpecularBindPatch); the deferred relight gets its own push.
//
// entityanimated.fsh and standard.fsh carry an inlined copy of sm_applySpecularValue (without the
// bloom mask) -- keep them in sync.

uniform sampler2D specularTex;
uniform float specularStrength;

// 1 while ANY glint can show this frame -- the sun's (specularStrength) or the lamps' (the deferred
// relight's dl_lampSpecular, on at night too). What reads the map for the lamps reads it behind this:
// the deferred fills here, and entityanimated/standard, which hand theirs to the relight.
uniform float sm_specMapOn;

uniform float sm_BloomScale;

uniform vec3 sm_eyeOffset;

const float SM_TINT = 0.5;

/// The hue of a colour: itself over its brightest channel.
vec3 sm_hue(vec3 c)
{
    return c / max(max(c.r, c.g), max(c.b, 1e-4));
}

/// What a glint adds to the bloom mask: its luminance, scaled.
float sm_bloomFeed(vec3 glint)
{
    return dot(glint, vec3(0.2126, 0.7152, 0.0722)) * sm_BloomScale;
}

void sm_applySpecularValue(inout vec3 color, inout float bloomMask, float specMap, vec3 albedo, vec3 N, vec3 wpos,
                           float shadowB, float fog)
{
    if (specMap <= 0.0) return;          // non-specular pixel
    if (fog >= 1.0)     return;          // fully fogged out

    float NdotL = max(dot(N, sunPosition), 0.0);
    if (NdotL <= 0.0) return;            // face away from the sun

    float shadowGate = smoothstep(0.7, 0.95, shadowB);
    if (shadowGate <= 0.0) return;       // shadowed/penumbra

    // wpos is render-origin-relative (origin = player feet), the camera sits at sm_eyeOffset.
    vec3 V = normalize(sm_eyeOffset - wpos);
    vec3 H = normalize(sunPosition + V);
    float NdotH = max(dot(N, H), 0.0);

    // pow(NdotH, 64) via repeated squaring (6 muls, no transcendental).
    float e = NdotH * NdotH;
    e *= e;
    e *= e;
    e *= e;
    e *= e;
    e *= e;

    float amount = e * smoothstep(0.0, 0.15, NdotL) * specMap * specularStrength * shadowGate * (1.0 - fog);

    // Tint the white glint halfway toward the albedo hue.
    vec3 glint = amount * mix(vec3(1.0), sm_hue(albedo), SM_TINT);
    color += glint;
    bloomMask += sm_bloomFeed(glint);
}

void sm_applySpecular(inout vec3 color, inout float bloomMask, vec2 sampleUv, vec3 albedo, vec3 N, vec3 wpos,
                      float shadowB, float fog)
{
    if (specularStrength <= 0.0) return;
    sm_applySpecularValue(color, bloomMask, texture(specularTex, sampleUv).r, albedo, N, wpos, shadowB, fog);
}
