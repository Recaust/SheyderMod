// SheyderMod: vendored engine fogandlight.fsh (shared fog / shadow lighting library) with mod
// hooks: the atmospheric WorldFog is injected into the fog helpers, and a block-light-free sun
// shadow factor (sm_sunShadowBright) is stashed for the Specular gate. Mod additions are wrapped
// in SheyderMod markers; re-sync against the engine copy on updates.

uniform float flatFogDensity;
uniform float flatFogStart;
uniform float viewDistance;
uniform float viewDistanceLod0;

uniform float zNear;
uniform float zFar;
uniform vec3 lightPosition;
uniform float shadowIntensity;

#if SHADOWQUALITY > 0
in float blockBrightness;
in vec4 shadowCoordsFar;
uniform sampler2DShadow shadowMapFar;
uniform float shadowMapWidthInv;
uniform float shadowMapHeightInv;
#endif

#if SHADOWQUALITY > 1
in vec4 shadowCoordsNear;
#endif

// SheyderMod: the near map's sampler from quality 1 on (the engine: from 2). At quality 1 the Sun Shadows feature
// runs a near map of its own, which the deferred relight reads (sunshadowlookup.fsh); every other program leaves
// it unused and the compiler drops it. The engine's Use() binds it at every quality (and finds it either way: its
// uniform scan ignores the #if), so no sampler unit moves.
#if SHADOWQUALITY > 0
uniform sampler2DShadow shadowMapNear;
#endif

const float Epsilon = 0.001;

uniform float windWaveCounter;
uniform float glitchStrength;
uniform float psychedelicStrength;

#include noise3d.ash
#include vertexflagbits.ash
#include fogspheres.ash

// SheyderMod: WorldFog include (applyWorldFog / wf_* uniforms)
#include worldfog.fsh


vec4 applyFrostEffect(float frostAlpha, vec4 texColor, vec3 normal, vec3 noisepos) {
	if (frostAlpha > 0) {
		noisepos = round(noisepos * 32.0) / 32;
		noisepos.xyz *= 1.5;
		
		frostAlpha*=1+max(0.0, normal.y/3);
		frostAlpha *= (valuenoise(noisepos * 2) + valuenoise(noisepos * 12)) * 1.25 - 0.25;
		
		float heretemp = -10;
		float w = clamp((0.333 - heretemp) * 15, 0, 1);
		
		vec3 frostColor = vec3(1);	
		float faw = frostAlpha * w;
		texColor.rgb = texColor.rgb * (1 - faw) + frostColor * faw;
	}
	
	return texColor;
}

vec3 palette( float t ){
     vec3 a = vec3((-sin(windWaveCounter/15.0*1.32456)), cos(1/25.0*0.76354), sin(windWaveCounter/14.5));
     vec3 b = vec3(.75,.25,.65);
     vec3 c = vec3(1.,1.,1.);
     vec3 d = vec3(0.263,0.416,0.557);
     return a*b-tan( 6.28318*(c*t+d) );
}

vec4 applyPsychedelicEffect(vec4 texColor, vec3 rustVec, int sub) {
	if (texColor.a <= 0) return texColor;

	float df = clamp((gl_FragCoord.w*20 - 0.3) * 20, 0.09, 1);
	
	vec3 uv = rustVec;
	
    vec3 uv0 = uv;
    vec3 fcol = vec3(-0.01, -0.01, -0.01);
    float f = max(5, 15.0 * clamp((df + 0.2)/3.0, 0, 1));
    
	float t = windWaveCounter / 15.5;
	
    for (float i =1.0; i<f; i++)
	{
		float luv = length(uv);
        uv.x += sin(uv.y*i-luv+t)/i;
        uv.y += sin(uv.x*i+luv+t)/i;
		uv.z += sin(uv.z*i+luv+t)/i;
   
        float d = luv*exp(-length(uv0));
    
        d = 1/8.0;
        d = pow(0.01+d,1.2);

        vec3 col = cos(palette(luv+i*0.4));
        
        fcol += col*(d + max(0, 0.1-df))/(f/i);
    }
	
	if (sub > 0) fcol = -2*fcol;
	
	float b = min(1, (texColor.r+texColor.g+texColor.b));
	
    vec3 outcolor = mix(texColor.rgb, texColor.rgb + b*fcol.rgb, psychedelicStrength);	

	return vec4(outcolor.r, outcolor.g, outcolor.b, texColor.a);
}

