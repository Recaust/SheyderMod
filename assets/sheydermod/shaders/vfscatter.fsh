#version 330 core

// SheyderMod: Volumetric fog - half-resolution scatter pass.
// Reconstructs each fragment's world position from scene depth and integrates the fog medium
// along the ray from the camera toward it. The fog is not one constant medium but a field that
// follows the world:
//   density = Density x time of day (CPU, folded into vf_LandBase / vf_LandForest)
//           x exp(-distance / Reach)                       (fog around the player)
//           x land(x, z)                                   (forest map + rainfall, see below)
//           x exp(-max(height above sea - LayerTop, 0) / LayerFalloff)   (valley fog)
// land(x, z) comes from a small texture the renderer builds around the player from the engine's
// own map-region data (forest map, climate map): dense in forests, OpenLand x that on treeless
// land. Only SUNLIT air is fog: each segment takes the density at
// its middle times the sun's visibility at a dithered point inside it (far shadow map), so shadowed
// air neither glows nor veils. The opacity this builds adds sun light (forward-peaked phase) plus a
// cool sky tint: (sun + ambient) * (1 - T). The summed sunlit optical depth is soft-capped at
// MaxFogDepth blocks of sunlit fog, so the open outdoors never holds more fog than a room's beam,
// and only Brightness makes it brighter. The march is clamped to the shadow range and to the
// water surface. Sky fragments march like terrain, to the end of the shadow range, so they see
// the same fog field (thin overhead, where rays leave the fog layer). Around the player a small
// cylinder (forest only, gated on the CPU) holds a world-anchored, slowly drifting 3D noise: it
// modulates the fog (denser spots, thinner gaps) and adds its own density at its peaks (bright
// spots). Only the part of a ray inside the cylinder is marched, rays that miss it skip it; its
// extra optical depth joins AFTER the cap, so the spots show even where the open outdoors already
// sits at the cap. Rooms and halls hold a second, denser medium with its own light: a room mask
// (3D texture, 1 = room air, built on the CPU from the blocks) marched only inside the room boxes
// near the player, sunlit air only, joining after the cap too; both media's light is mixed by their
// share of the optical depth. A ray that ends indoors is marched once: the room march carries the
// outdoor medium (its density at the player) and the outdoor march is skipped. Writes in-scatter S
// (rgb) and transmittance T (a);
// vfscatter_composite.fsh upscales both and composes scene * T + S.

uniform sampler2D       depthTexture;
uniform sampler2DShadow shadowMapFar;

uniform mat4  vf_InvViewProj;
uniform mat4  vf_ToShadowSpaceFar;
uniform vec3  vf_ShadowRayStart;
uniform vec3  vf_CameraWorldPos;
uniform vec3  vf_SunDir;
// Light of the medium, Brightness and the effect fade folded in on the CPU:
//   vf_SunLight     warm sun colour (also dimmed by clouds), shadowed, phase-weighted
//   vf_AmbientLight cool sky colour (greyed by cloud cover), isotropic, sunlit air only
// vf_Phase packs mix(1, HG(cos, g), w) with HG normalised so isotropic = 1:
//   (w * (1 - g^2), 1 + g^2, 2 g, 1 - w)
// vf_Fade: effect amount [0..1]; pulls T toward 1 together with the light.
uniform vec3  vf_SunLight     = vec3(0.0);
uniform vec3  vf_AmbientLight = vec3(0.0);
uniform vec4  vf_Phase        = vec4(0.0, 1.0, 0.0, 1.0);
uniform float vf_Fade         = 0.0;
uniform float vf_FogStart    = 0.0;
uniform int   vf_StepCount   = 16;
uniform float vf_InvSteps    = 0.0625;
uniform float vf_MaxRange    = 128.0;
uniform float vf_RenderRange = 512.0;
uniform float vf_ShadowBias  = 0.0009;

