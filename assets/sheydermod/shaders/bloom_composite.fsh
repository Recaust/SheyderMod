// SheyderMod: Bloom composite (included into the engine final pass).
// Adds the blurred half-resolution bright-pass buffer to the post-colour-grade scene
// (with a free bilinear upscale). Gated by sm_bloomEnabled; sm_bloomOverride tells the
// engine's vanilla bloom block to step aside so the two never composite together.

uniform sampler2D sm_bloomTex;
uniform float     sm_bloomEnabled   = 0.0;
uniform float     sm_bloomOverride  = 0.0;
uniform float     sm_bloomIntensity = 1.0;

vec3 sm_applyBloom(vec3 sceneColor, vec2 uv)
{
    if (sm_bloomEnabled < 0.5) return sceneColor;
    vec3 b = texture(sm_bloomTex, uv).rgb;
    return sceneColor + b * sm_bloomIntensity;
}