vec4 applyRustEffect(vec4 texColor, vec3 normal, vec3 rustVec, int spotty) {
		float f = clamp(gl_FragCoord.w*3 - 0.3, 0, 1);
		if (f <= 0) return texColor;
		
		float b = clamp(((texColor.r + texColor.g + texColor.b) / 3.0 ) * 10, 0, 1);
		float intensity = b * glitchStrength;
		if (spotty > 0) intensity *= max(0.0, cnoise(vec3(rustVec.x * 0.35, rustVec.y * 0.35, rustVec.z * 0.35)) + 0.3);
		else intensity *= 1.3 * max(0.0, cnoise(vec3(rustVec.x * 1.5, rustVec.y * 1.5, rustVec.z * 0.35)) + 0.35);
		
		if (intensity < 0.01) return texColor;
		
		float uvx = round(rustVec.x * 32.0) / 100.0 / 32;
		float uvy = round(rustVec.y * 32.0) / 100.0 / 32;
		float uvz = round(rustVec.z * 32.0) / 100.0 / 32;
		
		if (normal.y < 0.5) {
			float val = 0.2 * cnoise(vec3(uvx*3000, uvy*700 + windWaveCounter * 1.5, uvz*3000 + windWaveCounter / 5)) + 0.1 * cnoise(vec3(uvx*15000, uvy*3500 + windWaveCounter, uvz*15000 + windWaveCounter / 5));
			texColor.rgb += intensity * val;
		} else {
			float val = 0.2 * cnoise(vec3(uvx*700, uvy*700 + windWaveCounter / 2, uvz*700)) + 0.1 * cnoise(vec3(uvx*15000, uvy*3500 + windWaveCounter / 5, uvz*15000));
			texColor.rgb += intensity * val;
		}
	
		return texColor;
}

vec4 applyReflectiveEffect(vec4 texColor, inout float glow, int renderFlags, vec2 uv, vec3 normal, vec4 worldPos, vec4 camPos, vec3 blockLight) {
	if ((renderFlags & ReflectiveBitMask) == 0) return texColor;
	
	// We use the wind data bits as the reflective mode
	// This unfortunately means we can't have something reflective *and* wind affected
	int windMode = (renderFlags >> 29) & 0x7;
	
	if (windMode == ReflectiveModeWeak) {
		vec3 worldVec = normalize(worldPos.xyz);

		float uvx = round(uv.x * 64 * 32 * 1.0) * 4.0 / 32;
		float uvy = round(uv.y * 64 * 32 * 1.0) * 4.0 / 32;
		float uvz = round(1.0 * 32) * 8.0 / 32;
		
		float fd = 1 * (gnoise(vec3(uvx, uvy, uvz)));	
		fd *= 25*gnoise(round(worldPos.xyz * 20.0) / 30);
		fd = max(0.0,fd + 1);
		float nb = max(0.1, 0.5 * dot(normal, lightPosition));
		
		texColor.rgb*= 1.0 +vec3(nb * fd) / 2.0;
		texColor.a = clamp(texColor.a + nb*fd, texColor.a/2, 1);
		glow+=nb*fd * 0.15;
		
		return texColor;
	}
	
	if (windMode == ReflectiveModeMedium) {
		vec3 worldVec = normalize(worldPos.xyz);

		float uvx = round(uv.x * 64 * 32 * 1.0) * 8.0 / 32;
		float uvy = round(uv.y * 64 * 32 * 1.0) * 8.0 / 32;
		float uvz = round(1 * 32.0) * 8.0 / 32;
		
		float fd = 1 * (gnoise(vec3(uvx, uvy, uvz)));	
		fd *= 15*gnoise(round(worldPos.xyz * 30.0) / 30);
		fd = max(0.0,fd + 1);
		float nb = max(0.1, 0.5 * dot(normal, lightPosition));
		
		if (windMode == ReflectiveModeMild) fd/=3;
		
		texColor.rgb*= 1.0 +vec3(nb * fd) / 2.0;
		glow+=nb*fd * 0.15;
		
		return texColor;
	}
	
	if (windMode == ReflectiveModeStrong || windMode == ReflectiveModeMild) {
		vec3 worldVec = normalize(worldPos.xyz);

		float uvx = round(uv.x * 64 * 32 * 1.0) * 8.0 / 32;
		float uvy = round(uv.y * 64 * 32 * 1.0) * 8.0 / 32;
		float uvz = round(1 * 32.0) * 8.0 / 32;
		
		float fd = 1 * (gnoise(vec3(uvx, uvy, uvz)));	
		fd *= 25*gnoise(round(worldPos.xyz * 100.0) / 30);
		fd = max(0.0,fd + 1);
		float nb = max(0.1, 0.5 * dot(normal, lightPosition));
		texColor.rgb*= 1.4 +vec3(nb * fd) / 2.0;
		glow+=nb*fd * 0.15;
		
		return texColor;
	}
	
	if (windMode == ReflectiveModeSparkly) {
	
		vec3 worldVec = normalize(worldPos.xyz);
		float mul=3;
		float uvx = round(uv.x * 64 * 32 * 2.0) * 8.0 / 32;
		float uvy = round(uv.y * 64 * 32 * 2.0) * 8.0 / 32;
		
		float fd = 1 * (gnoise(vec3(uvx, uvy, 0)));	
		fd *= 50*gnoise(round(camPos.xyz * 150.0) / 30);
		fd = max(0.0,fd + 1);
		float nb = max(0.1, 0.5 * dot(normal, lightPosition));
		texColor.rgb*=1+vec3(nb * fd) / 2.0;
		glow+=nb*fd * 0.03;	
	
		return texColor;
	}
	
	if (windMode==5) {
		texColor.rgb = vec3(1);
	}
	
	return texColor;
}