// Fog field (per block), constants folded on the CPU so a march step does the least:
//   vf_LandBase          Density x OpenLand: the density on treeless land (time of day folded in)
//   vf_LandForest        Density x (1 - OpenLand): what dense forest adds on top, x tree cover
//   vf_InvReachLog2      log2(e) / reach of the distance falloff
//   vf_CamAboveTop       camera height above sea level - LayerTop (the valley layer's top)
//   vf_LayerFalloffLog2  log2(e) / blocks over which the fog thins above that top
//   vf_ClimateTex        rg = tree cover (worldgen's tree formula), rainfall (0..1) around the player
//   vf_ClimateOffset     texture coordinate of the camera
//   vf_ClimateInvSize    1 / blocks covered by the texture
//   vf_HasClimate        0 = no map data yet (tree cover 1)
//   vf_FogAtPlayer       the density at the player itself (land and layer there): the room march carries
//                        the outdoor fog with this where it replaces the outdoor march (see there)
uniform float vf_LandBase         = 0.0;
uniform float vf_LandForest       = 0.0;
uniform float vf_InvReachLog2     = 0.0225421;
uniform float vf_CamAboveTop      = -128.0;
uniform float vf_LayerFalloffLog2 = 0.3606738;
uniform sampler2D vf_ClimateTex;
uniform vec2  vf_ClimateOffset    = vec2(0.5, 0.5);
uniform float vf_ClimateInvSize   = 0.0009765625;
uniform float vf_HasClimate       = 0.0;
uniform float vf_FogAtPlayer      = 0.0;
// Debug view (1 = paint the fog field at each surface instead of the fog).
uniform float vf_DebugLand       = 0.0;

// Fog cap: the summed sunlit optical depth of a ray never exceeds that of MaxFogDepth blocks of
// sunlit fog at the current (time-of-day) density -- the amount a room's beam holds. Soft:
//   tau' = tau                                                for tau <= knee
//   tau' = knee + span * (1 - exp(-(tau - knee) / span))      above (slope 1 at the knee)
// with knee = span = half the cap, so short beams stay exactly as they are. knee 1e9 = no cap.
//   vf_TauKnee          knee
//   vf_TauSpan          span
//   vf_TauSpanInvLog2   log2(e) / span
uniform float vf_TauKnee        = 1e9;
uniform float vf_TauSpan        = 1.0;
uniform float vf_TauSpanInvLog2 = 1.442695;

// Fog noise around the player (see the header):
//   vf_NoiseTex          256 x 256 RG8 lattice, g = r shifted by (37, 17) texels -> 3D value noise
//                        from one bilinear fetch per octave, period 256 cells on every axis
//   vf_NoiseModAmp       fog density at the player x Strength x forest mask: how strongly the noise
//                        thickens / thins the fog (per block)
//   vf_NoiseSpotDensity  noise's own density at its peaks x forest mask (bright spots, per block)
//                        -- both 0 = off, the noise march is skipped
//   vf_NoiseRadius       cylinder radius in blocks
//   vf_NoiseHeight       cylinder half height in blocks: from the feet this far up AND down
// Both edges fade out softly over their outer NOISE_EDGE (code-only).
//   vf_NoiseOrigin       noise-space coordinate of the render origin, wrapped to [0, 256) on the CPU
//                        (integrated from the player's movement + drift through the current stretch,
//                        so the field stays world-anchored while the stretch turns with the sun)
//   vf_NoiseStretchDir   sun direction (unit)
//   vf_NoiseStretchK     1 / NoiseSunStretch - 1: scales the along-sun part of an offset, so the
//                        spots are that many times longer toward the sun than across
// The render origin is EntityPlayer.CameraPos = the player's interpolated feet (verified PlayerCamera
// / Camera.GetCameraMatrix: the origin matrix is built around it, the eye sits at vf_CameraWorldPos),
// so the cylinder's axis and floor are simply the origin -- in first and third person alike.
//   vf_NoiseInvSize      1 / noise cell size in blocks
//   vf_NoiseSteps        steps over the part of the ray inside the cylinder (Noise steps slider)
//   vf_NoiseInvSteps     1 / vf_NoiseSteps
uniform sampler2D vf_NoiseTex;
uniform float vf_NoiseModAmp      = 0.0;
uniform float vf_NoiseSpotDensity = 0.0;
uniform float vf_NoiseRadius      = 2.0;
uniform float vf_NoiseHeight      = 4.0;
uniform vec3  vf_NoiseOrigin      = vec3(0.0);
uniform vec3  vf_NoiseStretchDir  = vec3(0.0, 1.0, 0.0);
uniform float vf_NoiseStretchK    = 0.0;
uniform float vf_NoiseInvSize     = 1.0;
uniform int   vf_NoiseSteps       = 8;
uniform float vf_NoiseInvSteps    = 0.125;

uniform sampler2D vf_LiquidDepth;
uniform float vf_HasWaterDepth = 0.0;

