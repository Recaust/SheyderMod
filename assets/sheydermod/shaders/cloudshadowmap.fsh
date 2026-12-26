#version 330 core

// SheyderMod: Cloud Shadows -- the cloud transmittance map, built once per frame before the relight.
//
// The engine's clouds (cloud render mode 1) are one box per 50-block tile. Its cloud map (FluffyClouds
// CloudRendererMap.TextureMap, one RGBA32F texel per tile) holds in .r the extinction per tile unit of path and in
// .b/.a the box's bottom and top, in tile units relative to the cloud deck; cloudvolumetric.fsh draws each tile as
// 1 - exp(-length * r). So the light that gets through along any ray is exp(-sum of r * chord length): exact, nothing
// to sample but the boxes the ray crosses.
//
// Each texel here is one ray toward the sun/moon, through the point where it crosses the deck's height. All rays are
// parallel, so a receiver anywhere below the clouds finds its own by sliding along the light direction up to that
// height (cloudshadow.fsh). The texel lattice is fixed to the cloud tiles (a whole number of texels per tile, the
// origin on that lattice), so wind and camera motion move the map without re-sampling it; and for any light off the
// zenith the chord through a box changes continuously as the ray slides across its edge -- soft edges for free.
//
// Everything is in cloud-grid units (tiles): grid coordinate g covers texel floor(g) of the cloud map, heights are
// relative to the deck.

uniform sampler2D cs_cloudMap;
uniform vec2  cs_origin;   // the map's lower corner, grid units
uniform float cs_span;     // the map's edge length, grid units
uniform vec2  cs_shear;    // light direction xz / y: horizontal tiles per tile of height
uniform float cs_invLy;    // 1 / light direction y: path length per unit of height
uniform float cs_yMin;     // lowest box bottom, tiles above the deck (negative: below it)
uniform float cs_yMax;     // highest box top

in vec2 texcoord;

layout(location = 0) out vec4 outColor;

// Upper bound on tile columns per ray. A ray crosses |shear| * (yMax - yMin) columns: a few for an ordinary sun, ~60
// for a towering cumulonimbus under a sun 10 degrees up; past that the light is at the horizon and the shadows have
// faded with it.
const int CS_MAX_STEPS = 96;

// Optical depth past which nothing measurable gets through (e^-12).
const float CS_OPAQUE = 12.0;

/// One axis of the DDA, parameterised by height: the column step, the height at which the ray leaves the current
/// column (from height y, at grid coordinate g in column cell), and how much more height each further column takes.
/// An axis the ray does not move along never decides (1e30).
void csAxis(float shear, float g, int cell, float y, out int stepDir, out float yNext, out float yDelta)
{
    stepDir = 0;
    yNext   = 1e30;
    yDelta  = 1e30;
    if (shear > 1e-6)
    {
        stepDir = 1;
        yDelta  = 1.0 / shear;
        yNext   = y + (float(cell + 1) - g) * yDelta;
    }
    else if (shear < -1e-6)
    {
        stepDir = -1;
        yDelta  = -1.0 / shear;
        yNext   = y + (g - float(cell)) * yDelta;
    }
}

void main(void)
{
    // Where this texel's ray crosses the deck height, and where it starts: at the lowest box bottom.
    vec2 q = cs_origin + texcoord * cs_span;
    float y = cs_yMin;
    vec2  g = q + cs_shear * y;

    ivec2 size = textureSize(cs_cloudMap, 0);
    ivec2 cell = ivec2(floor(g));

    ivec2 stepDir;
    vec2  yNext, yDelta;
    csAxis(cs_shear.x, g.x, cell.x, y, stepDir.x, yNext.x, yDelta.x);
    csAxis(cs_shear.y, g.y, cell.y, y, stepDir.y, yNext.y, yDelta.y);

    float tau    = 0.0;                    // optical depth along the HEIGHT: sum of r * (height inside the box)
    float tauMax = CS_OPAQUE / cs_invLy;   // the same bound in those units

    for (int i = 0; i < CS_MAX_STEPS; i++)
    {
        float yExit = min(min(yNext.x, yNext.y), cs_yMax);

        if (all(greaterThanEqual(cell, ivec2(0))) && all(lessThan(cell, size)))
        {
            vec4 tile = texelFetch(cs_cloudMap, cell, 0);
            if (tile.r > 0.0)
            {
                float lo = tile.b;
                float hi = tile.a;
                // cloudmap.fsh takes pow(thickness - 0.1, 2.0), undefined below a thickness of 0.1: where the driver
                // made a NaN of it, take the box that height would have had -- the flat 25-block slab.
                if (isnan(lo) || isnan(hi)) { lo = -0.25; hi = 0.25; }
                float inside = min(yExit, hi) - max(y, lo);
                if (inside > 0.0) tau += tile.r * inside;
            }
        }
        // Outside the cloud map there is no cloud (the engine fades its outer ring to nothing anyway), and a ray
        // heading away from it never comes back.
        else if ((cell.x < 0 && stepDir.x <= 0) || (cell.x >= size.x && stepDir.x >= 0)
              || (cell.y < 0 && stepDir.y <= 0) || (cell.y >= size.y && stepDir.y >= 0))
        {
            break;
        }

        if (yExit >= cs_yMax || tau > tauMax) break;

        y = yExit;
        if (yNext.x < yNext.y) { cell.x += stepDir.x; yNext.x += yDelta.x; }
        else                   { cell.y += stepDir.y; yNext.y += yDelta.y; }
    }

    // Height to path length: the ray climbs light.y per unit of path.
    outColor = vec4(exp(-tau * cs_invLy), 0.0, 0.0, 1.0);
}
