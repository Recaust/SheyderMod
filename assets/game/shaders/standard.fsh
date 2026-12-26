#version 330 core
#extension GL_ARB_explicit_attrib_location: enable

// SheyderMod: vendored engine standard.fsh (generic block / item / entity pass) with a mod hook:
// the Specular highlight (inlined here, not #included, because FpHands recompiles this shader
// before the mod's shader includes are registered). Re-sync against the engine copy on updates.

layout(location = 0) out vec4 outColor;
layout(location = 1) out vec4 outGlow;
#if SSAOLEVEL > 0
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
uniform float extraGodray = 0;
uniform float alphaTest = 0.001;
uniform float ssaoAttn = 0;
uniform int applySsao = 1;
uniform int applyTexture = 1;
uniform int tempGlowMode;

// Texture overlay "hack"
// We only have the base texture UV coordinates, which, for blocks and items in inventory is the block or item texture atlas, but none uv coords for a dedicated overlay texture
// So lets remove the base offset (baseUvOrigin) and rescale the coords (baseTextureSize / overlayTextureSize) to get useful UV coordinates for the overlay texture
uniform sampler2D tex2dOverlay;
uniform float overlayOpacity;
uniform vec2 overlayTextureSize;
uniform vec2 baseTextureSize;
uniform vec2 baseUvOrigin;
uniform int normalShaded;
uniform int skyShaded;
uniform float damageEffect = 0;
#if defined(ALLOWDEPTHOFFSET)
#if ALLOWDEPTHOFFSET > 0
uniform float depthOffset;
#endif
#endif
uniform vec4 averageColor;

in vec2 uv;
in vec4 color;
in vec4 rgbaFog;
in float fogAmount;
in float glowLevel;
in vec4 rgbaGlow;
in vec4 camPos;
in vec4 worldPos;
in vec3 normal;
flat in int renderFlags;


#include fogandlight.fsh
#include noise2d.ash
#include underwatereffects.fsh

// SheyderMod: sun direction (pushed by SpecularBindPatch; stock standard has none)
uniform vec3 sunPosition;

// SheyderMod: Specular highlight -- specular.fsh's sm_applySpecularValue inlined (NOT #included: FpHands
// recompiles standard before the mod includes are registered), without the bloom mask this shader has
// none of. Keep in sync with specular.fsh and entityanimated.fsh.
uniform sampler2D specularTex;
uniform float specularStrength;
uniform float sm_specMapOn;   // 1 while any glint can show (sun or lamps): the map is read then
uniform vec3 sm_eyeOffset;
const float SM_TINT = 0.5;

void sm_applySpecularValue(inout vec3 color, float specMap, vec3 albedo, vec3 N, vec3 wpos,
                           float shadowB, float fog)
{
    if (specMap <= 0.0) return;          // non-specular pixel
    if (fog >= 1.0)     return;          // fully fogged out

    float NdotL = max(dot(N, sunPosition), 0.0);
    if (NdotL <= 0.0) return;            // face away from the sun

    float shadowGate = smoothstep(0.7, 0.95, shadowB);
    if (shadowGate <= 0.0) return;       // shadowed/penumbra

    // wpos is render-origin-relative (origin = player feet), the camera sits at sm_eyeOffset.
    vec3 V = normalize(sm_eyeOffset - wpos);
    vec3 H = normalize(sunPosition + V);
    float NdotH = max(dot(N, H), 0.0);

    // pow(NdotH, 64) via repeated squaring (6 muls, no transcendental).
    float e = NdotH * NdotH;
    e *= e;
    e *= e;
    e *= e;
    e *= e;
    e *= e;

    float amount = e * smoothstep(0.0, 0.15, NdotL) * specMap * specularStrength * shadowGate * (1.0 - fog);

    // Tint the white glint halfway toward the albedo hue.
    color += amount * mix(vec3(1.0), albedo / max(max(albedo.r, albedo.g), max(albedo.b, 1e-4)), SM_TINT);
}
// SheyderMod end

