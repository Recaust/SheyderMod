#version 330 core

// SheyderMod: Bloom - separable Gaussian blur.
// Widens the low-resolution bright-pass into a soft glow, run by the renderer as
// horizontal then vertical passes. The 9-tap Gaussian is collapsed to 5 bilinear taps,
// which requires linear filtering on the source buffer.

uniform sampler2D bloomTex;
uniform vec2      sm_blurDir;
uniform float     sm_blurScale;

in  vec2 texcoord;
out vec4 outColor;

const float WC     = 0.204;
const float WL[2]  = float[2](0.303,  0.095);
const float OFF[2] = float[2](1.4092, 3.2947);

void main(void)
{
    vec2 stepv = sm_blurDir * sm_blurScale;

    vec3 sum = texture(bloomTex, texcoord).rgb * WC;
    for (int i = 0; i < 2; i++)
    {
        vec2 o = stepv * OFF[i];
        sum += texture(bloomTex, texcoord + o).rgb * WL[i];
        sum += texture(bloomTex, texcoord - o).rgb * WL[i];
    }

    outColor = vec4(sum, 1.0);
}
