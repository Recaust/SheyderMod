#version 330 core

// SheyderMod: GTAO (Ground Truth Ambient Occlusion), replaces the engine SSAO.
// Faithful port of Intel's XeGTAO (github.com/GameTechDev/XeGTAO), implementing
// "Jimenez et al. - Practical Real-Time Strategies for Accurate Indirect Occlusion":
// per pixel it sweeps uSlices noise-rotated slice planes, marches uSteps jittered
// samples to each side, tracks the two maximum horizon cosines and evaluates the
// paper's analytic visibility arc (Eq. 7/8). Nothing here reads the full-res G-buffer: the
// pre-pass (gtao_depth.fsh) wrote, for the very full-res texel this pixel snaps to, the packed
// depth + foliage flag (gDepth) and the exact 16F view normal + position .w (gCentre). The centre
// position is rebuilt from that packed depth exactly like every march tap's -- one 4-byte RGBA8
// texel per tap instead of the fat full-res RGBA16F position, for far less bandwidth and a ~8x
// smaller marched working set (cache). Writes visibility into the SSAO buffer that final.fsh
// already multiplies into the scene, at that buffer's half resolution; the visibility goes
// in .r and the view depth is packed 16-bit into .g/.b so gtao_blur.fsh can denoise
// (depth-aware) without a second G-buffer fetch. The horizon arcs use a fast acos
// approximation. Foliage is damped as receiver AND caster with a vertical
// gradient (g_base_damp at the blade base -> full from half height up), scaled by
// g_foliage_intensity (0 = no AO on foliage, 1 = tuned gradient, 2 = no damp). Includes
// camera-motion stability measures (soft falloff, jittered squared step
// distribution, texel snapping, ortho-direction n sign), NaN moon guards, and
// engine-parity extras (distance fade, glow/fog/transparency attenuation, brightness
// floor). uRadius / uIntensity / uSlices / uSteps arrive already clamped by GtaoRenderer.

uniform sampler2D gDepth;     // Tier 4 march input: half-res packed depth (.rg) + foliage flag (.b)
uniform sampler2D gCentre;    // same grid: view normal (.xyz) + position .w (attenuation), exact 16F
uniform sampler2D revealage;
uniform float     uRevealAtn;

// Full-res G-buffer size: the centre uv snaps to the same full-res texel the pre-pass sampled, so the
// rebuilt centre position sits exactly where the G-buffer's did.
uniform vec2  uFullSize;

uniform float uProjScale;
uniform float uProjScaleY;
uniform float uRadius;
uniform float uIntensity;
uniform float uPower;
uniform int   uSlices;
uniform int   uSteps;
uniform float g_base_damp;
uniform float g_foliage_intensity;

const float PI            = 3.14159265;
const float HALF_PI       = 1.57079633;
const float AO_FLOOR      = 0.6;
const float AO_MAX_DIST   = 64.0;
const float AO_FADE_START = AO_MAX_DIST * 0.75;
// View depth is packed (16-bit across .g/.b) into the AO buffer for the bilateral blur,
// normalised over [0, Z_ENC_FAR]. AO only exists within AO_MAX_DIST, so encoding over that
// same range gives the blur its finest depth resolution exactly where AO is present.
const float Z_ENC_FAR     = AO_MAX_DIST;

const float FALLOFF_RANGE   = 0.615;
const float THIN_OCCLUDER   = 0.4;
const float PIXEL_TOO_CLOSE = 1.3;
const float PHI_INV         = 0.6180339887;

in  vec2 texcoord;
out vec4 outColor;

vec2  sDepthSize, sDepthTexel;   // half-res gDepth (march taps)
vec2  sInvProj;                  // 1/(uProjScale,uProjScaleY): per-tap position reconstruct w/o divides
vec3  sP, sV;
float sFalloffMul, sFalloffAdd;

// Interleaved Gradient Noise. p = pixel coords. The three magic constants are the
// empirically hand-tuned originals from Jimenez, "Next Generation Post Processing in
// Call of Duty: Advanced Warfare" (SIGGRAPH 2014)
float ign(vec2 p)
{
    return fract(52.9829189 * fract(dot(p, vec2(0.06711056, 0.00583715))));
}

// Eberly's fast acos approximation (XeGTAO_FastACos). Input [-1,1] -> [0,PI], max error
// ~0.007 rad -- imperceptible for AO horizons, and cheaper than the hardware acos() called
// three times per slice in the hot loop.
float fastAcos(float x)
{
    float xa = abs(x);
    float r  = (-0.156583 * xa + HALF_PI) * sqrt(1.0 - xa);
    return (x >= 0.0) ? r : (PI - r);
}

