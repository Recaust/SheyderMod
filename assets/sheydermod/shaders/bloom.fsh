#version 330 core

// SheyderMod: Bloom bright-pass (effect-masked).
// Downsamples the scene and an effect bloom mask (the glow buffer's blue channel, which
// only the SubSurface and Specular effects write) with a 4-tap bilinear box, then keeps
// scene colour in proportion to how far the mask rises above a threshold. Only effect-
// tagged pixels bloom; plain bright surfaces stay dark.

uniform sampler2D scene;
uniform sampler2D bloomMaskTex;
uniform float     sm_threshold;
uniform vec2      sm_srcTexel;

in  vec2 texcoord;
out vec4 outColor;

vec4 downsample(vec2 uv)
{
    vec2 t  = sm_srcTexel;
    vec2 o0 = uv + t;
    vec2 o1 = uv + vec2(-t.x,  t.y);
    vec2 o2 = uv + vec2( t.x, -t.y);
    vec2 o3 = uv - t;

    vec3 col = texture(scene, o0).rgb + texture(scene, o1).rgb
             + texture(scene, o2).rgb + texture(scene, o3).rgb;
    float mask = texture(bloomMaskTex, o0).b + texture(bloomMaskTex, o1).b
               + texture(bloomMaskTex, o2).b + texture(bloomMaskTex, o3).b;

    return vec4(col, mask) * 0.25;
}

void main(void)
{
    vec4 s = downsample(texcoord);

    float weight = max(s.a - sm_threshold, 0.0);

    outColor = vec4(s.rgb * weight, 1.0);
}