// Room mask (VolumetricFog/Rooms): which air is inside a room or hall (0 = outdoors, 1 = inside), one R8 texel per
// block in a window of chunks around the player that wraps in the texture (GL_REPEAT). Positions are relative to the
// render origin (the frame fragWorld is in):
//   vf_RoomWindowMin  the window's low corner
//   vf_RoomSize       its size in blocks
//   vf_RoomInvSize    1 / size
//   vf_RoomTexBase    texture coordinate of the origin: (where the corner sits in the texture - vf_RoomWindowMin) / size,
//                     so a lookup is one MAD
// vf_RoomOn = 0: no mask this frame. vf_DebugRooms = 1: the mask is painted instead of the fog. The sampler is behind
// a macro for the engine's uniform regex, which knows no sampler3D (bound from C#, RoomMaskVolume.Push, on its own
// unit every pass).
#define VF_ROOM_SAMPLER sampler3D
uniform VF_ROOM_SAMPLER vf_RoomTex;
uniform float vf_RoomOn     = 0.0;
uniform float vf_DebugRooms = 0.0;
uniform vec3  vf_RoomWindowMin;
uniform vec3  vf_RoomSize;
uniform vec3  vf_RoomInvSize;
uniform vec3  vf_RoomTexBase;

// Room fog (the second medium, see the header):
//   vf_RoomBoxCount      room boxes this frame (0 = no room march), at most 4
//   vf_RoomBoxMin/Max    their corners relative to the render origin, one box per matrix column (w unused; the
//                        engine's uniform regex knows mat4 but no arrays)
//   vf_RoomDensity       extinction per block where the mask is 1
//   vf_RoomSteps         steps over the part of a ray inside the boxes, vf_RoomInvSteps = 1 / that
//   vf_RoomSunLight      sun light x RoomBrightness x room fade x clouds (phase-weighted like vf_SunLight)
//   vf_RoomAmbientLight  sky light x RoomBrightness x room fade
//   vf_RoomFade          the room medium's fade, as vf_Fade is the outdoor one's
//   vf_OutdoorOn         0 = the outdoor medium is off this frame (only the room fog), its march is skipped
uniform int   vf_RoomBoxCount     = 0;
uniform mat4  vf_RoomBoxMin;
uniform mat4  vf_RoomBoxMax;
uniform float vf_RoomDensity      = 0.0;
uniform int   vf_RoomSteps        = 8;
uniform float vf_RoomInvSteps     = 0.125;
uniform vec3  vf_RoomSunLight     = vec3(0.0);
uniform vec3  vf_RoomAmbientLight = vec3(0.0);
uniform float vf_RoomFade         = 0.0;
uniform float vf_OutdoorOn        = 1.0;

// Colored glass (SunShadows/ColoredGlassMap.cs): the far shadow level's colour map -- per texel what the glass there
// lets through (rgb) and how deep its nearest pane lies (a: a depth code over the glass's own depth range, 0 = no
// glass). Sunlit air BEHIND a pane, seen from the light, takes the colour; air in front of it (above a glass roof) does
// not. Pushed every pass by Sun Shadows (ColoredGlassMap.PushFogUniforms):
//   vf_GlassBox       the far-map coordinates (x0, y0, x1, y1) that hold glass this frame; outside, nothing is read
//   vf_GlassTop       the shallowest glass depth: air in front of it is behind no pane
//   vf_GlassRegion    a far-map coordinate -> the colour map: xy scale, zw offset
//   vf_GlassDepth     the depth code: nearest glass depth, depth range (depth = x + (1 - a) * y)
//   vf_GlassStandard  1 = the standard fog takes the colour, vf_GlassRoom the same for the room fog (both 0 = off)
//   vf_GlassSat       the fog's own saturation: the glass hue (brightest channel at 1) raised to this power
uniform sampler2D vf_GlassTex;
uniform vec4  vf_GlassBox      = vec4(2.0, 2.0, -2.0, -2.0);
uniform float vf_GlassTop      = 1.0;
uniform vec4  vf_GlassRegion   = vec4(0.0);
uniform vec2  vf_GlassDepth    = vec2(0.0, 1.0);
uniform float vf_GlassStandard = 0.0;
uniform float vf_GlassRoom     = 0.0;
uniform float vf_GlassSat      = 8.0;

in  vec2 texcoord;
layout(location = 0) out vec4 outScatter;
// The scene depth this texel marched to, into an R32F target that is mip-mapped with the scatter buffer:
// the composite's blur weighs each (mip-averaged) scatter tap against the matching averaged depth here,
// instead of eight extra taps into the full-res depth buffer per screen pixel.
layout(location = 1) out float outDepth;

// A sky texel whose ray crosses a room box writes this instead of the sky's 1.0 (the largest float below 1, which
// no terrain depth reaches): the composite skips the blur on the sky, but not on these -- room fog in front of a
// window or rooflight that shows the sky (glass writes no depth). Same literal in vfscatter_composite.fsh.
const float VF_ROOM_SKY_DEPTH = 0.99999994;