// Assemble the AO output: .r = visibility (what final.fsh multiplies into the scene),
// .g/.b = packed view depth for gtao_blur.fsh's bilateral weight. The depth arrives already
// packed: the pre-pass's bytes for this texel, passed through unchanged (blur taps land on exact
// texel centres, so the RGBA8 buffer round-trips hi/lo exactly).
vec4 packAO(float ao, vec2 zPacked)
{
    return vec4(ao, zPacked.x, zPacked.y, 1.0);
}

// Inverse of gtao_depth.fsh's pack16: reassemble a 16-bit value from two 8-bit channels. Reads
// the pre-pass's packed depth (march taps and the centre).
float unpack16(vec2 c)
{
    return (c.x * 255.0 * 256.0 + c.y * 255.0) / 65535.0;
}

// Reconstruct a tap's view-space position from its screen uv + positive view depth (= -view.z),
// the exact inverse of the view->uv projection the radius calc uses: for a symmetric
// perspective, ndc.x = uProjScale * view.x / viewDepth, so view.x = ndc.x * viewDepth / uProjScale
// (and likewise y). uv is [0,1] over the full screen -> ndc = uv*2-1, regardless of the half-res
// buffer the depth came from.
vec3 reconViewPos(vec2 uv, float viewDepth)
{
    vec2 ndc = uv * 2.0 - 1.0;
    return vec3(ndc * viewDepth * sInvProj, -viewDepth);
}

// How much AO is REMOVED from a foliage pixel (0 = full AO, 1 = none). Non-foliage
// returns 0 and is never touched. The vertical gradient (g_base_damp at the blade
// base -> full damp from half height up) is then remapped by g_foliage_intensity in
// [0,2]: 0 fades the damp to 1 (foliage takes no AO at all), 1 leaves the tuned
// gradient as is, 2 fades it to 0 (foliage takes full AO like any other surface).
// Arrives already clamped, so min/max split the two halves exactly.
float foliageDamp(float flagW)
{
    if (!(flagW > 0.0)) return 0.0;
    float h    = min(flagW * 2.0, 1.0);
    float damp = mix(g_base_damp, 1.0, h);

    float weaken = min(g_foliage_intensity, 1.0);
    float boost  = max(g_foliage_intensity - 1.0, 0.0);
    return mix(1.0, damp, weaken) * (1.0 - boost);
}

float horizonCosTap(vec2 uv, float lowHorizonCos)
{
    // Snap to a gDepth (half-res) texel centre, then reconstruct the tap's view position from the
    // packed depth -- one 4-byte fetch replaces the old two full-res RGBA16F position+normal reads.
    vec2 uvS = (floor(uv * sDepthSize) + 0.5) * sDepthTexel;
    vec4 dd  = texture(gDepth, uvS);

    float viewDepth = unpack16(dd.rg) * Z_ENC_FAR;
    if (!(viewDepth > 1e-3)) return lowHorizonCos;   // sky/invalid encoded as depth 0

    vec3  sp  = reconViewPos(uvS, viewDepth);
    vec3  d   = sp - sP;
    float shc = dot(d, sV) / max(length(d), 1e-4);

    float falloffBase = length(vec3(d.xy, d.z * (1.0 + THIN_OCCLUDER)));
    float w = clamp(falloffBase * sFalloffMul + sFalloffAdd, 0.0, 1.0);

    if (!(w > 0.0)) return lowHorizonCos;

    w *= 1.0 - foliageDamp(dd.b);

    return mix(lowHorizonCos, shc, w);
}

