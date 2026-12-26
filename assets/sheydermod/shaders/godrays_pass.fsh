#version 330 core

// SheyderMod: GodRays - the god-ray pass at the engine's god-ray buffer resolution (half res). It
// renders straight into that buffer, or into the renderer's own one when the Blur setting smooths
// it into the buffer afterwards (godrays_blur). The vanilla final.fsh adds the buffer before the
// colour grade (color += godrayParts, then min 1).
//
// The rays are a port of SIsilicon's Godot God Rays Plugin (GodRays.tres, directional light):
// every pixel marches gr_samples steps in screen space toward the sun's screen position. At each
// step the sun is "seen" when the view direction through that point lies within the light size
// (x 90 degrees) of the sun -- smooth angular falloff -- and no geometry is there (scene depth;
// off-screen counts as open sky). The mean is squared (the plugin's Attenuation, fixed at 2) and
// scaled by the exposure, the plugin's facing weight dot(view centre, sun)^2 and SheyderMod's gates
// (all folded into gr_rayNorm on the CPU). A per-pixel random start offset of up to one step (the
// plugin's Dither Amount, fixed at 1) trades step aliasing for noise.
// Changes from the plugin: view rays from (1/P00, 1/P11) stepped linearly instead of an inverse
// projection per step; steps outside the sun mask skip the acos and the depth tap; the dither
// value comes straight from the hash (the plugin feeds the hash through a Park-Miller step);
// smoothstep(1, 0, x) written as 1 - smoothstep(0, 1, x) (reversed edges are undefined in GLSL);
// sky = cleared depth instead of a linear-depth vs far-plane test; no PCF5 (the renderer smooths
// the result with a cheap Gaussian instead, godrays_blur).
// SheyderMod's look changes, to match vanilla: the rays carry the colour of the open sky they
// pass (the scene colour at every lit step, weighted like the light) instead of a light colour,
// so they tint the edges of trees and terrain with the sky's blue like vanilla's radial blur
// does; and they fade out with the distance from the sun ((1 - d / radius)^2, d in screen
// heights) so they stay around it.
//
// Added on top, from vanilla godrays.fsh: its whole sum of masked sky colour (scene x glow.g -- the
// mask the engine's sky shader writes, and darkens the sky by, while the god-ray setting is on;
// strongest high up and toward the sun, 0 on geometry and clouds):
//   - its first sample, the pixel's own masked sky colour at weight 1 (the sky glow, gr_skyGlow),
//   - its march: the same source along VANILLA'S OWN PATH (sampled on the clamped screen like
//     vanilla) at vanilla's weights -- one short step, then steps ramping from short to long over
//     its n samples, every step at most 0.005 UV. That path ends well before the sun (at ~0.6 of
//     the way looking toward it, less far from it), so the tint reaches geometry only near open
//     sky and fades out further down; a march all the way to the sun tints the whole ground blue.
//     Our gr_samples steps sample that path stratified over vanilla's sample index (closed form,
//     same dither as the rays), each at the summed weight of the vanilla samples it stands for
//     (gr_hazeScale / gr_hazeDecay / gr_hazeKStep / gr_hazeStep, from vanilla's intensity formula
//     on the CPU). Sky colour reaching pixels whose line toward the sun crosses open sky -- this is
//     vanilla's blue tint,
// together under vanilla's guard against one white blob.
//
// Godot God Rays Plugin: https://github.com/SIsilicon/Godot-God-Rays-Plugin
// MIT License
// Copyright (c) 2020 Roujel Williams
// Permission is hereby granted, free of charge, to any person obtaining a copy of this software
// and associated documentation files (the "Software"), to deal in the Software without
// restriction, including without limitation the rights to use, copy, modify, merge, publish,
// distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the
// Software is furnished to do so, subject to the following conditions:
// The above copyright notice and this permission notice shall be included in all copies or
// substantial portions of the Software.
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING
// BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
// NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
// DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

uniform sampler2D scene;
uniform sampler2D glowTex;
uniform sampler2D depthTex;

uniform vec2  gr_sunUV;        // sun direction projected to screen UV (vanilla's clamp: +-10 NDC)
uniform vec3  gr_sunView;      // sun direction in view space (unit)
uniform vec2  gr_invProj;      // (1 / P00, 1 / P11): NDC -> view-space ray slope
uniform float gr_cosMax;       // cos(light size x 90 deg): steps at or beyond it see no sun
uniform float gr_invAngle;     // 1 / (light size x 90 deg in radians)
uniform int   gr_samples;
uniform float gr_rayNorm;      // exposure x facing^2 x gates / samples^2 (0 = no rays)
uniform float gr_aspect;       // width / height
uniform float gr_invRadius;    // 1 / visible range around the sun in screen heights
uniform float gr_skyGlow;      // vanilla's first sample weight (1 = vanilla)
uniform float gr_hazeScale;    // vanilla's first march weight x gr_hazeKStep x Blue tint x envelope (0 = no tint)
uniform float gr_hazeDecay;    // vanilla's weight decay over one of our steps (0.9985 ^ gr_hazeKStep)
uniform float gr_hazeKStep;    // vanilla samples per step (n / gr_samples)
uniform vec3  gr_hazeStep;     // vanilla's step model: (i / 200, i / 64, 1 / (2 n)) -- short, long, ramp
uniform float gr_marchSign;    // +1 toward the sun's screen point, -1 away (sun behind the camera)

