// SheyderMod: Lens flare (fragment stage, included into the engine final pass).
// Adds two additive elements around the sun: a warm anamorphic horizontal streak
// through the sun position, and a soft tint blob mirrored on the opposite side of
// the screen whose colour shifts warm -> green -> blue toward the edges. The whole
// effect scales with distance from the sun and is gated by the per-frame sun
// visibility from lensflare.vsh (scene luma at the sun pixel x the engine's
// depth-based sun-disc occlusion query x the cloud/fog density fade); applied
// after colour grading.

// Initializers mirror the LensFlareConfig defaults so a lost static-uniform write
// (e.g. engine program recreation without a ReloadShader event) degrades to the
// intended default look instead of an overlong, overbright streak.
uniform float lf_Intensity        = 0.0;
uniform float lf_Brightness       = 0.3;
uniform float lf_StreakBrightness = 0.6;
uniform float lf_PointBrightness  = 1.2;
uniform float lf_StreakLen        = 0.3;
uniform vec3  lf_TintCenter       = vec3(1.00, 0.70, 0.35);
uniform vec3  lf_TintMid          = vec3(0.30, 0.85, 0.40);
uniform vec3  lf_TintEdge         = vec3(0.20, 0.50, 0.95);
uniform float lf_ColorMid1        = 0.40;
uniform float lf_ColorMid2        = 0.75;

flat in vec3  lf_sunPosScreen;
flat in float lf_sunInFront;
flat in float lf_sunVisible;

float lf_aspect() {
    return invFrameSize.y > 0.0 ? invFrameSize.y / max(invFrameSize.x, 1e-6) : 1.0;
}

float lf_streak(vec2 p, vec2 c, float wH, float wV) {

    vec2 d = p - c;
    return exp(-((d.x * d.x) / (wH * wH) + (d.y * d.y) / (wV * wV)));
}

vec3 lf_tintAtEdge(float edge) {
    float m1 = clamp(lf_ColorMid1, 0.0, 1.0);
    float m2 = clamp(max(lf_ColorMid2, m1 + 0.001), 0.0, 1.0);
    vec3 c1 = mix(lf_TintCenter, lf_TintMid,  smoothstep(0.0, m1, edge));
    vec3 c2 = mix(c1,            lf_TintEdge, smoothstep(m1,  m2, edge));
    return c2;
}

vec3 lf_compose(vec2 ndc, vec2 sun) {

    float edgeFactor = clamp(length(sun) / 1.4142, 0.0, 1.0);

    float centerWeight = 1.0 - edgeFactor;

    float aspect = lf_aspect();
    vec3  result = vec3(0.0);

    float hW = mix(1.50, 0.55, edgeFactor) * max(0.05, lf_StreakLen);
    float vW = mix(0.011, 0.038, edgeFactor);
    float sR = lf_streak(ndc, sun, hW * 1.15, vW * 1.20);
    float sG = lf_streak(ndc, sun, hW * 1.00, vW * 1.00);
    float sB = lf_streak(ndc, sun, hW * 0.85, vW * 0.85);
    result += vec3(sR, sG, sB) * lf_TintCenter * max(0.0, lf_StreakBrightness);

    vec2  pointPos    = -sun;
    float pointRadius = mix(0.10, 0.45, edgeFactor);
    vec2  td          = (ndc - pointPos) * vec2(aspect, 1.0);
    float tintDist2   = dot(td, td);
    float tint        = exp(-tintDist2 / (pointRadius * pointRadius));
    vec3  pointCol    = lf_tintAtEdge(edgeFactor);
    result += tint * pointCol * max(0.0, lf_PointBrightness);

    float onScreen = 1.0 - smoothstep(1.2, 1.6, length(sun));
    result *= onScreen;

    result *= centerWeight;

    return result * lf_Brightness;
}

vec3 lf_apply(vec3 sceneColor) {

    float gate = lf_Intensity * lf_sunInFront * lf_sunVisible;
    if (gate <= 0.001) return sceneColor;

    vec2 sun = clamp(lf_sunPosScreen.xy, vec2(-10.0), vec2(10.0));
    vec2 ndc = texCoord * 2.0 - 1.0;

    return sceneColor + lf_compose(ndc, sun) * gate;
}