float bayer2(vec2 a)  { a = floor(a); return fract(a.x * 0.5 + a.y * a.y * 0.75); }
float bayer4(vec2 a)  { return bayer2(0.5 * a) * 0.25 + bayer2(a); }

vec3 reconstructWorldPos(vec2 uv, float depth) {
    vec4 clip  = vec4(uv * 2.0 - 1.0, depth * 2.0 - 1.0, 1.0);
    vec4 world = vf_InvViewProj * clip;
    return world.xyz / world.w;
}

const float LOG2E = 1.442695;

// A position relative to the render origin lies inside the room window, less its outer half block, where the filter
// would wrap round to the far edge -- and there is a mask this frame.
bool roomCovers(vec3 rel) {
    vec3 local = rel - vf_RoomWindowMin;
    return vf_RoomOn > 0.5 && all(greaterThanEqual(local, vec3(0.5))) && all(lessThanEqual(local, vf_RoomSize - 0.5));
}

// The room mask at a position relative to the render origin, 0 outside the window or without a mask. Texel centres
// sit at block centres, so the trilinear tap is exact there and smooth in between. Explicit LOD: called from
// branches (the texture has no mips anyway).
float roomAt(vec3 rel) {
    if (!roomCovers(rel)) return 0.0;
    return textureLod(vf_RoomTex, rel * vf_RoomInvSize + vf_RoomTexBase, 0.0).r;
}

// The part of a ray (origin ro, direction rd, both relative to the render origin) inside the room boxes: from the
// first entry to the last exit over every box it hits, entry clamped to 0 (the eye may stand in a box). x >= y = miss.
// Slab test per box; an axis the ray runs parallel to gets a tiny direction instead of a division by zero, which
// keeps the NaN of 0 x inf out.
vec2 roomSpan(vec3 ro, vec3 rd) {
    vec3  invDir = 1.0 / (rd + 1e-7 * step(abs(rd), vec3(1e-7)));
    float enter  = 1e9;
    float leave  = -1e9;
    for (int i = 0; i < vf_RoomBoxCount; i++) {
        vec3  a  = (vf_RoomBoxMin[i].xyz - ro) * invDir;
        vec3  b  = (vf_RoomBoxMax[i].xyz - ro) * invDir;
        vec3  lo = min(a, b);
        vec3  hi = max(a, b);
        float t0 = max(max(lo.x, lo.y), lo.z);
        float t1 = min(min(hi.x, hi.y), hi.z);
        if (t1 > max(t0, 0.0)) {
            enter = min(enter, t0);
            leave = max(leave, t1);
        }
    }
    return vec2(max(enter, 0.0), leave);
}

// The colour map's size in texels (set in main, only while a medium takes the colour).
vec2 vf_glassSize = vec2(1.0);

// The colour of the light at a point of the far map (xy: map coordinates, z: depth) minus 1: 0 where no pane lies
// between it and the light. texelFetch, not a filtered tap: the alpha is a depth code, which filtering would blend with
// the empty texels round a pane. Half a code step toward the light, so the air right above a pane stays clear.
vec3 glassAt(vec3 p)
{
    if (p.z <= vf_GlassTop || any(lessThan(p.xy, vf_GlassBox.xy)) || any(greaterThan(p.xy, vf_GlassBox.zw))) return vec3(0.0);
    vec4 t = texelFetch(vf_GlassTex, ivec2((p.xy * vf_GlassRegion.xy + vf_GlassRegion.zw) * vf_glassSize), 0);
    if (t.a <= 0.0) return vec3(0.0);
    float zGlass = vf_GlassDepth.x + (1.0 - t.a + 0.5 / 255.0) * vf_GlassDepth.y;
    if (p.z <= zGlass) return vec3(0.0);
    float m = max(max(t.r, t.g), max(t.b, 1e-4));
    return pow(t.rgb / m, vec3(vf_GlassSat)) - 1.0;
}

// Tree cover (0..1) at distance t along the ray, climateDir = rayDir.xz / texture size (per pixel): one
// bilinear fetch from the small climate texture (explicit LOD: called from the march loop). 1 while no
// map data has arrived.
float coverAt(vec2 climateDir, float t) {
    if (vf_HasClimate < 0.5) return 1.0;
    return textureLod(vf_ClimateTex, climateDir * t + vf_ClimateOffset, 0.0).r;
}

// Outdoor fog density at distance t along a ray climbing at rayY, given the tree cover there: the land
// mix x the distance falloff and the valley layer above its top, which share one exp2.
float densityAt(float rayY, float t, float cover) {
    float aboveTop = vf_CamAboveTop + rayY * t;
    return exp2(-(t * vf_InvReachLog2 + max(aboveTop, 0.0) * vf_LayerFalloffLog2))
         * (vf_LandBase + vf_LandForest * cover);
}

