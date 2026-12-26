// SheyderMod: LUT colour grading (included into the engine final pass).
// Maps the finished display colour (after the mod composites, before the gameplay
// vignettes) through a 3D lookup table stored as a horizontal 2D strip: N tiles of
// N x N side by side (width N*N, height N); red runs along x inside a tile, green
// along y (row 0 = top of the PNG), the tile index is blue.
//
// A plain sampler2D on purpose: the engine's uniform regex does not see sampler3D,
// and an unassigned sampler3D would share unit 0 with primaryScene - two sampler
// types on one unit make the whole program invalid. Two bilinear taps plus one mix
// along blue cost the same filtering work as one trilinear 3D fetch.
//
// cg_lutParams = (N - 1, 1 / (N * N), 1 / N, N); written once per LUT load / shader
// reload, never per frame. cg_enabled = 0 (the initializer) after every recompile.

uniform sampler2D cg_lut;
uniform float     cg_enabled = 0.0;
uniform vec4      cg_lutParams;

vec3 cg_applyLut(vec3 color)
{
    if (cg_enabled < 0.5) return color;

    vec3  c     = clamp(color, 0.0, 1.0) * cg_lutParams.x;   // lattice coordinates 0..N-1
    float slice = min(floor(c.b), cg_lutParams.x - 1.0);     // lower blue tile, at most N-2
    float f     = c.b - slice;                               // toward the next tile (1 at the top)

    // +0.5 = texel centres: the bilinear footprint stays inside its tile and never
    // bleeds into the neighbouring blue slice.
    vec2 uv = vec2((c.r + 0.5 + slice * cg_lutParams.w) * cg_lutParams.y,
                   (c.g + 0.5) * cg_lutParams.z);

    vec3 lo = textureLod(cg_lut, uv, 0.0).rgb;
    vec3 hi = textureLod(cg_lut, vec2(uv.x + cg_lutParams.z, uv.y), 0.0).rgb;   // next tile: +N texels = +1/N
    return mix(lo, hi, f);
}