void main() {
	float b = 1;
	
	if (damageEffect > 0) {
		float f = cnoise2(floor(vec2(uv.x, uv.y) * 4096) / 4);
		if (f < damageEffect - 1.3) discard;
		b = min(1, f * 1.5 + 0.65 + (1-damageEffect));
	}

	if (overlayOpacity > 0) {
		vec2 uvOverlay = (uv - baseUvOrigin) * (baseTextureSize / overlayTextureSize);

		vec4 col1 = texture(tex2dOverlay, uvOverlay);
		vec4 col2 = texture(tex, uv);

		float a1 = overlayOpacity * col1.a  * min(1, col2.a * 100);
		float a2 = col2.a * (1 - a1);

		outColor = vec4(
		  (a1 * col1.r + col2.r * a2) / (a1+a2),
		  (a1 * col1.b + col2.g * a2) / (a1+a2),
		  (a1 * col1.g + col2.b * a2) / (a1+a2),
		  a1 + a2
		) * color;

	} else {
		if (applyTexture > 0) {
			outColor = texture(tex, uv) * color;
		} else {
			outColor = color;
		}
	}

#if BLOOM == 0
	outColor.rgb *= 1 + glowLevel;
#endif

	if (tempGlowMode == 1) {
		float f = (averageColor.r+averageColor.g+averageColor.b) / (rgbaGlow.r+rgbaGlow.g+rgbaGlow.b);
		f=max(f,0.6);
		// Use multiply so some texture is still visible, use 'f' to adjust to same brightness
		outColor.rgb = mix(outColor.rgb, outColor.rgb * rgbaGlow.rgb / f, min(1.5, glowLevel*2));
		
	} else {
		outColor.rgb = mix(outColor.rgb, rgbaGlow.rgb, glowLevel * rgbaGlow.a);
	}

	if (normalShaded > 0 && !isUnshadedNormal(renderFlags)) {
		float b = min(1, getBrightnessFromNormal(normal, 1, 0.45) + min(0.5, glowLevel));
		outColor *= vec4(b, b, b, 1);
	}
	
	float murkiness=skyShaded > 0 ? getSkyMurkiness() : getUnderwaterMurkiness();
	if (murkiness > 0) {
		outColor = applyFogAndShadow(outColor, 0);
		outColor.rgb = applyUnderwaterEffects(outColor.rgb, murkiness);	
	} else {	
		outColor = applyFogAndShadow(outColor, fogAmount);
	}

	// SheyderMod: Specular (held/dropped items, placed-BE renderers, firepit pot). The map once, for the sun
	// glint here and the lamp hand-over below; the sun-shadow lookup and the raw albedo for the tint only for a
	// shiny texel facing the sun.
	float smSpecMap = sm_specMapOn > 0.0 ? texture(specularTex, uv).r : 0.0;
	if (specularStrength > 0.0 && smSpecMap > 0.0) {
		vec3 smN = normalize(normal);
		if (dot(smN, sunPosition) > 0.0) {
		#if SHADOWQUALITY > 0
			// Crash-safe sun-shadow term from base-only fogandlight symbols (sm_sunShadowBright is mod-only).
			float smSunB = clamp(getBrightnessFromShadowMap() - blockBrightness, 0.0, 1.0);
		#else
			float smSunB = 1.0;
		#endif
			sm_applySpecularValue(outColor.rgb, smSpecMap, texture(tex, uv).rgb, smN, worldPos.xyz, smSunB, max(fogAmount, murkiness));
		}
	}

#if NORMALVIEW == 0
	if (outColor.a < alphaTest) discard;
#endif
	
	float glow = 0;
#if SHINYEFFECT > 0	
	outColor = mix(applyReflectiveEffect(outColor, glow, renderFlags, uv, normal, worldPos, camPos, vec3(1)), outColor, min(1, 2 * fogAmount));
	glow = pow(max(0.0, dot(normal, lightPosition)), 6) / 8 * shadowIntensity * (1 - fogAmount);
#endif

#if SSAOLEVEL > 0
	if (applySsao > 0) {
		outGPosition = vec4(camPos.xyz, fogAmount + glowLevel);
	} else {
		outGPosition = vec4(camPos.xyz, 1);
	}
	outGNormal = vec4(gnormal.xyz, ssaoAttn);
	
#endif

#if NORMALVIEW > 0
	outColor = vec4((normal.x + 1) / 2, (normal.y + 1)/2, (normal.z+1)/2, 1);	
#endif

	outColor.rgb *= b;
	outGlow = vec4(glowLevel + glow, extraGodray - fogAmount, 0, outColor.a);
	// SheyderMod: dynamic-shadow lantern share for the deferred relight (see entityanimated.fsh).
#if SHEYDER_DEFERRED > 0 && SSAOLEVEL > 0 && SHADOWQUALITY > 0
	float smLanternShare = clamp(2.0 * blockBrightness * 1.05 / max(dot(color.rgb, vec3(1.0 / 3.0)), 1e-3) - 1.0, 0.0, 1.0);
	outGlow.b = -(0.5 + 0.5 * smLanternShare);

	// SheyderMod: lamp specular for the deferred relight -- the same hand-over as entityanimated.fsh. Here glow.g
	// is the engine's godray weight (extraGodray - fogAmount), which the relight puts back as 0 on these texels
	// only: shiny texels near a lamp, a hair more godray where fog sits on them.
	if (smSpecMap > 0.0 && outGlow.a >= 0.999) {
		float smSpecQ = floor(smSpecMap * 31.0 + 0.5);
		if (smSpecQ > 0.0) {
			outGlow.g = -(0.5 + (smSpecQ * 32.0 + floor(clamp(blockBrightness, 0.0, 1.0) * 31.0 + 0.5)) / 2048.0);
			outGlow.b -= 1.0;
		}
	}
#endif

#if defined(ALLOWDEPTHOFFSET)
#if ALLOWDEPTHOFFSET > 0
	// This likely tanks performance in any other scenario so we do only only for the first person mode rendering. See also https://www.khronos.org/opengl/wiki/Early_Fragment_Test#Limitations
	gl_FragDepth = gl_FragCoord.z + depthOffset;

	// A bit hacky: We use ALLOWDEPTHOFFSET for the first person rendering. SSAO seems to break on it, so we disable it
	#if SSAOLEVEL > 0
		outGPosition.w=1;
		// SheyderMod: first-person marker for the dynamic shadows (the held item) -- see entityanimated.fsh.
		#if SHEYDER_DEFERRED > 0
		outGNormal.w = -1.0;
		#endif
	#endif
#endif
#endif
}
