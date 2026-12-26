#version 330 core

// SheyderMod: Water SSR - environment cubemap capture.
// Run once per cube face, over the face's own render target. Each texel stands for a world
// direction; we project that direction through the CURRENT camera and, if it lands on screen,
// fold the scene colour there into the cube. This is the SSR march in reverse: instead of
// searching the screen for a reflection, we file the screen away by direction so a later frame
// can look up the directions that are no longer on screen at all.
//
// Only distant pixels are admitted (env_nearCut): a direction-only cube carries no parallax, so
// near geometry stored in it would swim as the player walks, and the screen-space march already
// owns the near field. Sky (depth == 1) always qualifies.
//
// The accumulation itself lives in the blender (see WaterEnvCubemap): rgb lerps towards the new
// sample by the alpha we output, alpha accumulates as a saturating "over" so it reads as
// confidence. Texels with nothing to contribute discard and cost no blend.

uniform sampler2D sceneColor;
uniform sampler2D sceneDepth;

uniform mat4  env_viewProj;   // proj * cameraMatrixOrigin: world direction -> clip space
uniform vec2  env_linDepth;   // (proj[3].z, proj[2].z), the depth linearisation terms
uniform vec3  env_faceZ;      // this face's centre direction
uniform vec3  env_faceS;      // ...and its two in-plane axes, so the texel -> direction
uniform vec3  env_faceT;      //    mapping stays the GL cube face table, not a camera guess
uniform float env_rate;       // per-frame blend rate for a covered direction
uniform float env_nearCut;    // blocks: nearer than this is refused, 2x this is full weight

in  vec2 texcoord;
out vec4 outColor;

void main(void){

    vec2 st  = texcoord * 2.0 - 1.0;
    vec3 dir = normalize(env_faceZ + env_faceS * st.x + env_faceT * st.y);

    // Direction (w = 0) so this is the screen position of the point at infinity along dir --
    // exactly the parallax-free assumption the cube is built on.
    vec4 clip = env_viewProj * vec4(dir, 0.0);
    if (clip.w <= 0.0) discard;                     // behind the camera
    vec3 ndc = clip.xyz / clip.w;
    vec2 ae  = abs(ndc.xy);
    if (max(ae.x, ae.y) >= 1.0) discard;            // outside the frustum: keep what we had

    vec2  uv = ndc.xy * 0.5 + 0.5;
    float d  = texture(sceneDepth, uv).r;

    float w = 1.0;
    if (d < 1.0){
        float dist = env_linDepth.x / (env_linDepth.y + 2.0 * d - 1.0);
        w = smoothstep(env_nearCut, env_nearCut * 2.0, dist);
        if (w <= 0.0) discard;                      // near geometry: not environment
    }

    // Feather the screen border so a direction leaving the frustum stops updating gradually
    // instead of freezing on a half-stretched edge texel.
    w *= 1.0 - smoothstep(0.9, 1.0, max(ae.x, ae.y));
    w *= env_rate;
    if (w <= 0.0) discard;

    outColor = vec4(texture(sceneColor, uv).rgb, w);
}
