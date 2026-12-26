#version 330 core

// SheyderMod: Deferred terrain lighting - fullscreen relight pass.
// Runs once per screen pixel at the end of the opaque stage over the scratch G-buffer the
// redirected chunk shaders filled. Pixels tagged as deferred (via the glow.g marker) are
// relit with the engine's own lighting math (pulled in from fogandlight.fsh: normal shade,
// shadow-map PCF, fog and weather fog spheres, plus SheyderMod WorldFog), and the SubSurface
// and Specular effects and vanilla's reflective shine are re-applied from G-buffer data; everything else passes through
// unchanged. Position and normal are reconstructed from depth, underwater murkiness is
// applied once per pixel, and relit vs raw is crossfaded by the deferred weight.

uniform sampler2D gColor;
uniform sampler2D gGlow;
uniform sampler2D gNormal;
uniform sampler2D gDepth;
uniform sampler2D gPositionIn;

uniform mat4 invProjectionMatrix;
uniform mat4 invModelViewMatrix;
uniform vec4 rgbaFog;
uniform int  uDebug;

// PROFILING A/B (DeferredConfig.DebugRelightFloor): 1 = route EVERY pixel through the cheap passthrough
// copy, skipping the terrain lighting entirely. The image is wrong on purpose; the point is to read the
// relight's copy/bandwidth floor off the profiler so the lighting ALU can be attributed by difference.
uniform int  uProfileFloor;

uniform vec3 sunPosition;

in vec2 texcoord;

layout(location = 0) out vec4 outColor;
layout(location = 1) out vec4 outGlow;

layout(location = 3) out vec4 outGPosition;

#include fogandlight.fsh

#include underwatereffects.fsh

#include subsurface.fsh
#include specular.fsh

// SheyderMod: vanilla reflective shine, packed by the terrain fills into glow.r and applied in main()
#include deferredreflective.fsh

// SheyderMod: shadows for the dynamic point lights (carried torches/lanterns and placed lamps). Included
// WITHOUT DL_COMPUTE: only the apply tail (dl_applyFactor) and the three shared scalars compile here.
#include dynshadowapply.fsh

// SheyderMod: half-resolution shadow factors, shared by two features. The costly sampling was done in
// reduced-resolution passes: dl_shadowTex (RG16F) R = dynamic point-light occlusion (deferredlightshadow.fsh,
// then blurred), G = view-space z; df_sunTex (the sun pass's history target, same grid) R = sun/moon occlusion
// past the far map (deferredsunshadow.fsh). This relight only upsamples (depth-aware, both factors with one
// set of tap positions and weights) and applies them. Gates: dl_count > 0 for the dynamic factor, ss_beyondOn
// > 0 for the sun's -- when a pass did not run this frame its gate is 0 and its factor is never read (a
// texture is bound to 0 when nothing wrote it).
uniform sampler2D dl_shadowTex;
uniform sampler2D df_sunTex;

// SheyderMod: Sun Shadows. ss_on = 1: the near and far maps are looked up per pixel here (sunshadowlookup.fsh,
// SS_MAPS) with the feature's ring weighting and softness, and -- with ss_beyondOn = 1 -- what lies past them
// (the heightfield) comes from df_sunTex, computed at half res. ss_on = 0: the engine's own
// per-pixel lookup, as before.
uniform int ss_on;
uniform int ss_beyondOn;

#if SHADOWQUALITY > 0
#define SS_MAPS
#include sunshadowlookup.fsh
#endif

// SheyderMod: Cloud Shadows. A cloud between a point and the sun/moon takes the direct light away (cloudshadow.fsh,
// one tap of this frame's transmittance map). Folded into the sun shadow in deferredShadowBrightness, so everything
// that follows the sun shadow (Shadow Color, Specular, Overexposure, the SubSurface rim) follows the clouds too; the
// forward pixels passed through (entities, the player, hands, items) are darkened by the same amount in main().
// cs_on = 0: nothing. cs_debug = 1: the transmittance is painted as grey. Declared outside the quality gate so the
// push never meets a missing uniform; only read with shadow maps.
#include cloudshadow.fsh
uniform int   cs_debug;

// SheyderMod: Shadow Color -- the shadows take the sky's hue (sc_apply; see the include). Applied to the deferred
// terrain below; the forward pixels passed through carry their own (the instanced shader tints itself).
#include shadowcolor.fsh

// SheyderMod: lamp specular. The half-res factor pass also wrote the strongest VISIBLE lamp glint
// (dl_specTex, R16F, linear-filtered -- a smooth lobe on flat faces needs no depth-aware upsample, and the
// full-res specular map below cuts it to the shiny texels anyway), RELATIVE to the strongest light arriving
// there. dl_lampSpecular is the Specular feature's lamp strength, 0 while it or the shadow pass is off.
uniform sampler2D dl_specTex;
uniform float dl_lampSpecular;

#if SHADOWQUALITY > 0
// What the fill's block brightness (glow.b) reads where no lamp reaches: the world's light-level-0
// brightness, or the engine's minimum-brightness setting when that is higher. Subtracted, so the glint ends
// exactly where the lamp's flood-filled light does. Only declared with shadow maps -- below that the fills
// write no block brightness, nothing reads it, and a stripped uniform would make the push throw.
uniform float dl_lightFloor;
#endif