float linearDepth(float depthSample)
{
    depthSample = 2.0 * depthSample - 1.0;
    float zLinear = 2.0 * zNear / (zFar + zNear - depthSample * (zFar - zNear));
    return zLinear;
}

// result suitable for assigning to gl_FragDepth
float depthSample(float linearDepth)
{
    float nonLinearDepth = (zFar + zNear - 2.0 * zNear * zFar / linearDepth) / (zFar - zNear);
    nonLinearDepth = (nonLinearDepth + 1.0) / 2.0;
    return nonLinearDepth;
}




vec4 applyFog(vec4 rgbaPixel, float fogWeight) {
	return vec4(mix(rgbaPixel.rgb, rgbaFog.rgb, fogWeight), rgbaPixel.a);
}


// SheyderMod: block-light-free sun-occlusion factor for the Specular gate (1.0 = full sun / no shadow map)
float sm_sunShadowBright = 1.0;
float getBrightnessFromShadowMap() {
	#if SHADOWQUALITY > 0
	float totalFar = 9.0;
	if (shadowCoordsFar.w > 0) {
		for (int x = -1; x <= 1; x++) {
			for (int y = -1; y <= 1; y++) {
				totalFar -= texture (shadowMapFar, vec3(shadowCoordsFar.xy + vec2(x * shadowMapWidthInv, y * shadowMapHeightInv), shadowCoordsFar.z - 0.0009));
			}
		}
	}
	totalFar /= 9.0;

	
	float b = 1.0 - shadowIntensity * totalFar * shadowCoordsFar.w * 0.5;
	#endif
	
	
	#if SHADOWQUALITY > 1
	float totalNear = 9.0;
	if (shadowCoordsNear.w > 0) {
		for (int x = -1; x <= 1; x++) {
			for (int y = -1; y <= 1; y++) {
				totalNear -= texture (shadowMapNear, vec3(shadowCoordsNear.xy + vec2(x * shadowMapWidthInv, y * shadowMapHeightInv), shadowCoordsNear.z - 0.0005));
			}
		}
	}
	
	totalNear /= 9.0;
	


	
	b -=  shadowIntensity * totalNear * shadowCoordsNear.w * 0.5;
	#endif
	
	#if SHADOWQUALITY > 0
	// SheyderMod: stash the block-light-free sun shadow before blockBrightness is folded in
	sm_sunShadowBright = clamp(b, 0.0, 1.0);
	b = clamp(b + blockBrightness, 0, 1);
	return b;
	#endif
	
	return 1.0;
}


