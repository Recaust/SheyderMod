#version 330 core

// SheyderMod: GodRays - cheap separable Gaussian over the god-ray result (half resolution), run as
// a horizontal then a vertical pass. Smooths the march's dither noise and step artefacts. 9-tap
// Gaussian collapsed to 5 bilinear taps (needs linear filtering on the source).
//
//   gr_blurDir    one texel along the pass direction: (1/width, 0) or (0, 1/height)
//   gr_blurScale  tap spacing multiplier (the Blur setting)

uniform sampler2D srcTex;
uniform vec2      gr_blurDir;
uniform float     gr_blurScale;

in  vec2 texcoord;
out vec4 outColor;

const float WC     = 0.204;
const float WL[2]  = float[2](0.303,  0.095);
const float OFF[2] = float[2](1.4092, 3.2947);

void main(void)
{
    vec2 stepv = gr_blurDir * gr_blurScale;
    vec3 sum = texture(srcTex, texcoord).rgb * WC;
    for (int i = 0; i < 2; i++)
    {
        vec2 o = stepv * OFF[i];
        sum += texture(srcTex, texcoord + o).rgb * WL[i];
        sum += texture(srcTex, texcoord - o).rgb * WL[i];
    }
    outColor = vec4(sum, 1.0);
}
