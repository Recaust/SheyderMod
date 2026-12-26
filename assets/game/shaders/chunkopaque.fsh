#version 330 core
#extension GL_ARB_explicit_attrib_location: enable

// SheyderMod: vendored engine chunkopaque.fsh (terrain opaque pass) with mod hooks.
// On top of the vanilla forward shading it can write a raw G-buffer fill for the
// deferred relight pass and applies the SubSurface backlight, the Specular highlight
// and the effect bloom mask. Mod additions are wrapped in SheyderMod markers; re-sync
// against the engine copy on updates.

uniform sampler2D terrainTex;
uniform sampler2D terrainTexLinear;

in vec4 rgba;
in vec4 rgbaFog;
in float fogAmount;
in vec2 uv;
in float glowLevel;
flat in int renderFlags;
in vec3 normal;
in vec4 worldPos;
in vec3 vertexPosition;
in vec3 blockLight;
// SheyderMod: raw baked block-light colour from the vertex stage (rgbaLightIn.rgb), for the debug view.
in vec3 sm_bakedBlockLight;
in vec4 gnormal;
in vec4 camPos;
in float lod0Fade;
in float nb;

uniform float alphaTest;
uniform float fogDensityIn;
uniform float fogMinIn;
uniform float horizonFog;
uniform vec3 sunPosition;
uniform float dayLight;
uniform int haxyFade;

// SheyderMod: baked block-light debug view (0 = normal, 1 = show only the flood-filled lantern/torch
// light, sun and dynamic point lights removed). Pushed by DeferredRenderer to both terrain programs.
uniform int sm_debugBakedBlock;

// SheyderMod: Deferred performance-mode compile-time gate (compiles out the forward tail).
#ifndef SHEYDER_DEFERRED
#define SHEYDER_DEFERRED 0
#endif

// SheyderMod: deferred variant only -- 0 while this program draws INTO the scratch G-buffer (write the fill),
// 1 outside it (shade forward, sm_shadeOutsideGBuffer). DeferredRenderer sets 0 when it binds the G-buffer and
// 1 when the relight hands Primary back. The engine draws the water plants (lily pads) with chunkopaque in
// AfterOIT, straight into Primary after the relight: a fill there would stay unlit and unfogged.
uniform int sm_outsideGBuffer = 1;

layout(location = 0) out vec4 outColor;
layout(location = 1) out vec4 outGlow;
#if SSAOLEVEL > 0
layout(location = 2) out vec4 outGNormal;
layout(location = 3) out vec4 outGPosition;
#endif

#include vertexflagbits.ash
#include fogandlight.fsh
#include dither.fsh
#include skycolor.fsh
#include colormap.fsh
#include underwatereffects.fsh

// SheyderMod: SubSurface backlight include
#include subsurface.fsh

// SheyderMod: Specular highlight include
#include specular.fsh

// SheyderMod: vanilla reflective shine under Deferred (worked out by the fill, applied by the relight)
#include deferredreflective.fsh

// SheyderMod: the deferred fill's glow.r -- the vertex glow level, or for a reflective fragment vanilla's
// applyReflectiveEffect multiplier (run on white, so its result IS the multiplier) packed for the relight. A fragment
// that glows itself keeps its glow level (no vanilla reflective block glows); modes 6/7 change nothing in vanilla.
float sm_fillGlowR()
{
#if SHINYEFFECT > 0
    if ((renderFlags & ReflectiveBitMask) == 0 || glowLevel > 0.001) return glowLevel;
    int mode = (renderFlags >> 29) & 0x7;
    if (mode == 5) return dr_encode(DR_BAND_WHITE, 0.0);
    if (mode > 5)  return glowLevel;

    float unusedGlow = 0.0;
    float f = applyReflectiveEffect(vec4(1.0), unusedGlow, renderFlags, uv, normal, worldPos, camPos, blockLight).r;
    return dr_encode(mode == 2 || mode == 4 ? DR_BAND_STRONG : (mode == 3 ? DR_BAND_SPARK : DR_BAND_WEAK), log2(f));
#else
    return glowLevel;
#endif
}