// 3D value noise (0..1) from the 2D lattice texture: the lattice value at cell (x, y, z) is r at
// texel (x + 37 z, y + 17 z) and g holds the same for z + 1, so one bilinear fetch at the
// smoothstepped position yields both z layers and a mix finishes the blend.
float valueNoise(vec3 x) {
    vec3 i = floor(x);
    vec3 f = fract(x);
    f = f * f * (3.0 - 2.0 * f);
    vec2 uv = i.xy + vec2(37.0, 17.0) * i.z + f.xy;
    vec2 rg = textureLod(vf_NoiseTex, (uv + 0.5) * (1.0 / 256.0), 0.0).rg;
    return mix(rg.r, rg.g, f.z);
}

// Noise shape: two octaves (the second at twice the frequency, offset so they do not line up),
// turned into a blob mask: 0 below NOISE_LO, 1 from NOISE_HI on. The fog modulation is
// ModAmp x (NOISE_DENSE x blob - NOISE_THIN) -- at strength 1 the fog goes from 0.6x (gaps) to 3.6x
// (dense parts) -- and the noise's own density SpotDensity x blob^2 sits only on the peaks (the
// square keeps it off the blob's flanks), which makes the bright spots.
const float NOISE_LO    = 0.45;
const float NOISE_HI    = 0.75;
const float NOISE_DENSE = 3.0;
const float NOISE_THIN  = 0.4;

// An offset in blocks (render origin space) -> noise cells, with the along-sun part shortened by
// the stretch. Linear, so it maps a ray's start and its step alike.
vec3 noiseSpace(vec3 v) {
    return (v + vf_NoiseStretchK * dot(v, vf_NoiseStretchDir) * vf_NoiseStretchDir) * vf_NoiseInvSize;
}

float noiseBlob(vec3 x) {
    float n = 0.65 * valueNoise(x) + 0.35 * valueNoise(2.0 * x + vec3(17.0, 5.0, 31.0));
    return smoothstep(NOISE_LO, NOISE_HI, n);
}

// Light falloff at the cylinder's wall, top and bottom: the noise fades out over the outer quarter
// of the radius and of the half height, so the volume has no hard border.
const float NOISE_EDGE = 0.25;

// Ray (origin ro = the eye relative to the player's feet, direction rd) against the noise cylinder:
// vertical axis through the feet, radius vf_NoiseRadius, from vf_NoiseHeight below the feet to
// vf_NoiseHeight above them. Returns the entry / exit distances; entry >= exit = miss.
vec2 noiseVolumeHit(vec3 ro, vec3 rd) {
    float a = dot(rd.xz, rd.xz);
    float b = dot(ro.xz, rd.xz);
    float c = dot(ro.xz, ro.xz) - vf_NoiseRadius * vf_NoiseRadius;
    vec2  h;
    if (a < 1e-8) {
        h = (c <= 0.0) ? vec2(-1e9, 1e9) : vec2(1.0, -1.0);
    } else {
        float disc = b * b - a * c;
        if (disc < 0.0) return vec2(1.0, -1.0);
        float s = sqrt(disc);
        h = vec2(-b - s, -b + s) / a;
    }
    vec2 v;
    if (abs(rd.y) < 1e-6) {
        v = (abs(ro.y) <= vf_NoiseHeight) ? vec2(-1e9, 1e9) : vec2(1.0, -1.0);
    } else {
        float ta = (-vf_NoiseHeight - ro.y) / rd.y;
        float tb = ( vf_NoiseHeight - ro.y) / rd.y;
        v = vec2(min(ta, tb), max(ta, tb));
    }
    return vec2(max(h.x, v.x), min(h.y, v.y));
}

