#version 330 core
#extension GL_ARB_explicit_attrib_location: enable

// SheyderMod: vendored engine instanced.fsh (instanced block meshes -- the mechanical power network: axles,
// gears, windmill rotors, ...) with mod hooks, so these blocks are lit like the terrain around them: Shadow
// Color, Overexposure (+ its glare in the bloom mask), and the dynamic-shadow lantern share for the deferred
// relight, as in entityanimated.fsh / standard.fsh. Re-sync against the engine copy on updates.

in vec4 color;
in vec2 uv;
in vec4 rgbaFog;
in float fogAmount;
in float glowLevel;
flat in int renderFlags;
in vec3 normal;
in vec4 worldPos;

layout(location = 0) out vec4 outColor;
layout(location = 1) out vec4 outGlow;
#if SSAOLEVEL > 0
in vec4 fragPosition;
in vec4 gnormal;
layout(location = 2) out vec4 outGNormal;
layout(location = 3) out vec4 outGPosition;
#endif

// SheyderMod: Deferred compile-time gate (DeferredShaderPatch). Only gates the dynamic-shadow share
// below, which only the deferred relight decodes.
#ifndef SHEYDER_DEFERRED
#define SHEYDER_DEFERRED 0
#endif

uniform sampler2D tex;
uniform float alphaTest = 0.1;

#include fogandlight.fsh
// SheyderMod: Shadow Color (sc_apply), pushed by ShadowColorFeature as into the deferred relight.
#include shadowcolor.fsh

void main () {
  outColor = texture(tex, uv) * color;
  if (outColor.a < alphaTest) discard;

  // SheyderMod: applyFogAndShadowWithNormal(outColor, fogAmount, normal, normalShadeIntensity, 0.45, worldPos) split open -- the same
  // shadow and normal shade, with their parts at hand for Shadow Color (the deferred relight's tint, on the lit
  // albedo before the shadow darkens it) and Overexposure (ox_prepare; ox_apply runs inside the fog helper).
  float normalShadeIntensity = isUnshadedNormal(renderFlags) ? 0.0 : 1.0;
  float b  = getBrightnessFromShadowMap();   // stashes sm_sunShadowBright (block light not folded in)
  float nb = getBrightnessFromNormal(normal, normalShadeIntensity, 0.45);
  float lightMean = dot(color.rgb, vec3(1.0 / 3.0));   // the vertex light's brightness
#if SHADOWQUALITY > 0
  float scW = sc_apply(outColor.rgb, sm_sunShadowBright, nb, lightMean, blockBrightness);
  // Without shadow maps Overexposure is off (ox_Strength 0, ox_apply returns at once) -- nothing to prepare then.
  ox_prepare(normal, blockBrightness);
#endif
  outColor = applyFogAndShadowFromBrightness(outColor, fogAmount, min(b, nb), worldPos.xyz);
#if SHADOWQUALITY > 0
  if (sc_debug > 0) outColor.rgb = vec3(scW);
#endif

  //outColor = vec4((normal.x + 0.5) / 2, (normal.y + 0.5)/2, (normal.z+0.5)/2, 1);

  // SheyderMod: the Overexposure glare goes into the bloom mask (outGlow.b), as from the terrain -- unless the
  // deferred relight needs that channel for the lantern share below (it passes these pixels through, bloom-less).
  outGlow = vec4(glowLevel, 0, clamp(ox_glare, 0.0, 1.0), outColor.a);
  // SheyderMod: dynamic-shadow lantern share for the deferred relight (see entityanimated.fsh). Without it the
  // relight cannot tell this pixel's lamp light from its sky/moon light and a lamp's shadow takes all of it --
  // mechanical parts went black in it at night and indoors. 0 while sun/moon out-brighten the lamps, 1 for a
  // lamp-only pixel, packed into glow.b as -(0.5 + 0.5*share).
#if SHEYDER_DEFERRED > 0 && SSAOLEVEL > 0 && SHADOWQUALITY > 0
  float smLanternShare = clamp(2.0 * blockBrightness * 1.05 / max(lightMean, 1e-3) - 1.0, 0.0, 1.0);
  outGlow.b = -(0.5 + 0.5 * smLanternShare);
#endif

#if SSAOLEVEL > 0
	outGPosition = vec4(fragPosition.xyz, fogAmount + glowLevel);
	outGNormal = gnormal;
#endif

#if NORMALVIEW > 0
	outColor = vec4((normal.x + 1) / 2, (normal.y + 1)/2, (normal.z+1)/2, 1);
#endif

}
