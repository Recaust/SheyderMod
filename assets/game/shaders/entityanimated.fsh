#version 330 core
#extension GL_ARB_explicit_attrib_location: enable

// SheyderMod: vendored engine entityanimated.fsh (animated entity pass) with a mod hook: the
// Specular highlight (inlined here, not #included, because FpHands recompiles this shader before
// the mod's shader includes are registered). Re-sync against the engine copy on updates.

in vec2 uv;
in vec4 color;
in vec4 rgbaFog;
in float fogAmount;
in float glowLevel;
in vec3 vertexPosition;
flat in int renderFlags;
in vec3 normal;
in vec4 worldPos;
in vec3 blockLight;
in vec4 camPos;
in float damageEffect;
in float fragFrostAlpha;

// Our include system is dumb and does not do conditional includes
// So we add a OIT preprocceor test to oit.fsh as well
#include oit.fsh

#if USEOIT==0
	layout(location = 0) out vec4 outColor;
	layout(location = 1) out vec4 outGlow;
	#if SSAOLEVEL > 0
	in vec4 fragPosition;
	in vec4 gnormal;
	layout(location = 2) out vec4 outGNormal;
	layout(location = 3) out vec4 outGPosition;
	#endif
#endif

// SheyderMod: Deferred compile-time gate (DeferredShaderPatch). Only gates the dynamic-shadow share
// below, which only the deferred relight decodes.
#ifndef SHEYDER_DEFERRED
#define SHEYDER_DEFERRED 0
#endif

uniform sampler2D entityTex;
uniform float alphaTest = 0.001;
uniform float glitchEffectStrength;
uniform int entityId;
uniform int glitchFlicker;
#if SHEYDER_DEFERRED > 0 && USEOIT == 0 && SSAOLEVEL > 0
// SheyderMod: the own player's entity id (set by DynamicShadowRenderer when it changes; -1 = none). The engine
// sets entityId per body draw (EntityShapeRenderer.DoRender3DOpaqueBatched), so the own body can be told apart
// here and marked for the dynamic shadows, which keep the player's own lantern off it.
uniform int dl_selfEntityId = -1;
#endif
#if defined(ALLOWDEPTHOFFSET)
#if ALLOWDEPTHOFFSET > 0
uniform float depthOffset;
#endif
#endif

#include vertexflagbits.ash
#include fogandlight.fsh
#include noise3d.ash
#include noise2d.ash
#include underwatereffects.fsh

// SheyderMod: sun direction (pushed by SpecularBindPatch; stock entityanimated has none)
uniform vec3 sunPosition;

// SheyderMod: Specular highlight -- specular.fsh's sm_applySpecularValue inlined (NOT #included: FpHands
// recompiles entityanimated before the mod includes are registered), without the bloom mask this shader
// has none of. Keep in sync with specular.fsh and standard.fsh.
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

	vec4 texColor = texture(entityTex, uv);

	// SheyderMod: raw albedo for the specular tint (before frost/psychedelic/rust/color)
	vec3 smAlbedo = texColor.rgb;

	#if SHADOWQUALITY > 0
	float intensity = 0.34 + (1 - shadowIntensity)/8.0; // this was 0.45, which makes shadow acne visible on blocks
	#else
	float intensity = 0.45;
	#endif
	
	
	//float seed = mod(entityId, 1000) / 5.0; - this is broken on NVIDIA cards O_O
	int eidfloor = (entityId / 100) * 100;
	float seed = (entityId - eidfloor) / 5.0;
		
	texColor = applyFrostEffect(fragFrostAlpha, texColor, normal, vertexPosition + vec3(seed));
	if (psychedelicStrength > Epsilon) texColor = applyPsychedelicEffect(texColor, vertexPosition, 0);
	if (glitchStrength > Epsilon) texColor = applyRustEffect(texColor, normal, vertexPosition + vec3(seed), 0);
	
	texColor *= color;
	texColor.rgb *= b;

#if USEOIT>0
	vec4 outColor;
#endif
	
	float normalShadeIntensity = isUnshadedNormal(renderFlags) ? 0.0 : 1.0;
	float murkiness=getUnderwaterMurkiness();
	if (murkiness > 0) {
		outColor = applyFogAndShadowWithNormal(texColor, 0, normal, normalShadeIntensity, intensity, worldPos.xyz);
		outColor.rgb = applyUnderwaterEffects(outColor.rgb, murkiness);	
	} else {	
		outColor = applyFogAndShadowWithNormal(texColor, fogAmount, normal, normalShadeIntensity, intensity, worldPos.xyz);
	}

	// SheyderMod: Specular (opaque pass only; the _Oit variant carries none). The map once, for the sun glint
	// here and the lamp hand-over below; the sun-shadow lookup only for a shiny texel facing the sun.
#if USEOIT == 0
	float smSpecMap = sm_specMapOn > 0.0 ? texture(specularTex, uv).r : 0.0;
	if (specularStrength > 0.0 && smSpecMap > 0.0) {
		// entityanimated.vsh leaves the normal un-normalized, so normalize before the dot products.
		vec3 smN = normalize(normal);
		if (dot(smN, sunPosition) > 0.0) {
		#if SHADOWQUALITY > 0
			// Crash-safe sun-shadow term from base-only fogandlight symbols (sm_sunShadowBright is mod-only).
			float smSunB = clamp(getBrightnessFromShadowMap() - blockBrightness, 0.0, 1.0);
		#else
			float smSunB = 1.0;
		#endif
			sm_applySpecularValue(outColor.rgb, smSpecMap, smAlbedo, smN, worldPos.xyz, smSunB, max(fogAmount, murkiness));
		}
	}