// SheyderMod: the UNSHADOWED-LIGHT map -- the baked light of the emitters the dynamic shadows leave alone (lava,
// glowworms, embers), flood-filled on its own into a 3D texture round the player (UnshadowedLightVolume.cs). One
// RGBA8 texel per block, in the colour the mesher gives baked block light; dl_applyFactor keeps it standing under a
// lamp's shadow. The window of chunks wraps in the texture (GL_REPEAT): ul_windowMin is its low corner relative to
// the camera, ul_texOffset where that corner sits in the texture. ul_on = 0: no map this frame; ul_debug = 1: the map
// is painted instead of the lit colour. The sampler is behind a macro for the engine's uniform regex, which knows no
// sampler3D (bound from C#, LightTable.BindSampler).
#define UL_VOLUME_SAMPLER sampler3D
uniform UL_VOLUME_SAMPLER ul_volume;
uniform int  ul_on;
uniform int  ul_debug;
uniform vec3 ul_windowMin;
uniform vec3 ul_texOffset;
uniform vec3 ul_invSize;
uniform vec3 ul_size;

// Where a surface point (camera-relative) reads the map, in window blocks: half a block out along the normal. There
// the texel centres are the centres of the air blocks in front of the face, so the trilinear tap is the mesher's
// smooth light -- the four blocks round a vertex averaged, the face in between interpolated -- and a thin wall never
// lets the far side bleed in. Geometry without a normal (zero vector) is read where it is.
vec3 ul_local(vec3 relPos, vec3 normal)
{
    return relPos + 0.5 * normal - ul_windowMin;
}

// Inside the window, less its outer half block, where the filter would wrap round to the far edge.
bool ul_covers(vec3 local)
{
    return all(greaterThanEqual(local, vec3(0.5))) && all(lessThanEqual(local, ul_size - 0.5));
}

// The unshadowed light at a surface point, 0 outside the window.
vec3 ul_sample(vec3 relPos, vec3 normal)
{
    vec3 local = ul_local(relPos, normal);
    if (!ul_covers(local)) return vec3(0.0);
    // Explicit level 0: sampled inside branches, where implicit derivatives are undefined (the map has no mips).
    return textureLod(ul_volume, (local + ul_texOffset) * ul_invSize, 0.0).rgb;
}

// Depth-aware 2x2 upsample of the half-res factors: x = dynamic-shadow occlusion (dl_shadowTex R), y = sun
// occlusion past the far map (df_sunTex R, read only while ss_beyondOn). Bilinear weights are folded with a
// view-depth similarity (dl_shadowTex G) so the coarse factor snaps to the nearest matching surface at a
// silhouette rather than bleeding a shadow across a depth discontinuity. Both factors ride on the same four
// tap positions and weights.
vec2 df_upsampleFactors(vec2 uv, float viewZ)
{
    ivec2 sz   = textureSize(dl_shadowTex, 0);
    vec2  fp   = uv * vec2(sz) - 0.5;
    ivec2 base = ivec2(floor(fp));
    vec2  fr   = fract(fp);

    float sumW = 0.0;
    vec2  sumF = vec2(0.0);
    for (int j = 0; j < 2; j++)
    for (int i = 0; i < 2; i++)
    {
        ivec2 p   = clamp(base + ivec2(i, j), ivec2(0), sz - 1);
        vec2  t   = texelFetch(dl_shadowTex, p, 0).rg;
        float sun = ss_beyondOn > 0 ? texelFetch(df_sunTex, p, 0).r : 0.0;
        float wBil = (i == 0 ? 1.0 - fr.x : fr.x) * (j == 0 ? 1.0 - fr.y : fr.y);
        // Relative depth difference, so the tolerance scales with distance (half-float z is coarse far out).
        float rel  = abs(t.y - viewZ) / max(abs(viewZ), 1.0);
        float wDep = exp(-rel * 32.0);
        float w    = wBil * wDep + 1e-6;
        sumW += w;
        sumF += vec2(t.x, sun) * w;
    }
    return sumF / sumW;
}

#if SHADOWQUALITY > 0
uniform mat4  toShadowMapSpaceMatrixFar;
uniform float shadowRangeFar;
#endif
#if SHADOWQUALITY > 1
uniform mat4  toShadowMapSpaceMatrixNear;
uniform float shadowRangeNear;
#endif

float deferredMurkiness(float terrainProjZ)
{
    if (cameraUnderwater > 0.7) return 0.0;

    float ldepth = linearDepth(max(
        texture(liquidDepth, gl_FragCoord.xy / frameSize.xy).r,
        texture(liquidDepth, (gl_FragCoord.xy + vec2(0.0, 3.0)) / frameSize.xy).r));
    float fdepth = linearDepth(terrainProjZ);
    return clamp(max(0.0, fdepth - ldepth) * 350.0, 0.0, 1.0);
}

#if SHADOWQUALITY > 0

float df_sunShadow = 1.0;

/// The cloud transmittance the sun shadow below took (1 = no cloud), for the debug view.
float df_cloudT = 1.0;

/// A sun shadow brightness (block light not folded in) with the cloud shadow folded in. Not looked up where the point
/// is in full shadow already -- a cloud takes nothing more there -- except for the debug view, which shows df_cloudT.
float df_withCloud(float sunBright, vec3 rel)
{
    if (cs_debug == 0 && !cs_canDarken(sunBright)) return sunBright;
    df_cloudT = cs_transmittance(rel);
    return cs_applyToSunShadow(sunBright, df_cloudT);
}

