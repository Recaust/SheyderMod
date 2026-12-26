#version 330 core

// SheyderMod: GTAO bilateral blur (separable, depth-aware).
// Denoises the raw GTAO with a small separable blur (horizontal then vertical). The GTAO pass
// packs view-space depth 16-bit into the AO buffer's .g/.b channels, so each tap yields BOTH the
// neighbour's occlusion (.r) and its depth in a single fetch -- no separate gPosition sample --
// which halves this pass's texture bandwidth. Taps are weighted down across depth
// discontinuities so occlusion does not bleed across silhouettes. The center's packed depth is
// passed through unchanged so the second (vertical) pass weights against the same scene depth
// (harmless in the final pass -- final.fsh reads only .r).

uniform sampler2D aoTex;
uniform vec2      uTexel;
uniform vec2      uDir;

// Radius 3 (7-tap separable, 7x7 effective after H+V). GTAO samples few noise-rotated
// directions per pixel and leans on this bilateral reconstruction to pool neighbours' rotations
// (Jimenez GTAO spatial gathering); a wider footprint recovers more effective directions.
const int   RADIUS    = 3;
const float DEPTH_K   = 4.0;
const float Z_ENC_FAR = 64.0;   // must match gtao.fsh's Z_ENC_FAR

in  vec2 texcoord;
out vec4 outColor;

// Unpack a 16-bit value stored across two 8-bit channels (inverse of gtao.fsh pack16). Taps land
// on exact texel centres, so the value round-trips exactly despite the buffer's LINEAR filter.
float unpack16(vec2 c)
{
    return (c.x * 255.0 * 256.0 + c.y * 255.0) / 65535.0;
}

void main(void)
{
    vec4  cc   = texture(aoTex, texcoord);
    float zc   = unpack16(cc.gb) * Z_ENC_FAR;   // center view depth (blocks)
    float sum  = cc.r;
    float wsum = 1.0;

    // Packed depth is always finite (pack16 clamps), so no NaN guard is needed here: the moon
    // quad's garbage depth was neutralised in the GTAO pass (encoded as far), not carried in.
    for (int i = 1; i <= RADIUS; i++)
    {
        vec2  off = uDir * uTexel * float(i);
        float sw  = 1.0 - 0.2 * float(i);

        vec4  cp = texture(aoTex, texcoord + off);
        float wp = sw * exp(-abs(unpack16(cp.gb) * Z_ENC_FAR - zc) * DEPTH_K);
        sum  += cp.r * wp;
        wsum += wp;

        vec4  cn = texture(aoTex, texcoord - off);
        float wn = sw * exp(-abs(unpack16(cn.gb) * Z_ENC_FAR - zc) * DEPTH_K);
        sum  += cn.r * wn;
        wsum += wn;
    }

    float ao = sum / max(wsum, 1e-4);

    // Blur only .r; pass the center's packed depth through so the vertical pass can reuse it.
    outColor = vec4(ao, cc.g, cc.b, 1.0);
}
