// SheyderMod: Lens flare (vertex stage). Forwards the sun screen position and an
// in-front flag, and computes a per-frame sun-visibility value once for
// lensflare.fsh to consume. Visibility is the product of three independent gates:
//   - the scene luma at the sun's projected pixel: scattered clouds, fog and haze
//     darken it, so the flare fades smoothly behind weather;
//   - the engine's sun-disc occlusion query (SunSpecularIntensity -> lf_SunOcclusion),
//     which is 0 while terrain or objects cover the sun. Without it, any surface
//     bright enough at the sun's screen position passed the luma test and faked a
//     flare; the query is depth-based, so surface brightness cannot fool it.
//     Clouds render after that query, so they never zero it;
//   - the cloud/fog density fade (lf_CloudFade): an overcast sky stays bright, so
//     the luma gate alone leaks a ghost flare through solid cloud cover. The CPU
//     side mirrors the engine's own sun-graying factor (calcSunColor) here, so the
//     flare disappears exactly when the engine grays out the sun disc.

uniform sampler2D primaryScene;

// Engine sun-disc occlusion query result [0,1] (ShaderUniforms.SunSpecularIntensity).
// Defaults to 1 so a missing write degrades to the old luma-only behaviour.
uniform float lf_SunOcclusion = 1.0;

// Cloud/fog fade [0 = sun fully behind clouds, 1 = clear sky], inverted engine
// sun-graying factor. Defaults to 1 so a missing write degrades to clear-sky behaviour.
uniform float lf_CloudFade = 1.0;

flat out vec3  lf_sunPosScreen;
flat out float lf_sunInFront;
flat out float lf_sunVisible;

void lf_forward(vec3 sunPosScreenIn, vec3 sunPos3dIn, vec3 playerViewVector) {
    lf_sunPosScreen = sunPosScreenIn;

    lf_sunInFront   = step(0.0, dot(sunPos3dIn, playerViewVector));

    vec2  lf_sunUV    = clamp(sunPosScreenIn.xy * 0.5 + 0.5, vec2(0.0), vec2(1.0));
    vec3  lf_sunPixel = textureLod(primaryScene, lf_sunUV, 0.0).rgb;
    float lf_sunLuma  = dot(lf_sunPixel, vec3(0.2126, 0.7152, 0.0722));

    const float lf_thr = 1.0;
    lf_sunVisible = smoothstep(lf_thr * 0.6, lf_thr, lf_sunLuma)
                  * smoothstep(0.02, 0.3, lf_SunOcclusion)
                  * lf_CloudFade;
}