void main(void)
{
    sDepthSize  = vec2(textureSize(gDepth, 0));
    sDepthTexel = 1.0 / sDepthSize;
    sInvProj    = 1.0 / vec2(uProjScale, uProjScaleY);

    vec2 uvC = (floor(texcoord * uFullSize) + 0.5) * (1.0 / uFullSize);

    // The centre: this pixel's own texel of the pre-pass, which ran on this pass's grid and sampled
    // the full-res texel uvC lies on.
    ivec2 cpx  = ivec2(gl_FragCoord.xy);
    vec4  dc   = texelFetch(gDepth, cpx, 0);
    float zEnc = unpack16(dc.rg);

    // Depth packed for the bilateral blur (so the blur needs no position fetch): the pre-pass's bytes,
    // unchanged -- exactly what packing the G-buffer depth here gave. Sky/invalid (incl. NaN from the
    // moon quad; the pre-pass encoded both as 0) goes out as far (1.0); the blur then simply drops
    // those taps against near surfaces. Written on every path, early-outs included.
    vec2 zOut = (zEnc > 0.0) ? dc.rg : vec2(1.0);

    if (!(zEnc > 0.0)) { outColor = packAO(1.0, zOut); return; }

    // Rebuilt like every march tap's position, from the packed depth at the texel centre.
    float viewDepth = zEnc * Z_ENC_FAR;
    vec3  P = reconViewPos(uvC, viewDepth);

    float dist = length(P);
    if (!(dist < AO_MAX_DIST)) { outColor = packAO(1.0, zOut); return; }

    vec4  cen    = texelFetch(gCentre, cpx, 0);
    float nrmLen = length(cen.xyz);
    if (!(nrmLen > 1e-4)) { outColor = packAO(1.0, zOut); return; }
    vec3 N = cen.xyz / nrmLen;

    P *= 0.9992;
    viewDepth *= 0.9992;
    vec3 V = normalize(-P);

    sP = P;
    sV = V;

    // Radius in PIXELS is measured in gDepth (half-res) texels, since march taps snap to them --
    // this keeps "pixel too close" (minS) at >=1 half-res texel so the nearest tap never snaps back
    // onto the centre. pxScale is resolution-invariant (the size cancels), so the radius cap is
    // unchanged from the old full-res form.
    vec2  radiusUV       = 0.5 * uRadius / viewDepth * vec2(uProjScale, uProjScaleY);
    float screenRadiusPx = radiusUV.x * sDepthSize.x;
    float pxScale        = min(1.0, 0.25 * sDepthSize.x / screenRadiusPx);
    radiusUV       *= pxScale;
    screenRadiusPx *= pxScale;

    float falloffRange = FALLOFF_RANGE * uRadius;
    sFalloffMul = -1.0 / falloffRange;
    sFalloffAdd = (uRadius * (1.0 - FALLOFF_RANGE)) / falloffRange + 1.0;

    float noiseSlice  = ign(gl_FragCoord.xy);
    float noiseSample = ign(gl_FragCoord.xy + vec2(5.588238));

    float minS = PIXEL_TOO_CLOSE / screenRadiusPx;

    float visibility = clamp((10.0 - screenRadiusPx) / 100.0, 0.0, 1.0) * 0.5;

    for (int s = 0; s < uSlices; s++)
    {
        float phi    = (float(s) + noiseSlice) / float(uSlices) * PI;
        float cosPhi = cos(phi);
        float sinPhi = sin(phi);

        vec2 omegaUV = vec2(cosPhi, sinPhi) * radiusUV;

        vec3 dir3     = vec3(cosPhi, sinPhi, 0.0);
        vec3 orthoDir = dir3 - dot(dir3, V) * V;
        vec3 axis     = normalize(cross(orthoDir, V));
        vec3 projN    = N - axis * dot(N, axis);

        float projNLen = length(projN);
        float cosNorm  = clamp(dot(projN, V) / max(projNLen, 1e-6), 0.0, 1.0);
        float n        = sign(dot(orthoDir, projN)) * fastAcos(cosNorm);
        float sinN     = sin(n);

        float horizonCosP = -sinN;
        float horizonCosM =  sinN;

        for (int t = 0; t < uSteps; t++)
        {
            float stepNoise = fract(noiseSample + float(s + t * uSteps) * PHI_INV);
            float sf = (float(t) + stepNoise) / float(uSteps);
            sf = sf * sf + minS;

            vec2 offUV = sf * omegaUV;
            horizonCosP = max(horizonCosP, horizonCosTap(uvC + offUV, -sinN));
            horizonCosM = max(horizonCosM, horizonCosTap(uvC - offUV,  sinN));
        }

        projNLen = mix(projNLen, 1.0, 0.05);

        float hP =  fastAcos(clamp(horizonCosP, -1.0, 1.0));
        float hM = -fastAcos(clamp(horizonCosM, -1.0, 1.0));
        float arcP = (cosNorm + 2.0 * hP * sinN - cos(2.0 * hP - n)) * 0.25;
        float arcM = (cosNorm + 2.0 * hM * sinN - cos(2.0 * hM - n)) * 0.25;

        visibility += projNLen * (arcP + arcM);
    }

    visibility = clamp(visibility / float(uSlices), 0.0, 1.0);

    float ao = pow(visibility, uPower);

    // The receiver's foliage flag: the same 8-bit copy the march reads for its casters.
    ao = mix(ao, 1.0, foliageDamp(dc.b));

    float wboitatn  = max(0.0, 1.0 - texture(revealage, texcoord).r) * uRevealAtn;
    float attenuate = clamp(cen.w + wboitatn, 0.0, 1.0);
    ao = 1.0 - (1.0 - ao) * (1.0 - attenuate);

    ao = clamp(mix(1.0, ao, uIntensity), 0.0, 1.0);
    ao = max(ao, AO_FLOOR);
    ao = mix(ao, 1.0, smoothstep(AO_FADE_START, AO_MAX_DIST, dist));

    outColor = packAO(ao, zOut);
}