// >>> SheyderMod: Overexposure -- blown-out, sun-facing daylight plus the glare it feeds back.
// Ported from Volumetric Shading's effect of the same name (reference copy in
// vs-volumetric-shading-refresh-master, shadersnippets/overexposureapply.txt), delivered by uniforms
// into the mod's vendored shaders instead of by runtime token-patching its source.
//
// Strongly sunlit, sun-FACING surfaces are pushed toward a warm white and clipped; the amount they
// were clipped by is handed to the Bloom mask, so it reads as glare rather than as a flat white
// patch. The glare is what carries the look -- the blow-out on its own just looks bright.
//
// Everything frame-constant is folded on the CPU, and both entry points early-out on ox_Strength.
// That branch is uniform across the draw, so a disabled effect costs one scalar compare per fragment
// and nothing else -- including in every program the renderer does not target, where the GL default
// of 0 leaves it permanently off.
uniform float ox_Strength  = 0.0;         // config intensity * sun height * clear weather * cloud ray * envelope
uniform float ox_BloomFeed = 0.0;         // how much of the exposure becomes glare in the Bloom mask
uniform vec3  ox_SunBias   = vec3(0.0);   // per-unit-exposure colour bias, see ox_apply

// Distance over which the effect fades out, so the horizon does not turn into a white wall. Fixed at
// the reference mod's 300 blocks -- one knob less, and there is no reason to want another value.
const float OX_DIST_INV = 1.0 / 300.0;

// -- Per-fragment inputs -------------------------------------------------------------------------
// These three carry values the shared applyFogAndShadow* helpers cannot obtain themselves. They are
// globals rather than parameters because nothing in this file may READ A VARYING: it is also
// included by the fullscreen deferred relight, and statically using a vertex-stage varying with no
// matching vertex output is a hard LINK error on Mesa/RadeonSI (same trap as the gnormal read in
// chunkopaque.fsh). Each calling shader writes them from whatever it has -- the relight from its
// G-buffer, the chunk shaders from their varyings.
float ox_blockLightGate = 1.0;   // 1 - blockBrightness: how much of the light is NOT block light
float ox_sunFacing      = 1.0;   // normal-to-sun weight, [0.25, 1]
float ox_glare          = 0.0;   // ox_apply's output for the caller's bloom mask

// Fills the two inputs above. Self-gated, so the dot product and the ramp cost nothing while the
// effect is off.
//
// nrm MUST be finite. A NaN would reach the min(vec3(1), ...) in ox_apply, which the hardware
// resolves to its first operand, and the surface would come out solid white. The engine's
// unpackNormal() does produce NaNs -- it ends in normalize(), so a vertex carrying no normal bits
// decodes to normalize(vec3(0)) -- but every caller rules them out at the source: the chunk shaders
// through sm_unpackNormalOrZero() in their vertex stage, the fullscreen relight by rebuilding its
// normal without normalize(). Guarding again here would cost the whole terrain pass for a case that
// cannot arrive; fix a new caller at its source instead.
void ox_prepare(vec3 nrm, float blockBright) {
	if (ox_Strength <= 0.0) return;

	// Sun-facing weight: the back of a wall still gets a quarter of the effect (it is lit by the sky,
	// not by nothing), the sun side gets all of it -- that spread is what makes the light look
	// directional instead of like a global exposure change. The 0..0.05 ramp exists only to drop
	// back-facing surfaces; over a band that narrow a linear one is indistinguishable from the
	// reference's smoothstep and two instructions cheaper.
	float dp = dot(nrm, lightPosition);
	ox_sunFacing = 0.25 + 0.75 * clamp(dp * 20.0, 0.0, 1.0) * (0.5 + 0.5 * dp);

	// Without this a torch-lit cave BEYOND the shadow map's range, where the map reads "unshadowed",
	// would blow out along with the daylight -- the reference has that bug because it gates on the
	// raw shadow term, which folds block light in.
	ox_blockLightGate = 1.0 - blockBright;
}

// Squaring the sun term concentrates the blow-out in the genuinely unshadowed areas instead of
// smearing it across every half-lit surface.
void ox_apply(inout vec3 color, vec3 worldPos) {
	ox_glare = 0.0;
	if (ox_Strength <= 0.0) return;

	float sun  = sm_sunShadowBright * ox_blockLightGate;
	float dist = clamp(1.0 - length(worldPos) * OX_DIST_INV, 0.0, 1.0);
	float e    = sun * sun * ox_sunFacing * dist * ox_Strength;

	// The reference tints toward the warm tone and re-brightens by it:
	//     mix(vec3(1), tone, e) + e * tone * 0.75
	// which expands to 1 + e * (1.75 * tone - 1). Everything but e is frame-constant, so the CPU
	// sends that bracket as ox_SunBias and this is left with one fma -- algebraically identical,
	// and 6 ALU where the literal transcription costs 13.
	// The clip is the point of the effect; what it clipped off travels on as glare.
	color = min(vec3(1.0), color * (1.0 + e * ox_SunBias));

	ox_glare = e * ox_BloomFeed;
}
// <<< SheyderMod