// SheyderMod: deferred G-buffer fill (blend-safe channel packing), shared by the runtime
// branch and the performance-mode variant of main().
void sm_deferredFill(vec4 texColor, vec3 vtxLight, vec3 ssaoNormal)
{
    float bb  = 0.0;
    // gnormal is a vertex OUTPUT only under SSAOLEVEL>0 (chunkopaque.vsh). Reading it here
    // unconditionally makes it a statically-used fragment INPUT with no matching vertex output
    // when SSAO is off -- Mesa/RadeonSI rejects that as a hard link error and the game crashes on
    // the SSAO-off shader recompile (NVIDIA silently tolerates it). gnw is consumed only inside the
    // SSAOLEVEL>0 block below, so guard the read to keep the input inactive when SSAO is off.
    float gnw = 0.0;
#if SSAOLEVEL > 0
    gnw = gnormal.w;
#endif
#if SHADOWQUALITY > 0
    bb  = blockBrightness;
    gnw = tl_isWind;
#endif
    // One cheap R8 read; pages without specular data are a shared black, and the gate keeps it free
    // while no specular (sun or lamp) can show.
    float specD = sm_specMapOn > 0.0 ? texture(specularTex, uv).r : 0.0;

    outColor = vec4(texColor.rgb, texColor.a);
#if SSAOLEVEL > 0
    // gposition.xyz carries the VERTEX LIGHT (rgba.rgb), NOT camPos: the relight rebuilds view
    // position from the depth buffer for marked pixels, so these three channels would otherwise go
    // unread. Light rather than raw albedo because attachment 3 is OVERWRITTEN while gColor is
    // alpha-BLENDED: a semi-transparent decor overlay (moss, rust, grime) replaces the raw albedo
    // under a blended colour, so any lit/raw ratio breaks there -- but it sits in the same light as
    // the face it covers, so the light survives the overwrite. It is also exact 16F where the RGBA8
    // gColor has only a handful of levels at night. The relight gets raw = gColor / light back for
    // SubSurface. .w keeps the vertex-interpolated fog packing.
    outGPosition = vec4(vtxLight, fogAmount * 2 + glowLevel);
    outGNormal = vec4(ssaoNormal, gnw);
#endif
    outGlow = vec4(sm_fillGlowR(), -(2.0 + specD), bb, min(1.0, fogAmount + texColor.a));
}

#if SHEYDER_DEFERRED > 0 && SSAOLEVEL > 0 && NORMALVIEW == 0
// SheyderMod: a deferred-variant draw OUTSIDE the G-buffer (sm_outsideGBuffer), which no relight reaches: the
// shading the relight gives the terrain -- fog (+ fog spheres, WorldFog), normal shade, Overexposure, underwater
// tint, the shine glow -- and the G-buffer the vanilla forward tail writes (view position, not the fill's
// vertex light). No sun shadow: this variant compiles the vertex shadow coords out, so the surface is shaded
// as unshadowed (b = 1), and the PCF stays out of the terrain pass. No haxyFade sky fade either (the deferred
// terrain has none). Guarded like the fill: gnormal exists only under SSAOLEVEL > 0.
void sm_shadeOutsideGBuffer(vec4 texColor, vec3 ssaoNormal)
{
    float murkiness = getUnderwaterMurkiness();

#if SHADOWQUALITY > 0
    ox_prepare(normal, blockBrightness);
#else
    ox_prepare(normal, 0.0);
#endif

    outColor = applyFogAndShadowFromBrightness(texColor, clamp(fogAmount - 50*murkiness, 0, 1), nb, worldPos.xyz);
    outColor.rgb = applyUnderwaterEffects(outColor.rgb, murkiness);

    float glow = 0.0;
#if SHINYEFFECT > 0
    glow = pow(max(0.0, dot(normal, lightPosition)), 6) * 0.125 * shadowIntensity * (1 - fogAmount - murkiness);
#endif

    outGPosition = vec4(camPos.xyz, fogAmount * 2 + glowLevel + murkiness);
    outGNormal = vec4(ssaoNormal, gnormal.w);
    outGlow = vec4(glowLevel + glow, 0.0, clamp(ox_glare, 0.0, 1.0), min(1, fogAmount + outColor.a));
}
#endif