/// The engine's own per-pixel sun shadow, exactly as a forward shader takes it (fogandlight.fsh
/// getBrightnessFromShadowMap with shadowcoords.vsh's weights: near and far map, 3x3 PCF each): the brightness without
/// clouds or block light. wSun: the weight the maps hold at the point -- a full shadow there takes
/// shadowIntensity * wSun * 0.5.
float df_engineSunShadow(vec4 worldPos, out float wSun)
{
    float len = length(worldPos.xyz);
    float nearSub = 0.0;

#if SHADOWQUALITY > 1
    vec4 scNear = toShadowMapSpaceMatrixNear * worldPos;
    float distanceNear = clamp(
        max(max(0.0, 0.03 - scNear.x) * 100.0, max(0.0, scNear.x - 0.97) * 100.0) +
        max(max(0.0, 0.03 - scNear.y) * 100.0, max(0.0, scNear.y - 0.97) * 100.0) +
        max(0.0, scNear.z - 0.98) * 100.0 +
        max(0.0, len / shadowRangeNear - 0.15), 0.0, 1.0);
    nearSub = scNear.w = clamp(1.0 - distanceNear, 0.0, 1.0);
    if (scNear.z >= 0.999) scNear.w = 0.0;
#endif

    vec4 scFar = toShadowMapSpaceMatrixFar * worldPos;
    float distanceFar = clamp(
        max(max(0.0, 0.03 - scFar.x) * 10.0, max(0.0, scFar.x - 0.97) * 10.0) +
        max(max(0.0, 0.03 - scFar.y) * 10.0, max(0.0, scFar.y - 0.97) * 10.0) +
        max(0.0, scFar.z - 0.98) * 10.0 +
        max(0.0, len / shadowRangeFar - 0.15), 0.0, 1.0);
    distanceFar = distanceFar * 2.0 - 0.5;
    scFar.w = max(0.0, clamp(1.0 - distanceFar, 0.0, 1.0) - nearSub);
    if (scFar.z >= 0.999) scFar.w = 0.0;

    float totalFar = 9.0;
    if (scFar.w > 0.0) {
        for (int x = -1; x <= 1; x++) {
            for (int y = -1; y <= 1; y++) {
                totalFar -= texture(shadowMapFar,
                    vec3(scFar.xy + vec2(x * shadowMapWidthInv, y * shadowMapHeightInv),
                         scFar.z - 0.0009));
            }
        }
    }
    totalFar /= 9.0;
    float b = 1.0 - shadowIntensity * totalFar * scFar.w * 0.5;
    wSun = scFar.w;

#if SHADOWQUALITY > 1
    float totalNear = 9.0;
    if (scNear.w > 0.0) {
        for (int x = -1; x <= 1; x++) {
            for (int y = -1; y <= 1; y++) {
                totalNear -= texture(shadowMapNear,
                    vec3(scNear.xy + vec2(x * shadowMapWidthInv, y * shadowMapHeightInv),
                         scNear.z - 0.0005));
            }
        }
    }
    totalNear /= 9.0;
    b -= shadowIntensity * totalNear * scNear.w * 0.5;
    wSun += scNear.w;
#endif

    return b;
}

/// factorOcc >= 0: the sun occlusion the Sun Shadows feature worked out for this pixel (its maps per pixel, the
/// far part from the half-res factor), applied exactly as the PCF result below would be. factorOcc < 0: the
/// engine's per-pixel lookup. Either way the cloud shadow is folded in last, before the block light.
float deferredShadowBrightness(vec4 worldPos, float blockBright, float factorOcc)
{
    if (factorOcc >= 0.0)
    {
        float bf = df_withCloud(1.0 - shadowIntensity * factorOcc * 0.5, worldPos.xyz);
        df_sunShadow = clamp(bf, 0.0, 1.0);
        return clamp(bf + blockBright, 0.0, 1.0);
    }

    float wSun;
    float b = df_withCloud(df_engineSunShadow(worldPos, wSun), worldPos.xyz);
    df_sunShadow = clamp(b, 0.0, 1.0);
    return clamp(b + blockBright, 0.0, 1.0);
}

/// Cheap 1-tap sun visibility for the forward daylight gate: 1 = the sun reaches this point, 0 =
/// sun-shadowed. Just the far map, a single (hardware-PCF) tap -- the gate is a soft multiplier, so
/// a hard edge in it is invisible, and the full 3x3 deferredShadowBrightness would be wasted here.
/// Returns the raw lit/shadowed result (not the *0.5-capped brightness), so a sun-shadowed spot
/// reads a true 0 -- torch shadows reach full strength there even at midday.
float df_sunVisCheap(vec4 worldPos)
{
    float len   = length(worldPos.xyz);
    vec4  scFar = toShadowMapSpaceMatrixFar * worldPos;
    float distanceFar = clamp(
        max(max(0.0, 0.03 - scFar.x) * 10.0, max(0.0, scFar.x - 0.97) * 10.0) +
        max(max(0.0, 0.03 - scFar.y) * 10.0, max(0.0, scFar.y - 0.97) * 10.0) +
        max(0.0, scFar.z - 0.98) * 10.0 +
        max(0.0, len / shadowRangeFar - 0.15), 0.0, 1.0);
    distanceFar = distanceFar * 2.0 - 0.5;
    float w = clamp(1.0 - distanceFar, 0.0, 1.0);
    if (w <= 0.0 || scFar.z >= 0.999) return 1.0;      // beyond the map -> treat as lit
    float lit = texture(shadowMapFar, vec3(scFar.xy, scFar.z - 0.0009));
    return clamp(1.0 - (1.0 - lit) * w, 0.0, 1.0);     // fade to "lit" as we leave the map
}
#endif

