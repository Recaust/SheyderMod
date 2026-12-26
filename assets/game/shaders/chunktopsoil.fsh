#version 330 core

// SheyderMod: vendored engine chunktopsoil.fsh (soil / grass-overlay pass) with mod hooks:
// the deferred G-buffer fill / relight path and the Specular highlight (compositing the dirt
// base under the grass overlay). Mod additions are wrapped in SheyderMod markers; re-sync
// against the engine copy on updates.

uniform sampler2D terrainTex;
uniform sampler2D terrainTexLinear;

uniform float alphaTest = 0.01;
uniform vec2 blockTextureSize;
uniform vec3 sunPosition;

// SheyderMod: baked block-light debug view (0 = normal, 1 = show only the flood-filled lantern/torch
// light). Pushed by DeferredRenderer to both terrain programs.
uniform int sm_debugBakedBlock;

// SheyderMod: Deferred performance-mode compile-time gate.
#ifndef SHEYDER_DEFERRED
#define SHEYDER_DEFERRED 0
#endif

in vec4 rgba;
in vec4 rgbaFog;
in float fogAmount;
in vec2 uv;
in vec2 uv2;
in float glowLevel;
in vec3 blockLight;
// SheyderMod: raw baked block-light colour from the vertex stage (rgbaLightIn.rgb), for the debug view.
in vec3 sm_bakedBlockLight;
in vec4 worldPos;
in vec3 vertexPosition;

flat in int renderFlags;
in vec3 normal;
in vec4 gnormal;



layout(location = 0) out vec4 outColor;
layout(location = 1) out vec4 outGlow;
#if SSAOLEVEL > 0
in vec4 fragPosition;
layout(location = 2) out vec4 outGNormal;
layout(location = 3) out vec4 outGPosition;
#endif

#include vertexflagbits.ash
#include fogandlight.fsh
#include colormap.fsh
#include noise3d.ash
#include underwatereffects.fsh

// SheyderMod: Specular highlight include
#include specular.fsh

// SheyderMod: vanilla reflective sparkle under Deferred (worked out by the fill, applied by the relight)
#include deferredreflective.fsh

// SheyderMod: the deferred fill's glow.r -- the vertex glow level where the fragment glows itself (no vanilla topsoil
// does), otherwise a topsoil band, so the relight knows the pixel is topsoil. For a reflective (snow/frost) fragment
// it carries vanilla's sparkle from the forward tail below as t = 3 * noise * mean(blockLight); the relight multiplies
// by max(1, 1 + t * light hue) -- blockLight is the vertex light before its brightness fix, so its hue is the fill's
// vertex light hue. The plain band where nothing applies: no sparkle, noise <= 0 (vanilla's max(1, ...) leaves the
// pixel alone), or no normal (vanilla would normalize a zero vector).
float sm_fillGlowR()
{
	if (glowLevel > 0.001) return glowLevel;
#if SHINYEFFECT > 0
	if ((renderFlags & ReflectiveBitMask) > 0 && dot(normal, normal) > 1e-8) {
		vec3 worldVec = normalize(worldPos.xyz);
		float angle = 2 * dot(normalize(normal), worldVec);
		angle += gnoise(vec3(uv.x*500, uv.y*500, worldVec.z/10)) / 7.5;
		float t = 3.0 * gnoise(vec3(worldVec.x/10 + angle, worldVec.y/10 + angle, worldVec.z/10 + angle))
		        * dot(blockLight, vec3(1.0 / 3.0));
		if (t > 0.0) return dr_encode(DR_BAND_SOIL, log2(1.0 + t));
	}
#endif
	return dr_encode(DR_BAND_SOIL_PLAIN, 0.0);
}