void main(void)
{

    float depth = texture(depthTexture, texcoord).r;
    outDepth = depth;   // first, so every early return below has written it

    float effDepth = depth;
    if (vf_HasWaterDepth > 0.5)
        effDepth = min(depth, texture(vf_LiquidDepth, texcoord).r);

    vec3  fragWorld = reconstructWorldPos(texcoord, effDepth);
    vec3  ray       = fragWorld - vf_CameraWorldPos;
    float dist      = length(ray);
    if (dist < 1e-4) { outScatter = vec4(0.0, 0.0, 0.0, 1.0); return; }
    vec3  rayDir = ray / dist;

    // Debug view: the fog field at this surface -- r = tree cover, g = rainfall, b = valley-layer
    // factor -- painted over the scene dimmed to 30 %. The sky keeps the plain scene.
    if (vf_DebugLand > 0.5) {
        if (dist >= vf_RenderRange) { outScatter = vec4(0.0, 0.0, 0.0, 1.0); return; }
        vec2 c = vec2(1.0, 0.5);
        if (vf_HasClimate > 0.5)
            c = textureLod(vf_ClimateTex, rayDir.xz * (dist * vf_ClimateInvSize) + vf_ClimateOffset, 0.0).rg;
        float layer = exp2(-max(vf_CamAboveTop + rayDir.y * dist, 0.0) * vf_LayerFalloffLog2);
        outScatter = vec4(0.7 * c.r, 0.7 * c.g, 0.7 * layer, 0.3);
        return;
    }

    // Debug view: the room mask of the air half a block in front of this surface (back along the view ray) --
    // green = room / hall air, brighter = more closed in (half at 6 of 8 walled sides), nothing = outdoors -- painted
    // over the scene dimmed to 30 %. Red tint: outside the mask's window, or no mask yet. The sky keeps the plain scene.
    if (vf_DebugRooms > 0.5) {
        if (dist >= vf_RenderRange) { outScatter = vec4(0.0, 0.0, 0.0, 1.0); return; }
        vec3  air  = fragWorld - rayDir * 0.5;
        float room = roomAt(air);
        vec3  col  = vec3(0.05, 0.8, 0.2) * room;
        if (!roomCovers(air)) col += vec3(0.35, 0.0, 0.0);
        outScatter = vec4(col, 0.3);
        return;
    }

    // Sun term: forward-peaked phase (Henyey-Greenstein, half isotropic). The angle is constant
    // along the ray, so the phase scales the summed visibility once at the end instead of every
    // segment. base >= (1 - g)^2 >= 0.01 for g <= 0.9 (clamped on the CPU).
    float cosT  = dot(rayDir, vf_SunDir);
    float base  = vf_Phase.y - vf_Phase.z * cosT;
    float phase = vf_Phase.w + vf_Phase.x / (base * sqrt(base));
    vec3  sunL  = vf_SunLight * phase;

    // Sky: no surface to march to, so march to the end of the shadow range like terrain beyond it.
    // A closed form cannot follow the fog field (forests, height), and the sky has to see the same
    // field as the terrain beside it or the skyline shows a seam.
    float marchDist = (dist >= vf_RenderRange) ? vf_MaxRange : min(dist, vf_MaxRange);

    // No medium in front of FogStart: T stays 1, nothing scatters.
    if (marchDist <= vf_FogStart) { outScatter = vec4(0.0, 0.0, 0.0, 1.0); return; }

    float dither    = bayer4(gl_FragCoord.xy);
    vec3  shadowDir = mat3(vf_ToShadowSpaceFar) * rayDir;

    // Colored glass, per medium (uniform: the same for every pixel). Each lit step behind a pane adds its optical depth
    // times (colour - 1); the medium's light is then 1 + that sum / its optical depth -- the colour of its sunlit air,
    // weighted as the opacity builds up. Without glass the sums stay 0 and the light is exactly as before.
    bool glassOut  = vf_GlassStandard > 0.5;
    bool glassRoom = vf_GlassRoom > 0.5;
    if (glassOut || glassRoom) vf_glassSize = vec2(textureSize(vf_GlassTex, 0));
    vec3 tauGlass  = vec3(0.0);   // the outdoor medium's colour sum
    vec3 roomGlass = vec3(1.0);   // the room medium's light colour

    // The part of the ray inside the room boxes [r0, r1] (empty: r1 <= r0), past FogStart, before the surface /
    // water. When the WHOLE fogged ray lies in them -- the eye in a room box, the surface before its exit (a
    // room's wall, floor, furniture) -- the room march below carries the outdoor medium too and the outdoor
    // march is skipped: one march instead of two for every ray that ends indoors.
    float r0    = 0.0;
    float r1    = -1.0;
    bool  fused = false;
    if (vf_RoomBoxCount > 0) {
        vec2 span = roomSpan(vf_CameraWorldPos, rayDir);
        r0    = max(span.x, vf_FogStart);
        r1    = min(span.y, dist);
        fused = vf_OutdoorOn > 0.5 && r1 > r0 && span.x <= vf_FogStart && dist <= span.y;
    }

    // Only SUNLIT air is fog. Each segment's optical depth = density at the middle of its fog part x
    // that part's length (the part in front of FogStart has no fog) x the sun's visibility in it:
    // shadowed air is neither lit nor veiling, so caves, rooms and deep shade are left exactly as they
    // are, while a shaft both glows and veils what lies behind it. The visibility sample moves
    // (dithered) inside its segment. vf_OutdoorOn = 0: the outdoor medium is off this frame (only the
    // room fog). Explicit-LOD taps (the shadow map has no mips): the loop runs under a per-pixel condition.
    float tau = 0.0;   // summed sunlit optical depth of the outdoor medium along the ray
    if (vf_OutdoorOn > 0.5 && !fused) {
        float segLen     = marchDist * vf_InvSteps;
        vec3  dStep      = segLen * shadowDir;
        vec3  p          = vf_ShadowRayStart + dStep * dither;   // visibility sample inside segment 0
        p.z             -= vf_ShadowBias;
        vec2  climateDir = rayDir.xz * vf_ClimateInvSize;
        float s          = vf_FogStart;
        for (int i = 0; i < vf_StepCount; i++) {
            float t0  = segLen * float(i);
            float t1  = t0 + segLen;
            float a   = max(t0, s);
            float len = max(t1 - a, 0.0);

            // Outside the shadow map's box there is no caster information: count it as lit, as the
            // engine's far map already answers past its caster distance.
            bool  inside = all(lessThanEqual(abs(p - vec3(0.5)), vec3(0.5)));
            float vis    = inside ? textureLod(shadowMapFar, p, 0.0) : 1.0;

            float tm   = 0.5 * (a + t1);
            float dTau = densityAt(rayDir.y, tm, coverAt(climateDir, tm)) * len * vis;
            tau += dTau;
            if (glassOut && dTau > 0.0) tauGlass += dTau * glassAt(p);
            p   += dStep;
        }
    }

    // Noise around the player: its own march over only the part of the ray inside the noise cylinder
    // (and past FogStart, before the surface / water), so it is resolved finely and costs nothing on
    // rays that miss it. It sums only the noise's EXTRA optical depth -- fog modulation + its own
    // spot density, x the sun's visibility, soft at the cylinder's wall, top and bottom -- which joins
    // after the cap below. The forest mask and the fog density are the player's, folded in on the
    // CPU (both constant over a few blocks). Explicit-LOD taps: the loop runs under a per-pixel
    // condition.
    float tauNoise = 0.0;
    if (vf_NoiseModAmp > 0.0 || vf_NoiseSpotDensity > 0.0) {
        vec2  hit = noiseVolumeHit(vf_CameraWorldPos, rayDir);
        float n0  = max(hit.x, vf_FogStart);
        float n1  = min(hit.y, marchDist);
        if (n1 > n0) {
            float nLen    = (n1 - n0) * vf_NoiseInvSteps;
            float t       = n0 + nLen * dither;
            vec3  q       = vf_ShadowRayStart + shadowDir * t;
            q.z          -= vf_ShadowBias;
            vec3  qStep   = nLen * shadowDir;
            vec3  rel     = vf_CameraWorldPos + rayDir * t;   // relative to the player's feet
            vec3  relStep = rayDir * nLen;
            vec3  nx      = vf_NoiseOrigin + noiseSpace(rel);
            vec3  nxStep  = noiseSpace(relStep);
            float rIn     = (1.0 - NOISE_EDGE) * vf_NoiseRadius;
            float hIn     = (1.0 - NOISE_EDGE) * vf_NoiseHeight;
            for (int i = 0; i < vf_NoiseSteps; i++) {
                bool  inside = all(lessThanEqual(abs(q - vec3(0.5)), vec3(0.5)));
                float vis    = inside ? textureLod(shadowMapFar, q, 0.0) : 1.0;
                float edge   = (1.0 - smoothstep(rIn, vf_NoiseRadius, length(rel.xz)))
                             * (1.0 - smoothstep(hIn, vf_NoiseHeight, abs(rel.y)));
                float blob   = noiseBlob(nx);
                float extra  = vf_NoiseModAmp * (NOISE_DENSE * blob - NOISE_THIN)
                             + vf_NoiseSpotDensity * blob * blob;
                tauNoise += extra * edge * vis;
                q   += qStep;
                rel += relStep;
                nx  += nxStep;
            }
            tauNoise *= nLen;
        }
    }

    // Room fog: its own march over only the part of the ray inside the room boxes [r0, r1], so a room's
    // beam is resolved finely whatever the ray's length, and rays that miss every box skip it. Each step
    // reads the room mask; only where it is not 0 does it tap the shadow map, so the outdoor air a box also
    // holds costs one R8 fetch a step. Sums the room's own optical depth, sunlit air only like the outdoors.
    // Fused (the ray ends indoors, see above): every step taps the shadow map and also sums the outdoor
    // medium -- its density at the player (tree cover and valley layer do not change across a room) x the
    // distance falloff, advanced by one multiply a step -- in place of the skipped outdoor march.
    float tauRoom = 0.0;
    if (r1 > r0) {
        float rLen     = (r1 - r0) * vf_RoomInvSteps;
        float t        = r0 + rLen * dither;
        vec3  q        = vf_ShadowRayStart + shadowDir * t;
        q.z           -= vf_ShadowBias;
        vec3  qStep    = rLen * shadowDir;
        vec3  uvw      = (vf_CameraWorldPos + rayDir * t) * vf_RoomInvSize + vf_RoomTexBase;
        vec3  uvwStep  = rayDir * rLen * vf_RoomInvSize;
        float fall     = exp2(-t * vf_InvReachLog2);
        float fallStep = exp2(-rLen * vf_InvReachLog2);
        float lit      = 0.0;   // room mask x visibility
        float litOut   = 0.0;   // distance falloff x visibility (fused only)
        vec3  litGlass = vec3(0.0), litOutGlass = vec3(0.0);   // the same x (glass colour - 1)
        bool  glassOutHere = glassOut && fused;
        for (int i = 0; i < vf_RoomSteps; i++) {
            float room = textureLod(vf_RoomTex, uvw, 0.0).r;
            if (room > 0.0 || fused) {
                bool  inside = all(lessThanEqual(abs(q - vec3(0.5)), vec3(0.5)));
                float vis    = inside ? textureLod(shadowMapFar, q, 0.0) : 1.0;
                lit    += room * vis;
                litOut += fall * vis;
                if (vis > 0.0 && ((glassRoom && room > 0.0) || glassOutHere)) {
                    vec3 g = glassAt(q) * vis;
                    litGlass    += room * g;
                    litOutGlass += fall * g;
                }
            }
            fall *= fallStep;
            q    += qStep;
            uvw  += uvwStep;
        }
        tauRoom = vf_RoomDensity * lit * rLen;
        if (glassRoom && lit > 0.0) roomGlass = vec3(1.0) + litGlass / lit;
        if (fused) {
            tau = vf_FogAtPlayer * litOut * rLen;
            if (glassOutHere) tauGlass = vf_FogAtPlayer * litOutGlass * rLen;
        }
    }

    // The outdoor medium's light colour, from its own march (or the fused room march) -- before the cap and the
    // noise, which only rescale and add to its optical depth.
    vec3 outGlass = tau > 0.0 ? vec3(1.0) + tauGlass / tau : vec3(1.0);

    // The light is the same all along the ray and every bit of opacity is sunlit air, so the result
    // depends only on the summed optical depth -- which makes the fog cap exact: a ray never holds
    // more fog than MaxFogDepth blocks of sunlit fog (see the uniforms), however much lit air it
    // crosses outdoors. The noise's and the room's extra depth join after the cap, so the spots near
    // the player and a room's beam stay visible on top of a capped outdoor ray (thin noise gaps can
    // take depth away; never below 0). One exp2 for the whole ray.
    float over = tau - vf_TauKnee;
    if (over > 0.0) tau = vf_TauKnee + vf_TauSpan * (1.0 - exp2(-over * vf_TauSpanInvLog2));
    tau = max(tau + tauNoise, 0.0);
    float tauSum  = tau + tauRoom;
    float opacity = 1.0 - exp2(-tauSum * LOG2E);

    // Every bit of opacity is sunlit air, so the in-scattered light is the total opacity 1 - T times the
    // light -- for two media with their own light (outdoor and room brightness), each medium's light
    // weighted by its share of the optical depth. Without room fog (share 0) this is exactly the
    // outdoor fog alone.
    float roomShare = tauSum > 0.0 ? tauRoom / tauSum : 0.0;
    vec3  light     = mix((sunL + vf_AmbientLight) * outGlass,
                          (vf_RoomSunLight * phase + vf_RoomAmbientLight) * roomGlass, roomShare);
    vec3  scatter   = light * opacity;

    // Effect fade: S carries it in the light uniforms (folded in on the CPU), T is pulled toward 1
    // by the same amount (each medium by its own fade, weighted alike), so scene * T + S cross-fades
    // linearly into the plain scene.
    float transmit = 1.0 - mix(vf_Fade, vf_RoomFade, roomShare) * opacity;
    outScatter = vec4(scatter, transmit);

    // Room fog against the sky goes through the composite's blur like room fog against a wall. Every sky
    // texel whose ray crosses a room box is marked, not just those that came out with room fog: whether a
    // texel catches a lit step follows the dither pattern, and marking only those blurred every other
    // texel -- the pattern stayed in the sky as a grid of dots.
    if (depth >= 1.0 && r1 > r0) outDepth = VF_ROOM_SKY_DEPTH;
}