const float MAX_MARCH_UV     = 1.0;     // rays: longest line toward the sun
const float VANILLA_MAX_STEP = 0.005;   // vanilla's clampDeltas: longest step of its march

in  vec2 texcoord;
out vec4 outColor;

uint hash(uint x)
{
    x = ((x >> 16u) ^ x) * 73244475u;
    x = ((x >> 16u) ^ x) * 73244475u;
    x = (x >> 16u) ^ x;
    return x;
}

void main(void)
{
    // Vanilla's first sample: the pixel's own masked sky colour (the sky glow).
    vec3 vanilla = texture(scene, texcoord).rgb * texture(glowTex, texcoord).g * gr_skyGlow;

    // Godot god rays, faded out with the distance from the sun.
    vec2  dSun = (texcoord - gr_sunUV) * vec2(gr_aspect, 1.0);
    float fade = clamp(1.0 - length(dSun) * gr_invRadius, 0.0, 1.0);
    fade *= fade;

    bool doRays = gr_rayNorm > 0.0 && fade > 0.0;
    bool doHaze = gr_hazeScale > 0.0;

    vec3 rays = vec3(0.0);
    if (doRays || doHaze)
    {
        float xi = float(hash(uint(gl_FragCoord.x) + uint(gl_FragCoord.y) * 65536u) & 65535u) / 65535.0;

        // Toward the sun's screen point (away from it while the sun is behind the camera, where
        // the point is the anti-sun's -- vanilla's direction flip).
        vec2  toSun = (gr_sunUV - texcoord) * gr_marchSign;
        float dist  = length(toSun);

        // Rays: the plugin's even steps over the line, capped at MAX_MARCH_UV so an off-screen sun
        // cannot stretch them across the whole screen. With the rays on, the sun is on screen and
        // the cap rarely bites.
        vec2 v = toSun;
        if (dist > MAX_MARCH_UV) v *= MAX_MARCH_UV / dist;
        vec2 delta = v / float(gr_samples);
        vec2 uv    = texcoord + delta * xi;

        // View-space ray through uv, linear in uv: stepped by a constant increment.
        vec3 ray  = vec3((uv * 2.0 - 1.0) * gr_invProj, -1.0);
        vec3 dray = vec3(delta * 2.0 * gr_invProj, 0.0);

        // Haze: vanilla's path. Its step vectors are (sun - uv) x i / 200 (short) and x i / 64 (long),
        // each clamped to VANILLA_MAX_STEP; after k + 1 of its samples it stands at
        //   a (k + 1) + (b - a) k (k - 1) / (2 n)        (a, b = the two step lengths)
        // along the line. Our step j samples vanilla's index k = (j + xi) x n / samples.
        vec2  hDir = toSun / max(dist, 1e-6);
        float hA   = min(dist * gr_hazeStep.x, VANILLA_MAX_STEP);
        float hB   = (min(dist * gr_hazeStep.y, VANILLA_MAX_STEP) - hA) * gr_hazeStep.z;
        float k    = xi * gr_hazeKStep;
        float hW   = gr_hazeScale * pow(gr_hazeDecay, xi);   // vanilla's weight at k, x the samples it stands for

        float light = 0.0;
        vec3  sky   = vec3(0.0);   // sky colour at the lit steps, weighted like the light
        vec3  haze  = vec3(0.0);   // vanilla's source summed along its path, at its weights
        for (int i = 0; i < gr_samples; i++)
        {
            // Sun mask, then occlusion: explicit-LOD depth tap only where the mask is open, and
            // only on screen (off screen counts as open sky).
            if (doRays)
            {
                float c = dot(ray, gr_sunView) * inversesqrt(dot(ray, ray));
                if (c > gr_cosMax)
                {
                    float sun = 1.0 - smoothstep(0.0, 1.0, acos(min(c, 1.0)) * gr_invAngle);
                    vec2  uvc = clamp(uv, 0.0, 1.0);
                    if (uvc == uv && textureLod(depthTex, uv, 0.0).r <= 0.99999) sun = 0.0;
                    if (sun > 0.0)
                    {
                        sky   += sun * textureLod(scene, uvc, 0.0).rgb;
                        light += sun;
                    }
                }
                uv  += delta;
                ray += dray;
            }

            // Vanilla clamps the march per step; it moves monotonically per axis, so that equals
            // clamping the unclamped position.
            if (doHaze)
            {
                vec2  uvh = clamp(texcoord + hDir * (hA * (k + 1.0) + hB * k * (k - 1.0)), 0.0, 1.0);
                float g   = textureLod(glowTex, uvh, 0.0).g;
                if (g != 0.0) haze += textureLod(scene, uvh, 0.0).rgb * (g * hW);
                k  += gr_hazeKStep;
                hW *= gr_hazeDecay;
            }
        }

        vanilla += haze;

        // mean^2 x the lit sky colour (sky / light) = sky x light / samples^2, folded into gr_rayNorm.
        if (doRays) rays = sky * (light * gr_rayNorm * fade);
    }

    // Vanilla's guard against the sun turning into one white blob (on its own sum, as vanilla).
    vanilla *= clamp(1.0 - max((vanilla.r + vanilla.g + vanilla.b) / 3.0 - 0.7, 0.0), 0.0, 1.0);

    outColor = vec4(vanilla + rays, 1.0);
}