// SheyderMod: deferred G-buffer fill (topsoil variant), shared by the runtime and performance-mode paths.
void sm_deferredFill(vec3 albedo, vec3 vtxLight)
{
	float aTestD = rgbaFog.a + max(0.0, 1.0 - rgba.a) * min(1.0, rgbaFog.a * 10.0);
#if NORMALVIEW == 0
	if (aTestD < alphaTest || rgbaFog.a < 0.005) discard;
#endif
	float bb = 0.0;
#if SHADOWQUALITY > 0
	bb = blockBrightness;
#endif
	// Gated so the reads are free while no specular (sun or lamp) can show.
	float specD = 0.0;
	if (sm_specMapOn > 0.0) {
		if (normal.y >= 0) {
			vec2 grassUv = uv2 + vec2(blockTextureSize.x * normal.y, 0);
			specD = mix(texture(specularTex, uv).r,
			            texture(specularTex, grassUv).r,
			            texture(terrainTex, grassUv).a);
		} else {
			specD = texture(specularTex, uv).r;
		}
	}

	outColor = vec4(albedo, rgbaFog.a);
#if SSAOLEVEL > 0
	// gposition.xyz carries the VERTEX LIGHT (rgba.rgb), NOT fragPosition: the relight rebuilds view
	// position from the depth buffer for marked pixels and re-emits Primary[3] itself, so these three
	// channels would otherwise go unread. Same packing as chunkopaque.fsh (see there for why it is the
	// light and not the raw albedo); the relight rebuilds the raw albedo as gColor / light.
	outGPosition = vec4(vtxLight, fogAmount * 2 + glowLevel);
	outGNormal = gnormal;
#endif
	// glow.a is the SrcAlpha the opaque stage blends attachments 0/1 with (0/1 = SrcAlpha,1-SrcAlpha;
	// 2/3 = overwrite). The deferred marker lives in glow.g, so a glow.a below 1 dilutes the marker
	// toward 0 -- and the relight decodes mark = clamp(-glow.g - 1, 0, 1), so once glow.a drops under
	// ~0.5 the pixel is no longer relit and passes through as RAW, unfogged albedo. rgbaFog.a is the
	// distance-fade-to-sky ramp (falls 1->0 across the outer ~4% of the view distance), so using it
	// raw made distant topsoil stop receiving fog and stand out sharp against the fogged terrain
	// around it (most visible against the Devastation's dense fog). Mirror chunkopaque.fsh: add the
	// fog weight so the marker stays intact wherever the pixel is fogged (fogAmount high -> glow.a
	// ~= 1 -> mark = 1 -> fully relit + fogged); the fill's own alpha-test discard still cuts the
	// hard fade-to-sky at the very edge.
	outGlow = vec4(sm_fillGlowR(), -(2.0 + specD), bb, min(1.0, fogAmount + rgbaFog.a));
}

