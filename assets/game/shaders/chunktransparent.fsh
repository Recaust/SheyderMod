#version 330 core
#extension GL_ARB_explicit_attrib_location: enable
// SheyderMod: the dynamic-shadow lookup's textureGather (see dynshadowapply.fsh); core from 4.00.
#extension GL_ARB_texture_gather : enable

// SheyderMod: vendored engine chunktransparent.fsh (glass, ice, spider webs, hot-spring mats, wall carvings)
// with one mod hook: the dynamic shadows are RECEIVED here, forward, per fragment -- this pass never goes
// through the deferred G-buffer, so the half-res shadow factor cannot reach it. Behind SHEYDER_DL_FORWARD,
// which DeferredShaderPatch injects only while the hook that feeds the cube payload (TransparentReceiverPatch)
// is bound. Re-sync against the engine copy on updates.

#ifndef SHEYDER_DL_FORWARD
#define SHEYDER_DL_FORWARD 0
#endif

uniform sampler2D terrainTex;

in vec4 rgba;
in vec4 rgbaFog;
in float fogAmount;
in vec2 uv;
in float glowLevel;
in vec4 worldPos;
in vec3 blockLight;
in vec3 vertexPos;

in float normalShadeIntensity;
flat in int renderFlags;
flat in vec3 normal;

#include vertexflagbits.ash
#include fogandlight.fsh
#include noise3d.ash
#include colormap.fsh
#include underwatereffects.fsh
#include oit.fsh

// SheyderMod: the dynamic-shadow compute half (cube/cluster samplers, light table, dl_computeBlocked). The
// engine expands includes regardless of #if (and each file only once, so its own noise3d.ash include above
// is dropped there); the #if decides whether the text compiles.
#if SHEYDER_DL_FORWARD > 0
#define DL_COMPUTE
#include dynshadowapply.fsh
#endif

void main()
{
	// When looking through tinted glass you can clearly see the edges where we fade to sky color
	// Using this discard seems to completely fix that
	if (rgba.a < 0.005) discard;

	vec4 texColor = rgba * getColorMapped(terrainTex, texture(terrainTex, uv));

	// >>> SheyderMod: dynamic shadows, received forward. The same occlusion the deferred terrain gets
	// (dl_computeBlocked: the brightest reaching light's blocked fraction), taken off only the LAMP share of
	// this fragment's light -- the sun/moon-floor clamp dl_applyFactor applies to terrain, from this
	// fragment's own exact vertex light. Before fog, like the light it removes. dl_count == 0 (feature off,
	// no lights) skips it whole.
#if SHEYDER_DL_FORWARD > 0
	if (dl_count > 0) {
		float dlBlocked = dl_computeBlocked(worldPos.xyz, normal, 0.0, true);
		if (dlBlocked > 0.0) {
	#if SHADOWQUALITY > 0
			float dlShare = clamp(2.0 * blockBrightness * 1.05 / max(dot(rgba.rgb, vec3(1.0 / 3.0)), 1e-3) - 1.0, 0.0, 1.0);
	#else
			float dlShare = 1.0;
	#endif
			texColor.rgb *= 1.0 - dlBlocked * dlShare;
		}
	}
#endif
	// <<< SheyderMod

	if (psychedelicStrength > Epsilon) texColor = applyPsychedelicEffect(texColor, vertexPos.xyz, 0);

	float murkiness=getUnderwaterMurkiness();
	if (murkiness > 0) {
		texColor = applyFogAndShadowWithNormal(texColor, 0, normal, normalShadeIntensity, 0.45, worldPos.xyz);
		texColor.rgb = applyUnderwaterEffects(texColor.rgb, murkiness);
	} else {
		texColor = applyFogAndShadowWithNormal(texColor, fogAmount, normal, normalShadeIntensity, 0.45, worldPos.xyz);
	}


#if SHINYEFFECT > 0
	float glow=0;
	texColor = mix(applyReflectiveEffect(texColor, glow, renderFlags, uv, normal, worldPos, worldPos, blockLight), texColor, min(1, 2 * fogAmount));
#endif

    OIT(texColor, glowLevel);

}