/// The view-space position of a forward pixel, and its G-buffer normal. Reconstructed from depth -- except for the
/// first-person hands / held item (normal .w = -1, see deferredlightshadow.fsh): their depth is pulled toward the eye,
/// so their position is the real one their shader left in the position target, the same one the factor pass shaded
/// them at.
vec4 df_forwardViewPos(float projZ, vec4 gPos, out vec4 gNrm)
{
    gNrm = texture(gNormal, texcoord);
    if (gNrm.w < -0.5 && gNrm.w > -1.5) return vec4(gPos.xyz, 1.0);   // -1 = hands; -2 (own body) is a plain entity here
    vec4 view = invProjectionMatrix * vec4(vec3(texcoord, projZ) * 2.0 - 1.0, 1.0);
    view.xyz /= view.w;
    return view;
}

void main(void)
{
    vec4 color   = texture(gColor, texcoord);
    vec4 glowVec = texture(gGlow, texcoord);
    // The glow level. A negative glow.r is not one: it is the reflective payload of the terrain fills
    // (deferredreflective.fsh), whose fragments glow 0.
    float glowLvl = max(glowVec.r, 0.0);

    float mark = clamp(-glowVec.g - 1.0, 0.0, 1.0);

    vec4 ptColor = color;
    // glow.b is floored at 0: a share-aware forward shader (entityanimated/standard) parks its negative
    // dynamic-shadow lantern-share code there, and the bloom mask downstream must never see it.
    vec4 ptGlow  = vec4(glowLvl, max(glowVec.g, -1.0), max(glowVec.b, 0.0), clamp(glowVec.a, 0.0, 1.0));
    vec4 ptGPos  = texture(gPositionIn, texcoord);

    // uProfileFloor routes marked (terrain) pixels through the passthrough too, so the whole relight
    // becomes a pure copy -- the timing floor for the profiling A/B (see DeferredConfig.DebugRelightFloor).
    if (mark <= 0.001 || uProfileFloor > 0) {
        // SheyderMod: dynamic point-light shadows on FORWARD pixels (entities, the player, items). These
        // never went through the deferred fill, but the occlusion factor `blocked` was already computed
        // for them (the half-res pass reconstructs from the depth buffer, which by this stage holds entity
        // depth), so the shadow only has to be laid over the pixel -- one multiply.
        //
        // How much of the pixel may go: the share-aware forward shaders (entityanimated, standard) pack
        // their own lantern share into glow.b as -(0.5 + 0.5*share) -- the same sun/moon-floor clamp the
        // terrain gets in dl_applyFactor, so a creature under the moon keeps its moonlight. Any other
        // forward shader leaves glow.b at 0 and falls back to the daylight gate: a cheap 1-tap sun
        // visibility times the daylight complement (1 - dl_extra), skipped whole at night.
        //
        // Cheap early-out: the factor was already computed fullscreen at half res, so one bilinear tap of
        // it rejects the sky and everything far from a lamp -- those never read the depth buffer or run
        // the 4-tap depth-aware upsample below. && short-circuits, so the tap is taken only when there are
        // lights to shade at all.
        bool dsHere = dl_count > 0 && texture(dl_shadowTex, texcoord).r > 0.001;
        // The lantern-share code with its lamp-specular flag taken off: a share-aware shader that also handed over
        // its specular map moved the code into the second band, -(1.5 + 0.5*share) (see the lamp glint below).
        float fwdB = glowVec.b < -1.25 ? glowVec.b + 1.0 : glowVec.b;
        // The dynamic shadow's upsampled factor, kept for the lamp glint below (0 where no shadow falls).
        float fBlocked = 0.0;
        // SheyderMod: Cloud Shadows on the forward pixels too (below). Not on the profiling floor, which stays a
        // pure copy.
        bool csHere = cs_on > 0 && uProfileFloor == 0;
        // SheyderMod: Colored glass on the forward pixels too (below), while there is glass this frame.
        bool cgHere = false;
#if SHADOWQUALITY > 0
        cgHere = ss_on > 0 && ss_tintOn > 0 && shadowIntensity > 0.01 && uProfileFloor == 0;
#endif
        if (dsHere || csHere || cgHere) {
            float fProjZ = texture(gDepth, texcoord).r;
            if (fProjZ < 1.0) {                      // skip the sky (far plane)
                vec4 fNrm;
                vec4 fView = df_forwardViewPos(fProjZ, ptGPos, fNrm);

                // The occlusion factors -- the pre-computed half-res values, depth-aware upsampled. No
                // cube taps here; the expensive half already ran at reduced res.
                fBlocked = dsHere ? df_upsampleFactors(texcoord, fView.z).x : 0.0;

                if (dsHere && dl_debug > 0.0) {
                    ptColor.rgb = vec3(1.0 - fBlocked);
                } else if (fBlocked > 0.0) {
                    // A glowing surface takes no shadow here either: a semi-transparent glowing texel blends its
                    // deferred marker down against what lay behind it and can land on this forward path.
                    float take = fBlocked * dl_emissiveExempt(glowLvl);
                    float fDay = 1.0 - clamp(dl_extra, 0.0, 1.0);   // ~0 at night, ~1 in open day
                    if (fwdB < -0.25) {
                        // Share-aware shader: its exact lantern share replaces the daylight gate.
                        take *= clamp(-2.0 * fwdB - 1.0, 0.0, 1.0);
                    } else if (fDay > 0.01) {
                        // At night the daylight gate is ~0, so the sun-shadow lookup would be multiplied
                        // away -- skip it entirely.
                        float fSunVis = 1.0;
#if SHADOWQUALITY > 0
                        vec4 fWorldS = invModelViewMatrix * vec4(fView.xyz, 1.0);
                        fSunVis = df_sunVisCheap(fWorldS);      // 1 shadow-map tap
#endif
                        take *= clamp(1.0 - fDay * fSunVis, 0.0, 1.0);
                    }
                    ptColor.rgb *= 1.0 - take;
                }

#if SHADOWQUALITY > 0
                // SheyderMod: Cloud Shadows on the forward pixels. Their shader already lit them, with
                // min(sun shadow, normal shade) (+ block light); what the cloud changes is the sun term, so the pixel
                // is scaled by min(cloudy sun term, nb) / min(sun term, nb). The sun term is estimated from one far-map
                // tap (as the forward shader saw it), nb rebuilt from the G-buffer normal: a face turned from the light
                // already sits at nb and loses nothing more. What the cloud cannot take: a share-aware shader's lantern
                // share (glow.b, see above), a glowing texel's light, and the fog (position .w = fog + glow there; the
                // hands and unaware shaders write 1, read as no fog).
                if (csHere) {
                    vec4  fWorld = invModelViewMatrix * vec4(fView.xyz, 1.0);
                    float fCloudT = cs_transmittance(fWorld.xyz);
                    if (fCloudT < 0.999) {
                        float bSun   = 1.0 - 0.5 * shadowIntensity * (1.0 - df_sunVisCheap(fWorld));
                        float bCloud = cs_applyToSunShadow(bSun, fCloudT);
                        float nb = 1.0;
                        vec3  fN = (invModelViewMatrix * vec4(fNrm.xyz, 0.0)).xyz;
                        if (dot(fN, fN) > 1e-8)
                            nb = getBrightnessFromNormal(normalize(fN), 1.0, 0.34 + (1.0 - shadowIntensity) / 8.0);
                        float take = 1.0 - min(bCloud, nb) / max(min(bSun, nb), 1e-3);

                        if (fwdB < -0.25) take *= 1.0 - clamp(-2.0 * fwdB - 1.0, 0.0, 1.0);
                        take *= dl_emissiveExempt(glowLvl);
                        float fFog = ((fNrm.w < -0.5 && fNrm.w > -1.5) || ptGPos.w >= 0.999) ? 0.0 : clamp(ptGPos.w - glowLvl, 0.0, 1.0);
                        take *= 1.0 - fFog;

                        if (cs_debug > 0) ptColor.rgb = vec3(fCloudT);
                        else              ptColor.rgb *= 1.0 - clamp(take, 0.0, 1.0);
                    }
                }

                // SheyderMod: Colored glass on the forward pixels: their shader lit them with the sun, and the share the
                // sun brings takes the colour of the glass it passed, as on the terrain. That share from the very lookup
                // their shader took (near and far map, 3x3 PCF each) -- a single far-map tap is coarser and wider at
                // shadow edges and left the light there uncoloured -- and the face from the G-buffer normal: what a full
                // shadow would take from min(sun term, nb). What the colour cannot take: a share-aware shader's lantern
                // share (glow.b), a glowing texel's light, the fog.
                if (cgHere) {
                    vec4  gWorld  = invModelViewMatrix * vec4(fView.xyz, 1.0);
                    vec3  through = ss_glassForward(gWorld, length(gWorld.xyz));
                    if (any(lessThan(through, vec3(0.999)))) {
                        float wSun;
                        float bSun  = df_engineSunShadow(gWorld, wSun);
                        float bDark = 1.0 - 0.5 * shadowIntensity * wSun;
                        float nb = 1.0;
                        vec3  gN = (invModelViewMatrix * vec4(fNrm.xyz, 0.0)).xyz;
                        if (dot(gN, gN) > 1e-8)
                            nb = getBrightnessFromNormal(normalize(gN), 1.0, 0.34 + (1.0 - shadowIntensity) / 8.0);
                        float shade = min(bSun, nb);
                        float share = (shade - min(bDark, nb)) / max(shade, 1e-3);

                        if (fwdB < -0.25) share *= 1.0 - clamp(-2.0 * fwdB - 1.0, 0.0, 1.0);
                        share *= dl_emissiveExempt(glowLvl);
                        float gFog = ((fNrm.w < -0.5 && fNrm.w > -1.5) || ptGPos.w >= 0.999) ? 0.0 : clamp(ptGPos.w - glowLvl, 0.0, 1.0);
                        share *= 1.0 - gFog;

                        ptColor.rgb *= mix(vec3(1.0), ss_glassLight(through), clamp(ss_tintStrength * share, 0.0, 1.0));
                    }
                }
#endif
            }
        }

#if SHADOWQUALITY > 0
        // SheyderMod: lamp specular on the forward pixels (entities, the player, items, the first-person hands). The
        // factor pass wrote the lamp glint for every pixel near a lamp, these included; what the relight lacks is
        // the pixel's specular map and block brightness, which a share-aware shader hands over for its shiny texels
        // (flag: share code in its second band; payload: glow.g = -(0.5 + (map5 * 32 + bright5) / 2048), see
        // entityanimated.fsh). From there it is the terrain's lamp glint below with the forward pixel's inputs: the
        // highlight relative to the strongest light, times the lamp brightness the engine put on the pixel less
        // the level-0 floor, the share of it the shadow lets through, the map, the fog -- tinted half toward the
        // pixel's lit hue (the forward pixel keeps no separate albedo and light colour). glow.g goes out as 0: it is
        // the engine's godray weight downstream.
        if (glowVec.b < -1.25 && glowVec.g < -0.25) {
            ptGlow.g = 0.0;
            if (dl_count > 0 && dl_lampSpecular > 0.0 && uProfileFloor == 0) {
                float code    = floor((-glowVec.g - 0.5) * 2048.0 + 0.5);
                float specQ   = floor(code / 32.0);
                float fSpec   = specQ / 31.0;
                float fBright = (code - specQ * 32.0) / 31.0;
                float lampLit = texture(dl_specTex, texcoord).r * max(fBright - dl_lightFloor, 0.0)
                              * (1.0 - fBlocked * dl_emissiveExempt(glowLvl));
                if (lampLit > 0.0) {
                    float nw   = texture(gNormal, texcoord).w;
                    float fFog = ((nw < -0.5 && nw > -1.5) || ptGPos.w >= 0.999) ? 0.0 : clamp(ptGPos.w - glowLvl, 0.0, 1.0);
                    vec3 glint = lampLit * fSpec * dl_lampSpecular * (1.0 - fFog) * mix(vec3(1.0), sm_hue(ptColor.rgb), SM_TINT);
                    ptColor.rgb += glint;
                    ptGlow.b = clamp(ptGlow.b + sm_bloomFeed(glint), 0.0, 1.0);
                }
            }
        }
#endif

        outColor     = ptColor;
        outGlow      = ptGlow;
        outGPosition = ptGPos;
        return;
    }

    vec3  albedo    = color.rgb;
    // The fill's vertex light (gposition.xyz, exact 16F, survives decor overwrites -- see the fill in
    // chunkopaque.fsh). Its mean is the mixed brightness the dynamic-shadow share is measured against.
    vec3  vtxLight  = ptGPos.rgb;
    float mixLum    = dot(vtxLight, vec3(1.0 / 3.0));
    float specMap = clamp(-glowVec.g - 2.0, 0.0, 1.0);

    if (uDebug > 0) {
        outColor     = vec4(albedo, 1.0);
        outGlow      = vec4(glowLvl, 0.0, 0.0, 1.0);
        outGPosition = ptGPos;
        return;
    }

    float projZ  = texture(gDepth, texcoord).r;
    vec4 ndcPos  = vec4(vec3(texcoord, projZ) * 2.0 - 1.0, 1.0);
    vec4 viewPos = invProjectionMatrix * ndcPos;
    viewPos.xyz /= viewPos.w;
    vec4 worldPos = invModelViewMatrix * vec4(viewPos.xyz, 1.0);

    vec4 nrm4   = texture(gNormal, texcoord);
    // The G-buffer carries vec3(0) for geometry with no packed normal (sm_unpackNormalOrZero in
    // chunkopaque.vsh). normalize() would turn that sentinel straight back into the NaN it exists to
    // avoid, so rebuild it by hand and pass the sentinel through untouched.
    vec3  nrmWorld = (invModelViewMatrix * vec4(nrm4.xyz, 0.0)).xyz;
    float nrmLen2  = dot(nrmWorld, nrmWorld);
    vec3  normal   = nrmLen2 > 1e-8 ? nrmWorld * inversesqrt(nrmLen2) : vec3(0.0);

    float fogAmount = clamp((ptGPos.w - glowLvl) * 0.5, 0.0, 1.0);
    float murkiness = deferredMurkiness(projZ);

    // Both half-res factors at once (one set of four taps): x = dynamic shadows, y = sun past the far map. Only
    // fetched when at least one of them ran this frame.
    vec2 factors = vec2(0.0);
    if (dl_count > 0 || ss_beyondOn > 0) factors = df_upsampleFactors(texcoord, viewPos.z);

#if SHADOWQUALITY > 0
    // SUN SHADOWS: the near and far maps per pixel, exact and steady like the engine's own lookup, and what
    // lies past them from the half-res factor, weighted by the share the maps leave over (0 until the far map
    // fades out). sunOcc < 0 = the engine's own per-pixel lookup instead (feature off).
    // At night (shadowIntensity <= 0.01: the engine draws no maps, and the shadow is multiplied away) nothing is
    // looked up -- the same threshold as SunShadowRenderer.MinShadowIntensity.
    float sunOcc = -1.0;
    // Colored glass along the direct light (see ss_occlusionMaps): rgb summed by the light each map leaves, a = inside a
    // glass box. Nothing without Sun Shadows.
    vec4 cgGlass = vec4(0.0);
    if (ss_on > 0)
    {
        sunOcc = 0.0;
        if (shadowIntensity > 0.01)
        {
            float rest;
            float occ = ss_occlusionMaps(worldPos, length(worldPos.xyz), normal, nrm4.w, rest, cgGlass);
            if (ss_beyondOn > 0 && rest > 0.001) occ += rest * factors.y;
            sunOcc = clamp(occ, 0.0, 1.0);
        }
    }

    float b = deferredShadowBrightness(worldPos, glowVec.b, sunOcc);
    float intensity = 0.34 + (1.0 - shadowIntensity) / 8.0;

    // Overexposure parity with the forward chunk shaders: ox_apply reads globals the forward path
    // fills from varyings. A fullscreen pass has none, so feed them from the G-buffer instead --
    // df_sunShadow is the block-light-free shadow term the PCF above stashed, glow.b is the
    // blockBrightness the fill wrote out, and the normal was reconstructed from the depth buffer.
    sm_sunShadowBright = df_sunShadow;
    ox_prepare(normal, glowVec.b);
#else
    float b = 1.0;
    float intensity = 0.45;
    ox_prepare(normal, 0.0);
#endif

    float nb = getBrightnessFromNormal(normal, 1.0, intensity);

    // SheyderMod: Shadow Color -- before the shadow brightness and the fog, so the fog colour stays untouched.
    // Geometry without a normal (zero vector) has no face to turn from the sun: only its cast shadow counts.
    // `albedo` itself stays raw for SubSurface and Specular below.
    vec3  shadedAlbedo = albedo;
    float scW = 0.0;
#if SHADOWQUALITY > 0
    scW = sc_apply(shadedAlbedo, df_sunShadow, nrmLen2 > 1e-8 ? nb : 1.0, mixLum, glowVec.b);

    // SheyderMod: Colored glass -- the counterpart of Shadow Color: the light the sun brings takes the colour of the
    // glass it passed (sunshadowlookup.fsh, ss_glassLight). Its share of the pixel's light is what a full shadow would
    // take away from min(b, nb) -- the sun term down to 1 - shadowIntensity / 2, block light kept -- over all of it;
    // ss_tintStrength scales that share (2 = the whole pixel in open sun). Only inside this frame's glass box, and only
    // where some sun arrives. Before the fog, which keeps its own colour.
    if (ss_on > 0 && cgGlass.a > 0.0 && sunOcc < 1.0)
    {
        float lit     = 1.0 - sunOcc;
        vec3  through = clamp(vec3(1.0) + cgGlass.rgb / max(lit, 1e-3), 0.0, 1.0);
        float shade   = min(b, nb);
        float bDark   = clamp(1.0 - 0.5 * shadowIntensity + glowVec.b, 0.0, 1.0);
        float share   = (shade - min(bDark, nb)) / max(shade, 1e-3);
        shadedAlbedo *= mix(vec3(1.0), ss_glassLight(through), clamp(ss_tintStrength * share, 0.0, 1.0));
    }
#endif

    outColor = applyFogAndShadowFromBrightness(vec4(shadedAlbedo, 1.0),
        clamp(fogAmount - 50.0 * murkiness, 0.0, 1.0), min(b, nb), worldPos.xyz);
    outColor.rgb = applyUnderwaterEffects(outColor.rgb, murkiness);

    float bloomMask = 0.0;

    // SheyderMod: the SubSurface backlight is an ADDITIVE rim that lives on the thin, alpha-tested
    // foliage silhouette -- which is exactly where the deferred marker (glow.g) is diluted. glow is
    // G-buffer attachment 1, alpha-blended (SrcAlpha, 1-SrcAlpha), so a half-covered leaf edge writes a
    // half-strength marker and the relight decodes a fractional `mark` there. Folding the rim into the
    // mark-crossfaded litRgb below would then throw most of it away on the very pixels it is meant for
    // (the bright edge reads "covered" -- see the forward path in chunkopaque.fsh, which composites the
    // rim per fragment and has no such crossfade). So capture the rim as a separate delta and re-apply
    // it AFTER the crossfade (see the tail), at full strength. The sun-shadow gate is untouched: it is
    // baked into `add` inside tl_backlight (the `lit` term from b, plus the view->sun cone and the
    // foliage flag), so the rim is still 0 wherever the leaf is sun-shadowed -- this only stops the
    // marker dilution from swallowing it. Purely additive, so it can never darken an edge.
    vec3  subAdd   = vec3(0.0);
    float subBloom = 0.0;
#if SHADOWQUALITY > 0
    {
        vec3  preRgb   = outColor.rgb;
        float preBloom = bloomMask;
        // The backlight base is the RAW albedo: the lit colour with the fill's vertex light divided back
        // out (the same interpolated light multiplied it in, so quad seams cancel exactly).
        vec3  rawAlbedo = clamp(albedo / max(vtxLight, vec3(1e-4)), 0.0, 1.0);
        tl_applyBacklightValue(outColor.rgb, bloomMask, rawAlbedo, worldPos.xyz, b, glowVec.b, nrm4.w);
        subAdd   = outColor.rgb - preRgb;   // the rim, un-weighted (0 for non-foliage / sun-shadowed)
        subBloom = bloomMask    - preBloom;
        outColor.rgb = preRgb;              // take it back out of the mark-weighted base
        bloomMask    = preBloom;
    }
#endif

    // The fills' glow.r payload (deferredreflective.fsh): which fill wrote the pixel, and its reflective multiplier.
    float drP;
    float drBand = dr_decode(glowVec, drP);

    if (specularStrength > 0.0) {
        float sunShadow = 1.0;
#if SHADOWQUALITY > 0
        sunShadow = df_sunShadow;
#endif
        // The tint hue the forward shaders use: chunkopaque the raw texture colour (gColor / vertex light),
        // chunktopsoil its lit composite (gColor itself).
        vec3 specAlbedo = dr_isTopsoil(drBand) ? albedo : albedo / max(vtxLight, vec3(1e-4));
        sm_applySpecularValue(outColor.rgb, bloomMask, specMap, specAlbedo, normal, worldPos.xyz, sunShadow, max(fogAmount, murkiness));
    }

    // SheyderMod: vanilla reflective shine (metal blocks, chiseled metal, ingot/plate piles, crystals, snow/frost
    // topsoil) at the forward shaders' point in the chain: the finished pixel after Specular, faded by the same fog
    // and brightness b. Its glow joins the output glow below.
    float reflGlow = 0.0;
#if SHINYEFFECT > 0
    dr_apply(outColor.rgb, reflGlow, drBand, drP, fogAmount, b, vtxLight);
#endif

    // SheyderMod: dynamic shadow cubes. Runs on the finished pixel because it only takes light
    // away, measured against the fill's own mixed brightness (mixLum, from the vertex light) -- outColor
    // already carries fog and the effects above. glowVec.b is the fill's baked block-light brightness --
    // with mixLum it caps the removal to the lantern share of the pixel so the dynamic shadows never
    // darken sunlight (see dl_applyFactor's tail).
    //
    // The cube sampling already ran at half resolution into dl_shadowTex, so this only applies the
    // occlusion factor upsampled above. dl_count > 0 gates it: when the shadow pass did not run, dl_count
    // is forced to 0, so nothing is applied. The upsampled factor is kept: the lamp glint below fades with
    // the same (blurred) visibility.
    //
    // A glowing surface takes no shadow (glow.r is its glow level), and the unshadowed-light map is the layer the
    // shadow cannot take (ul_sample) -- read only where a shadow actually falls, so the rest of the frame pays
    // nothing for it.
    float dlBlocked = 0.0;
    if (dl_count > 0)
    {
        dlBlocked = factors.x * dl_emissiveExempt(glowLvl);
        vec3 keepLight = vec3(0.0);
        if (ul_on > 0 && dlBlocked > 0.0) keepLight = ul_sample(worldPos.xyz, normal);
        dl_applyFactor(outColor.rgb, dlBlocked, vtxLight, mixLum, max(fogAmount, murkiness), glowVec.b, keepLight);
    }

    // Lamp specular: added after the shadow, so the darkening does not touch it -- its own visibility is
    // folded in here instead. The factor pass handed over the highlight RELATIVE to the strongest light
    // arriving (shape + each lamp's weight); this scales it by
    //   (1 - dlBlocked) -- the share of that light that gets through, from the depth-aware, BLURRED factor,
    //                      so the glint fades across the soft penumbra together with the diffuse shadow
    //                      instead of running hard into it, and is 0 in full shadow;
    //   lampLum         -- the brightness the lamps really have at this pixel: the fill's block brightness
    //                      (glow.b = max(glow, point, block) - sun/2, the engine's own flood-filled light)
    //                      less its level-0 floor. So the glint ends exactly where the visible lamp light
    //                      does (step by step, round corners), dims with it, a candle glints like a candle,
    //                      and in daylight the lamp's highlight recedes as its light does.
    // Tinted like the sun's glint (half toward the surface hue) and additionally by the light's own colour,
    // so a torch glints warm. Feeds the bloom mask the same way.
    if (dl_count > 0 && dl_lampSpecular > 0.0 && specMap > 0.0) {
        float lampGlint = texture(dl_specTex, texcoord).r;
#if SHADOWQUALITY > 0
        float lampLum = max(glowVec.b - dl_lightFloor, 0.0);
#else
        float lampLum = 1.0;   // no block brightness here; the factor pass folded in the analytic one
#endif
        float lampLit = lampGlint * lampLum * (1.0 - dlBlocked);
        if (lampLit > 0.0) {
            vec3 glint = lampLit * specMap * dl_lampSpecular * (1.0 - max(fogAmount, murkiness))
                       * mix(vec3(1.0), sm_hue(albedo), SM_TINT) * sm_hue(vtxLight);
            outColor.rgb += glint;
            bloomMask += sm_bloomFeed(glint);
        }
    }

    // Debug: the unshadowed-light map on its own, raw like Deferred's baked-block-light view (with no lamp nearby
    // the two must match), purple outside the window it covers. Replaces the lit colour and the SubSurface rim.
    if (ul_debug > 0) {
        outColor.rgb = ul_covers(ul_local(worldPos.xyz, normal)) ? ul_sample(worldPos.xyz, normal)
                                                                 : vec3(0.25, 0.0, 0.25);
        subAdd = vec3(0.0);
    }

    // Debug: the Shadow Color weight on its own (white = full shadow colour), before weather and strength.
    if (sc_debug > 0) {
        outColor.rgb = vec3(scW);
        subAdd = vec3(0.0);
    }

    // Debug: the cloud transmittance on its own (white = no cloud between the pixel and the light), before strength.
#if SHADOWQUALITY > 0
    if (cs_debug > 0) {
        outColor.rgb = vec3(df_cloudT);
        subAdd = vec3(0.0);
    }

    // Debug: colored glass -- the colour the direct sun light takes here (white = open sun, the glass colour where it
    // passed glass) times how much of it arrives, light grey where the pixel lies outside this frame's glass box (the
    // box the receivers read the colour map in), black in shadow.
    if (ss_on > 0 && ss_tintDebug > 0) {
        float lit = sunOcc >= 0.0 ? 1.0 - sunOcc : 0.0;
        vec3  through = clamp(vec3(1.0) + cgGlass.rgb / max(lit, 1e-3), 0.0, 1.0);
        outColor.rgb = (cgGlass.a > 0.0 ? through : vec3(0.6)) * lit;
        subAdd = vec3(0.0);
    }
#endif

    // Overexposure glare, same as the forward chunk shaders (see chunkopaque.fsh).
    bloomMask += ox_glare;

    float glow = 0.0;
#if SHINYEFFECT > 0

    glow = pow(max(0.0, dot(normal, lightPosition)), 6.0) * 0.125 * shadowIntensity * (1.0 - fogAmount - murkiness);
#endif

    vec3 litRgb = outColor.rgb;
    // Base (with Specular + dynamic shadows) is crossfaded by the deferred weight; the SubSurface rim
    // is added on top afterwards, so the marker dilution at foliage edges can no longer swallow it.
    outColor     = vec4(mix(ptColor.rgb, litRgb, mark) + subAdd, color.a);
    outGlow      = mix(ptGlow, vec4(glowLvl + glow + reflGlow, 0.0, clamp(bloomMask, 0.0, 1.0), min(1.0, fogAmount + color.a)), mark);
    outGlow.b    = clamp(outGlow.b + subBloom, 0.0, 1.0);   // the rim's bloom survives the crossfade too

    outGPosition = vec4(viewPos.xyz, ptGPos.w + murkiness * mark);
}
