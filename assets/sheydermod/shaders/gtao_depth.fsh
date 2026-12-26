#version 330 core

// SheyderMod: GTAO depth pre-pass (Tier 4 depth-only marching).
// Downsamples the engine's fat view-space G-buffer to a compact half-res buffer the GTAO march
// reads once per tap, instead of the full-res RGBA16F position (+ normal) it sampled per tap
// before. View depth is packed 16-bit into .r/.g (normalised over Z_ENC_FAR) and the foliage
// caster flag is kept in .b. Sky / invalid / NaN (moon quad) encode as depth 0 so the march
// rejects them. This turns each march tap from ~16 bytes (two RGBA16F fetches) into one 4-byte
// RGBA8 texel AND shrinks the marched working set ~8x (half-res, quarter the bytes) -- the real
// win is cache locality, since the march is texture-bandwidth bound, not ALU bound.
//
// Depth is point-sampled (snapped to one full-res texel per half-res output texel) rather than
// bilinearly averaged, so a half-res texel straddling a silhouette does not become a phantom
// mid-depth occluder. gPosition stores view-space position; -z is the positive view depth.
//
// Second output, the CENTRE data of the same texel: the view normal (xyz) and the position's .w
// (the fog/glow/murkiness attenuation), both exact 16F copies. The GTAO pass reads its centre pixel
// from here and from the packed depth instead of fetching the full-res normal + position again --
// it snaps to this very texel, so it is the same data, and a half-res pass that point-samples a
// full-res target still pulls nearly every cache line of it (the textures are tiled), so that second
// fetch cost a whole full-res read of both.

uniform sampler2D gPosition;
uniform sampler2D gNormal;

const float Z_ENC_FAR = 64.0;   // must match gtao.fsh's Z_ENC_FAR

in  vec2 texcoord;
layout(location = 0) out vec4 outColor;
layout(location = 1) out vec4 outCentre;

// Pack a [0,1] value into two 8-bit channels (16-bit). The march samples this buffer at exact
// texel centres, so the RGBA8 store round-trips hi/lo exactly (no filtering interpolation).
vec2 pack16(float v)
{
    v = clamp(v, 0.0, 1.0);
    float x  = v * 65535.0;
    float hi = floor(x / 256.0);
    return vec2(hi / 255.0, (x - hi * 256.0) / 255.0);
}

void main(void)
{
    vec2 fullSize = vec2(textureSize(gPosition, 0));
    vec2 uvS      = (floor(texcoord * fullSize) + 0.5) / fullSize;

    vec4  pos = texture(gPosition, uvS);
    vec4  nrm = texture(gNormal, uvS);

    float viewDepth = -pos.z;
    // Sky / invalid / NaN -> depth 0 (NaN fails the > test), which the march rejects.
    float encZ = (viewDepth > 1e-3) ? clamp(viewDepth / Z_ENC_FAR, 0.0, 1.0) : 0.0;
    float flag = clamp(nrm.w, 0.0, 1.0);

    vec2 z = pack16(encZ);
    outColor  = vec4(z.x, z.y, flag, 1.0);
    outCentre = vec4(nrm.xyz, pos.w);
}