float getBrightnessFromNormal(vec3 normal, float normalShadeIntensity, float minNormalShade) {

	// Option 2: Completely hides peter panning, but makes semi sunfacing block sides pretty dark
	float nb = max(minNormalShade, 0.5 + 0.5 * dot(normal, lightPosition));
	
	// Let's also define that diffuse light from the sky provides an additional brightness boost for up facing stuff
	// because the top side of blocks being darker than the sides is uncanny o__O
	nb = max(nb, normal.y * 0.95);
	
	return mix(1, nb, normalShadeIntensity);
}


vec4 applyFogAndShadow(vec4 rgbaPixel, float fogWeight) {
	float b = getBrightnessFromShadowMap();
	rgbaPixel *= vec4(b, b, b, 1);
	
	return applyFog(rgbaPixel, fogWeight);
}

vec4 applyFogAndShadowWithNormal(vec4 rgbaPixel, float fogAmount, vec3 normal, float normalShadeIntensity, float minNormalShade, vec3 worldPos) {
	float b = getBrightnessFromShadowMap();
	float nb = getBrightnessFromNormal(normal, normalShadeIntensity, minNormalShade);
		
	b = min(b, nb);
	b *= 1+max(0.0, shadowIntensity * 2.0 - 1.66) / 1.5;
	
	rgbaPixel *= vec4(b, b, b, 1);

	// SheyderMod: Overexposure, BEFORE the fog blend so the blow-out never lands on the fog colour.
	ox_apply(rgbaPixel.rgb, worldPos);

	vec4 outcolor = applyFog(rgbaPixel, fogAmount);
	outcolor = applySpheresFog(outcolor, fogAmount, worldPos);
	// SheyderMod: WorldFog injection
	outcolor = applyWorldFog(outcolor, worldPos);
	return outcolor;
}

vec4 applyFogAndShadowFromBrightness(vec4 rgbaPixel, float fogAmount, float b, vec3 worldPos) {
	b *= 1+max(0.0, shadowIntensity * 2.0 - 1.66) / 1.5;
	
	rgbaPixel *= vec4(b, b, b, 1);
	
	// SheyderMod: Overexposure (pre-fog, see applyFogAndShadowWithNormal). The caller ran the shadow
	// PCF to build b, so sm_sunShadowBright is already stashed by the time we get here.
	ox_apply(rgbaPixel.rgb, worldPos);

	vec4 outcolor = applyFog(rgbaPixel, fogAmount);
	outcolor = applySpheresFog(outcolor, fogAmount, worldPos);
	// SheyderMod: WorldFog injection
	outcolor = applyWorldFog(outcolor, worldPos);

	return outcolor;
}


// SheyderMod note: this engine getFogLevel() is mirrored in ssrcomposite.fsh; re-check on re-sync.
float getFogLevel(float fogMin, float fogDensity, float worldPosY) {
	float depth = gl_FragCoord.z;	
	float clampedDepth = min(250, depth);
	float heightDiff = worldPosY - flatFogStart;
	
	//float extraDistanceFog = max(-flatFogDensity * flatFogStart / (160 + heightDiff * 3), 0);   // heightDiff*3 seems to fix distant mountains being supper fogged on most flat fog values
	// ^ this breaks stuff. Also doesn't seem to be needed? Seems to work fine without
	
	float extraDistanceFog = max(-flatFogDensity * clampedDepth * (flatFogStart) / 60, 0); // div 60 was 160 before, at 160 thick flat fog looks broken when looking at trees

	float distanceFog = 1 - 1 / exp(clampedDepth * (fogDensity + extraDistanceFog));
	float flatFog = 1 - 1 / exp(heightDiff * flatFogDensity);
	
	float val = max(flatFog, distanceFog);
	float nearnessToPlayer = clamp((8-depth)/8, 0, 0.9);
	val = max(min(0.04, val), val - nearnessToPlayer);
	
	// Needs to be added after so that underwater fog still gets applied. 
	val += fogMin; 
	
	return clamp(val, 0, 1);
}