void main()
{
	vec4 soilTex = texture(terrainTex, uv);
	vec4 brownSoilColor = soilTex * rgba;

      	if (normal.y >= 0) {
      		 // Top (normal.y == 1) or Sides (normal.y == 0)
      		vec4 grassTex = getColorMapped(terrainTexLinear, texture(terrainTex, uv2 + vec2(blockTextureSize.x * normal.y, 0)));
      		vec4 grassColor = grassTex * rgba;
      		outColor = brownSoilColor * (1 - grassColor.a) + grassColor * grassColor.a;
      	} else {
      		 // Bottom
      		outColor = applyFog(brownSoilColor, fogAmount);
	}

	// SheyderMod: raw composited albedo for the specular tint
	vec3 smAlbedo = outColor.rgb;

	if (psychedelicStrength > Epsilon) outColor = applyPsychedelicEffect(outColor, vertexPosition*2, 0);
	if (glitchStrength > Epsilon) outColor = applyRustEffect(outColor, normal, vertexPosition, 1);

	// >>> SheyderMod: baked block-light debug view -- lantern/torch light on its own, no deferred
	// marker so the relight passes it through (works whether Deferred is on or off).
#if NORMALVIEW == 0
	if (sm_debugBakedBlock > 0) {
		outColor = vec4(sm_bakedBlockLight, 1.0);
		// Keep the SAME occluder G-buffer a normal solid pixel writes -- only gColor changes (see the
		// chunkopaque note): writing albedo/zero here made the sun/moon and water leak through the
		// ground because the screen-space passes read gPosition as the terrain position.
		outGlow  = vec4(glowLevel, 0.0, 0.0, 1.0);
#if SSAOLEVEL > 0
		outGNormal   = gnormal;
		outGPosition = vec4(fragPosition.xyz, fogAmount * 2 + glowLevel);
#endif
		return;
	}
#endif
	// <<< SheyderMod

	// >>> SheyderMod: Deferred Lighting. See chunkopaque.fsh: when Deferred is enabled the
	// SHEYDER_DEFERRED compile replaces this whole forward tail with the raw G-buffer fill; there is
	// no runtime toggle, so reflective topsoil is deferred too; its sparkle is kept (sm_fillGlowR).
#if SHEYDER_DEFERRED > 0 && SSAOLEVEL > 0 && NORMALVIEW == 0
	sm_deferredFill(outColor.rgb, rgba.rgb);
#else
	// <<< SheyderMod

	float murkiness = getUnderwaterMurkiness();

	#if SHADOWQUALITY > 0
	float intensity = 0.34 + (1 - shadowIntensity)/8.0; // this was 0.45, which makes shadow acne visible on blocks
	// SheyderMod: Overexposure per-fragment inputs (consumed inside applyFogAndShadowWithNormal)
	ox_prepare(normal, blockBrightness);
	#else
	float intensity = 0.45;
	ox_prepare(normal, 0.0);
	#endif

	float normalShadeIntensity = isUnshadedNormal(renderFlags) ? 0.0 : 1.0;
	outColor = applyFogAndShadowWithNormal(outColor, clamp(fogAmount - 50*murkiness, 0, 1), normal, normalShadeIntensity, intensity, worldPos.xyz);
	outColor.rgb = applyUnderwaterEffects(outColor.rgb, murkiness);

	// SheyderMod: bloom mask accumulator (Specular glint -> outGlow.b)
	float bloomMask = 0.0;

	// SheyderMod: apply Specular highlight (dirt base composited under grass overlay by grass alpha)
	if (specularStrength > 0.0) {
		// Resolve specular intensity first (cheap texture reads); only sample the expensive
		// shadow map if this pixel can actually receive a highlight (specular + sun-facing).
		//   normal.y >= 0 -> top/sides: blend dirt base (uv) under grass overlay (uv2) by the
		//                    grass alpha, mirroring the color composite above.
		//   normal.y <  0 -> bottom face: pure dirt at uv.
		float specMap;
		if (normal.y >= 0) {
			vec2 grassUv = uv2 + vec2(blockTextureSize.x * normal.y, 0);
			specMap = mix(texture(specularTex, uv).r,
			              texture(specularTex, grassUv).r,
			              texture(terrainTex, grassUv).a);
		} else {
			specMap = texture(specularTex, uv).r;
		}

		// murkiness > 0 only when a water surface is IN FRONT of this fragment -> submerged terrain
		// seen through the surface from above. murkiness < 1.0 in the gate skips the expensive
		// getBrightnessFromShadowMap() PCF on fully underwater fragments (it is sampled ONLY for the
		// specular here), and folding murkiness into the fog argument fades the glint out across the
		// waterline so it is not visible underwater. murkiness is already computed above for the
		// engine's underwater shading, so this is free.
		if (specMap > 0.0 && dot(normal, sunPosition) > 0.0 && murkiness < 1.0) {
			// SUN-ONLY gate: getBrightnessFromShadowMap() runs the PCF and stashes the block-light-free
			// sun shadow into sm_sunShadowBright (canonical rationale + the no-shadow-map=1 fallback are
			// in chunkopaque.fsh). Read THAT so light sources never open the gate indoors nor close it
			// on sunlit ground.
			getBrightnessFromShadowMap();
			sm_applySpecularValue(outColor.rgb, bloomMask, specMap, smAlbedo, normal, worldPos.xyz, sm_sunShadowBright, max(fogAmount, murkiness));
		}
	}

	outColor.a = rgbaFog.a;

	float aTest = outColor.a;
	aTest += max(0.0, 1 - rgba.a) * min(1, outColor.a * 10);
#if NORMALVIEW == 0	
	 // Fade to sky color
         // Also, when looking through tinted glass you can clearly see the edges where we fade to sky color; using the outColor.a < 0.005 discard seems to completely fix that
	if (aTest < alphaTest || outColor.a < 0.005) discard;
#endif


	float glow = 0;

#if SHINYEFFECT > 0
	if ((renderFlags & ReflectiveBitMask) > 0) {
		vec3 worldVec = normalize(worldPos.xyz);
	
		float angle = 2 * dot(normalize(normal), worldVec);
		angle += gnoise(vec3(uv.x*500, uv.y*500, worldVec.z/10)) / 7.5;		
		outColor.rgb *= max(vec3(1), vec3(1) + 3*blockLight * gnoise(vec3(worldVec.x/10 + angle, worldVec.y/10 + angle, worldVec.z/10 + angle)));
	}
	
	glow = pow(max(0.0, dot(normal, lightPosition)), 6) * 0.1 * shadowIntensity * (1 - fogAmount);
#endif	

	

#if SSAOLEVEL > 0
	outGPosition = vec4(fragPosition.xyz, fogAmount * 2 + glowLevel);
	outGNormal = gnormal;
#endif

#if NORMALVIEW > 0
	outColor = vec4((normal.x + 1) / 2, (normal.y + 1)/2, (normal.z+1)/2, 1);	
#endif

    // SheyderMod: Overexposure glare (see chunkopaque.fsh)
    bloomMask += ox_glare;

    // SheyderMod: outGlow.b = bloom mask
    outGlow = vec4(glowLevel + glow, 0, clamp(bloomMask, 0.0, 1.0), outColor.a);
#endif   // SheyderMod: end of the deferred performance-mode exclusion
}