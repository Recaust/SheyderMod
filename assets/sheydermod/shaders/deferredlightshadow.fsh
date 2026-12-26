#version 330 core
// SheyderMod: the shadow lookup gathers four texels in one fetch (textureGather). Core from 4.00; here at the
// top, where an #extension has to stand. dynshadowapply.fsh falls back to four texelFetch without it.
#extension GL_ARB_texture_gather : enable

// SheyderMod: half-resolution dynamic point-light shadow factor.
//
// Computes only the expensive half of the dynamic-light shadows -- the cube-sampled occlusion fraction
// (`blocked`) -- at reduced resolution. The deferred relight then upsamples this (depth-aware) and
// applies it at full resolution with dl_applyFactor, so the cube taps are paid over roughly a quarter
// of the pixels. Reads the same G-buffer depth + normal the relight reconstructs from, so the world
// position and normal fed to the shadow test are identical to the full-res path's.

uniform sampler2D gNormal;
uniform sampler2D gDepth;

// The opaque pass's position target (NEAREST). Read only for the first-person hands and held item, whose
// depth cannot be turned back into a position (see main) -- their forward shaders write their real
// view-space position here.
uniform sampler2D gPositionIn;

uniform mat4 invProjectionMatrix;
uniform mat4 invModelViewMatrix;

in vec2 texcoord;

// An RG16F target: R = blocked in [0,1] (dl_computeBlocked already clamps; 0 = fully lit or no light), G =
// view-space z at the sample, for the blur's and the relight's depth-aware weights. The sun factor
// (deferredsunshadow.fsh) has its own target (its history), read by the relight with the same taps.
layout(location = 0) out vec4 outFactor;

// The strongest visible lamp glint (DL_LAMP_SPEC in dynshadowapply.fsh), into its own R16F target that the
// shadow blur never touches -- relative to the strongest light arriving here. The relight scales it by the
// lamp's real brightness from the G-buffer, the blurred visibility and the specular map.
layout(location = 1) out float outLampSpec;

// DL_COMPUTE pulls in the expensive half of dynshadowapply.fsh -- dl_computeBlocked + dl_accumulate and
// every cube sampler / light array / froxel grid they need. The relight includes the same file WITHOUT
// this define, so it compiles only the apply tail (dl_applyFactor) and declares none of these samplers.
#define DL_COMPUTE
#define DL_LAMP_SPEC
#include dynshadowapply.fsh

// Squared distance (blocks, from the camera origin) inside which a pixel may be a first-person hand: their
// pulled depth rebuilds to a point inside the player's head (see main), well within this.
const float DL_HAND_RADIUS2 = 64.0;

void main(void)
{
    // ONE full-res texel per half-res sample, for everything: depth, normal and flag all describe the same
    // pixel, and the position is rebuilt at THAT pixel's centre. The shadow lookup compares against the
    // receiver's own plane, so the plane has to be a real one -- a filtered read at the corner of four
    // full-res pixels would blend two surfaces' normals and depths at every block edge into a plane neither
    // of them lies in. The relight's depth-aware upsample then takes it from here (G = this pixel's view z).
    vec2  fullSize = vec2(textureSize(gPositionIn, 0));
    ivec2 px       = ivec2(texcoord * fullSize);
    vec2  pxUv     = (vec2(px) + 0.5) / fullSize;

    // The position from the depth buffer -- right for everything but the hands (below).
    float projZ  = texelFetch(gDepth, px, 0).r;
    vec4  ndcPos = vec4(vec3(pxUv, projZ) * 2.0 - 1.0, 1.0);
    vec4  viewPos = invProjectionMatrix * ndcPos;
    viewPos.xyz /= viewPos.w;
    vec4 worldPos = invModelViewMatrix * vec4(viewPos.xyz, 1.0);

    // The normal (and with it the hand flag) only where it can change the result. A point outside the sphere
    // round every light's reach gets nothing from dl_computeBlocked -- its first test rejects it before the
    // normal is ever used -- so there the answer is "no occlusion" without the fetch. The hands are always
    // read: their depth rebuilds to a point inside the player's head, inside DL_HAND_RADIUS2. Most of a frame
    // is terrain and sky no lamp comes near, and a full-res normal fetch is the bulk of this pass's traffic.
    vec3 toBounds = worldPos.xyz - dl_bounds.xyz;
    bool lightNear = dl_count > 0 && dot(toBounds, toBounds) < dl_bounds.w;
    if (!lightNear && dot(worldPos.xyz, worldPos.xyz) >= DL_HAND_RADIUS2)
    {
        outFactor = vec4(0.0, viewPos.z, 0.0, 0.0);
        outLampSpec = 0.0;
        return;
    }

    vec4 nrm4 = texelFetch(gNormal, px, 0);

    // FIRST-PERSON HANDS AND HELD ITEM. They are drawn with their own (hand) field of view and write a depth
    // pulled toward the eye, so reconstructing them from the depth buffer lands a point inside the player's
    // head -- where the player's own third-person body in the entity store shadows them from every lamp it
    // stands between. Their forward shaders flag them (normal .w = -1) and leave their REAL view-space
    // position in the position target, so they are shaded there, with the entity store left out: hands
    // receive the world's shadows, never their own body's. The -1 band only: -2 is the own body (below).
    bool fpHand = nrm4.w < -0.5 && nrm4.w > -1.5;
    if (fpHand)
    {
        viewPos  = vec4(texelFetch(gPositionIn, px, 0).xyz, 1.0);
        worldPos = invModelViewMatrix * vec4(viewPos.xyz, 1.0);
    }

    // Same normal reconstruction as the relight: rebuild by hand and pass the vec3(0) sentinel through
    // untouched (normalize() would turn it back into the NaN it exists to avoid).
    vec3  nrmWorld = (invModelViewMatrix * vec4(nrm4.xyz, 0.0)).xyz;
    float nrmLen2  = dot(nrmWorld, nrmWorld);
    vec3  normal   = nrmLen2 > 1e-8 ? nrmWorld * inversesqrt(nrmLen2) : vec3(0.0);

    // The eye sits at the view-space origin, so the direction to it is just -viewPos, turned into the world
    // frame the normal and the lights are in.
    dl_specView = normalize((invModelViewMatrix * vec4(-viewPos.xyz, 0.0)).xyz);

    // THE OWN BODY takes no shadow from the player's own carried light (DL_FLAG_OWN): the first-person hands and
    // held item (-1) and the own body itself (-2, entityanimated.fsh marks it by entity id) -- both read from the
    // normal texel fetched above, so telling them apart costs nothing.
    dl_selfPixel = nrm4.w < -0.5;

    // The hand's view z (not its pulled depth) goes out with the factor, so the blur and the relight's
    // depth-aware upsample keep the hands apart from the world behind them.
    float blocked = dl_computeBlocked(worldPos.xyz, normal, nrm4.w, !fpHand);
    outFactor = vec4(blocked, viewPos.z, 0.0, 0.0);
    outLampSpec = dl_specLamp;
}