void main()
{
#if SSAOLEVEL > 0
    vec3 ssaoNormal = gnormal.xyz;
    if (isUnshadedNormal(renderFlags)) {
        // The unshaded flag acts like an upward normal even on vertical faces
        // Reconstruct the camera-facing geometric normal for SSAO before alpha discard
        ssaoNormal = normalize(cross(dFdx(camPos.xyz), dFdy(camPos.xyz)));
    }
#endif

    // Keep mappedTex separate: smooth per-pixel texture color WITHOUT vertex-rgba.
    // Used as the backlight base so quad triangulation seams don't bleed through.
    vec4 mappedTex = getColorMapped(terrainTexLinear, texture(terrainTex, uv));
    vec4 texColor  = mappedTex * rgba;

    // >>> SheyderMod: early alpha-test discard (hoisted from the post-shading test)
#if NORMALVIEW == 0
    float aTest = texColor.a + max(0.0, 1 - rgba.a) * min(1, texColor.a * 10) - lod0Fade;
    if ((renderFlags & WindModeBitMask) == WindModeWeakLowAlphaTest) aTest *= 4;
    if (aTest < alphaTest || rgba.a < 0.005) discard;
#endif
    // <<< SheyderMod

    if (psychedelicStrength > Epsilon) texColor = applyPsychedelicEffect(texColor, vertexPosition*2, 0);
    if (glitchStrength > Epsilon) texColor = applyRustEffect(texColor, normal, vertexPosition, 1);

    // >>> SheyderMod: baked block-light debug view. Show the flood-filled lantern/torch light on its
    // own (sun + dynamic point light removed). Emitted before the deferred fill, with no deferred
    // marker (glow.g = 0), so the relight passes the pixel straight through -- works whether Deferred
    // is on (fill overwritten here, relight passthrough) or off (forward path skipped).
#if NORMALVIEW == 0
    if (sm_debugBakedBlock > 0) {
        outColor = vec4(sm_bakedBlockLight, 1.0);
        // Keep the SAME occluder G-buffer a normal solid pixel writes -- only gColor changes. Writing
        // albedo/zero into gPosition/glow.a (as before) made the screen-space passes (volumetric fog,
        // godrays, water SSR, final sky compositing) read the terrain as if it sat at the camera, so
        // the sun/moon and the water surface leaked through the ground. camPos is the view-space
        // position the relight would otherwise reconstruct; glow.a = 1 keeps the pixel fully opaque.
        outGlow  = vec4(glowLevel, 0.0, 0.0, 1.0);
#if SSAOLEVEL > 0
        outGNormal   = vec4(ssaoNormal, gnormal.w);
        outGPosition = vec4(camPos.xyz, fogAmount * 2 + glowLevel);
#endif
        return;
    }
#endif
    // <<< SheyderMod

    // >>> SheyderMod: Deferred Lighting. When Deferred is enabled, DeferredShaderPatch injects
    // SHEYDER_DEFERRED and the whole forward lighting tail below is compiled OUT -- every terrain
    // fragment writes the raw G-buffer fill for the fullscreen relight. Otherwise this is the
    // untouched vanilla forward path. There is no runtime toggle: enabling/disabling Deferred
    // recompiles these shaders (see DeferredRenderer), which is what keeps the fill branch-free and
    // lets the compiler drop the forward tail's register pressure + the vertex shadow-coord work.
    // Reflective/haxyFade blocks are deferred too (no per-fragment forward fallback) -- the accepted
    // trade for the leaner shader. The reflective shine is kept (sm_fillGlowR). Draws outside the
    // G-buffer (the AfterOIT lily pads) are shaded forward instead -- a uniform branch, see sm_outsideGBuffer.
#if SHEYDER_DEFERRED > 0 && SSAOLEVEL > 0 && NORMALVIEW == 0
    if (sm_outsideGBuffer > 0) sm_shadeOutsideGBuffer(texColor, ssaoNormal);
    else                       sm_deferredFill(texColor, rgba.rgb, ssaoNormal);
#else
    // <<< SheyderMod

    float murkiness = getUnderwaterMurkiness();

    // SheyderMod: Overexposure per-fragment inputs (consumed inside applyFogAndShadowFromBrightness).
    // Free here -- normal and blockBrightness are already fragment inputs of this shader.
#if SHADOWQUALITY > 0
    ox_prepare(normal, blockBrightness);
#else
    ox_prepare(normal, 0.0);
#endif

    float b = getBrightnessFromShadowMap();
    outColor = applyFogAndShadowFromBrightness(texColor, clamp(fogAmount - 50*murkiness, 0, 1), min(b, nb), worldPos.xyz);

    float glow = 0;
    float godrayLevel = 0;

    if (haxyFade > 0) {           // test the uniform first, for higher performance
        if (rgba.a < 0.999) {
            vec4 skyColor = vec4(1);
            vec4 skyGlow = vec4(1);
            float sealevelOffsetFactor = 0.25;

            getSkyColorAt(worldPos.xyz, sunPosition, sealevelOffsetFactor, clamp(dayLight, 0, 1), horizonFog, skyColor, skyGlow);
            godrayLevel = skyGlow.g;
            outColor.rgb = mix(skyColor.rgb, outColor.rgb, max(1-dayLight, max(0.0, rgba.a)));
        }
    }

    outColor.rgb = applyUnderwaterEffects(outColor.rgb, murkiness);

    // SheyderMod: bloom mask accumulator (SubSurface + Specular -> outGlow.b for the effect bloom)
    float bloomMask = 0.0;

    // SheyderMod: SubSurface backlight
#if SHADOWQUALITY > 0
    tl_applyBacklight(outColor.rgb, bloomMask, mappedTex.rgb, worldPos.xyz, b);
#endif

    // SheyderMod: Specular highlight (sun-only shadow gate, fog/murkiness fade)
    sm_applySpecular(outColor.rgb, bloomMask, uv, mappedTex.rgb, normal, worldPos.xyz, sm_sunShadowBright, max(fogAmount, murkiness));


#if SHINYEFFECT > 0
    if ((renderFlags & ReflectiveBitMask) != 0) {
        outColor = mix(applyReflectiveEffect(outColor, glow, renderFlags, uv, normal, worldPos, camPos, blockLight), outColor, clamp(2 * fogAmount + 2*(1-b), 0, 1));
    }
    glow += pow(max(0.0, dot(normal, lightPosition)), 6) * 0.125 * shadowIntensity * (1 - fogAmount - murkiness);
#endif




#if SSAOLEVEL > 0
    outGPosition = vec4(camPos.xyz, fogAmount * 2 + glowLevel + murkiness);
    outGNormal = vec4(ssaoNormal, gnormal.w);
#endif

#if NORMALVIEW > 0
    outColor = vec4((normal.x + 1) / 2, (normal.y + 1)/2, (normal.z+1)/2, 1);
#endif

    // SheyderMod: Overexposure glare. It clipped its own output on purpose, so the amount it
    // clipped by is passed on directly -- measuring it back out of an RGBA8 colour is impossible.
    bloomMask += ox_glare;

    // SheyderMod: outGlow.b = bloom mask
    outGlow = vec4(glowLevel + glow, godrayLevel, clamp(bloomMask, 0.0, 1.0), min(1, fogAmount + outColor.a));
#endif   // SheyderMod: end of the deferred performance-mode exclusion

//	outColor=vec4(1);
}