#endif

	
	if (glitchFlicker >0 && glitchEffectStrength > 0) {
		float g = gnoise(vec3(gl_FragCoord.y / 2.0, gl_FragCoord.x / 2.0, windWaveCounter*30 + entityId * 3));
		outColor.a *= mix(1, clamp(0.7 + g / 2, 0, 1), glitchEffectStrength);
		
		float b = gnoise(vec3(0, 0, windWaveCounter*60 + entityId * 3));
		outColor.a *= mix(1, clamp(b * 10 + 2, 0, 1), glitchEffectStrength);
	}

#if NORMALVIEW == 0
	if (outColor.a < alphaTest) discard;
#endif



	float glow = 0;
#if SHINYEFFECT > 0	
	outColor = mix(applyReflectiveEffect(outColor, glow, renderFlags, uv, normal, worldPos, camPos, vec3(1)), outColor, min(1, 2 * fogAmount));
#endif

#if USEOIT==0 && SSAOLEVEL > 0
	outGPosition = vec4(fragPosition.xyz, fogAmount + glowLevel);
	outGNormal = vec4(gnormal.xyz, 0);
	// SheyderMod: own-player marker for the dynamic shadows (normal .w = -2): the shadow factor pass, which reads
	// this texel anyway, keeps the player's own carried light off their body -- no extra read. The first-person
	// hands overwrite it with -1 below. Every other reader treats a negative value like 0 (see the hand marker).
	#if SHEYDER_DEFERRED > 0
	if (entityId == dl_selfEntityId) outGNormal.w = -2.0;
	#endif
#endif

#if NORMALVIEW > 0
	outColor = vec4((normal.x + 1) / 2, (normal.y + 1)/2, (normal.z+1)/2, 1);	
#endif

	

#if USEOIT > 0
	OIT(outColor, glowLevel+glow);
#else
	outGlow = vec4(glowLevel + glow, 0, 0, color.a);
	// SheyderMod: dynamic-shadow lantern share for the deferred relight, which otherwise has no way to
	// tell a forward pixel's lamp light from its sky/moon light and would black the whole pixel out.
	// Same max-mix inversion as the terrain path (dl_applyFactor): 0 while sun/moon out-brighten the
	// lamps, 1 for a lamp-only pixel. Packed into glow.b (always 0 here otherwise) as -(0.5 + 0.5*share),
	// which no unaware shader writes; the relight decodes it and writes 0 back. Base-only symbols
	// (blockBrightness, color) so the FpHands recompile cannot break on it.
	#if SHEYDER_DEFERRED > 0 && SSAOLEVEL > 0 && SHADOWQUALITY > 0
	float smLanternShare = clamp(2.0 * blockBrightness * 1.05 / max(dot(color.rgb, vec3(1.0 / 3.0)), 1e-3) - 1.0, 0.0, 1.0);
	outGlow.b = -(0.5 + 0.5 * smLanternShare);

	// SheyderMod: lamp specular for the deferred relight, which adds the lamps' glint where the dynamic-shadow
	// factor pass found one (deferredlighting.fsh). It has neither the specular map nor the block brightness of a
	// forward pixel, so a shiny texel hands both over: 5 bits each in glow.g as -(0.5 + code / 2048) -- exact in
	// 16F and above -1, so never read as a deferred marker -- flagged by moving the share code above into its
	// second band, -(1.5 + 0.5*share). Only where this glow write is opaque: a blended one would mix the codes
	// with what lies behind. The relight writes glow.g back as 0.
	if (smSpecMap > 0.0 && outGlow.a >= 0.999) {
		float smSpecQ = floor(smSpecMap * 31.0 + 0.5);
		if (smSpecQ > 0.0) {
			outGlow.g = -(0.5 + (smSpecQ * 32.0 + floor(clamp(blockBrightness, 0.0, 1.0) * 31.0 + 0.5)) / 2048.0);
			outGlow.b -= 1.0;
		}
	}
	#endif
#endif

	
	
#if defined(ALLOWDEPTHOFFSET) && ALLOWDEPTHOFFSET > 0
	// This likely tanks performance in any other scenario so we do only only for the first person mode rendering. See also https://www.khronos.org/opengl/wiki/Early_Fragment_Test#Limitations
	gl_FragDepth = gl_FragCoord.z + depthOffset;
	
	// A bit hacky: We use ALLOWDEPTHOFFSET for the first person rendering. SSAO seems to break on it, so we disable it
	#if USEOIT==0 && SSAOLEVEL > 0
		outGPosition.w=1;
		// SheyderMod: first-person marker for the dynamic shadows. This pixel's depth was pushed toward the
		// eye and drawn with the hand FOV, so it cannot be turned back into a position -- the shadow passes
		// take outGPosition.xyz (its real view-space position) instead, and leave out the entity store, whose
		// self-player body would shadow its own hands. Normal .w is overwrite-blended (exact), and every other
		// reader treats a negative value like 0 (SSAO's leaves test, GTAO's foliage damp/flag, DS foliage).
		#if SHEYDER_DEFERRED > 0
		outGNormal.w = -1.0;
		#endif
	#endif
	
#endif

}