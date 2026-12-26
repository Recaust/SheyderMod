#version 330 core

// SheyderMod: Water SSR - temporal (TAA) resolve.
// Stabilises the low-resolution reflection by blending it with the previous frame's
// result. This frame's water surface is reprojected through the previous camera to
// find where each point sat last frame, and the sampled history is clamped to the colour
// bounds of the 3x3 neighbourhood -- over the taps carrying data, see below -- to reject
// ghosting. Falls back to the current frame off-screen or on the first frame.
//
// Empty texels are (0,0,0,0), and zero is a perfectly good colour as far as min/max is
// concerned -- so neither the neighbourhood box nor the history blend may count one as
// data. A single empty neighbour drags the box's lower bound to black, and a lower bound
// of black does not reject anything: it makes the clamp PERMISSIVE exactly where it has to
// be strict. Stale dark history beside an empty region then survives, and at FEEDBACK 0.95
// it takes ~60 frames to walk back -- a full second in which the band along an occluder
// silhouette still reads dark, however well the gate and the blur have already filled it.
// Bounding the box by the taps that actually carry data snaps it back on the next frame.

uniform sampler2D ssrCurrent;
uniform sampler2D ssrHistory;
uniform sampler2D liquidDepth;

uniform mat4  ssr_invProj;
uniform mat4  ssr_invModelView;
uniform mat4  ssr_prevViewProj;

uniform vec3  ssr_camDelta;

uniform vec2  ssr_texel;
uniform float ssr_historyValid;

in  vec2 texcoord;
out vec4 outColor;

// Same threshold as ssrblur.fsh: the gen pass writes validity >= SKY_VALIDITY (0.25) for
// everything it traced, and exactly 0 for everything it rejected.
const float VALID = 1e-4;

vec3 nvec3(vec4 p){ return p.xyz / p.w; }

void main(void){
    vec4 cur = texture(ssrCurrent, texcoord);

    if (ssr_historyValid < 0.5){ outColor = cur; return; }

    float wd = texture(liquidDepth, texcoord).r;
    if (wd >= 0.99999){ outColor = cur; return; }
    vec3 viewPos  = nvec3(ssr_invProj * vec4(vec3(texcoord, wd) * 2.0 - 1.0, 1.0));
    vec3 relCur   = (ssr_invModelView * vec4(viewPos, 1.0)).xyz;
    vec3 relPrev  = relCur + ssr_camDelta;
    vec4 prevClip = ssr_prevViewProj * vec4(relPrev, 1.0);
    if (prevClip.w <= 0.0){ outColor = cur; return; }
    vec2 histUv = (prevClip.xy / prevClip.w) * 0.5 + 0.5;
    if (histUv.x < 0.0 || histUv.x > 1.0 || histUv.y < 0.0 || histUv.y > 1.0){ outColor = cur; return; }

    vec4 hist = texture(ssrHistory, histUv);
    // Nothing was accumulated there last frame (newly disoccluded, or empty then). Blending
    // it in -- even clamped -- would drag this texel towards the darkest thing near it and
    // take the whole feedback tail to recover.
    if (hist.a <= VALID){ outColor = cur; return; }

    // Neighbourhood box, over the taps that carry data only.
    vec3  cMin = vec3( 1e30), cMax = vec3(-1e30);
    float aMin = 1e30,        aMax = -1e30;
    bool  any  = false;
    for (int x = -1; x <= 1; x++)
    for (int y = -1; y <= 1; y++){
        // Sampled before the validity test, so the set of texture calls depends only on the
        // loop indices and stays the same for every invocation.
        vec4 s = (x == 0 && y == 0) ? cur
               : texture(ssrCurrent, texcoord + vec2(float(x), float(y)) * ssr_texel);
        if (s.a <= VALID) continue;
        cMin = min(cMin, s.rgb); cMax = max(cMax, s.rgb);
        aMin = min(aMin, s.a);   aMax = max(aMax, s.a);
        any  = true;
    }
    // No data anywhere in the neighbourhood: nothing to bound the history with. This is the
    // interior of a large occluder, which the gate leaves untraced because nothing samples it.
    if (!any){ outColor = cur; return; }

    vec3  histRgb = clamp(hist.rgb, cMin, cMax);
    float histA   = clamp(hist.a,   aMin, aMax);

    const float FEEDBACK = 0.95;
    float alpha = 1.0 - FEEDBACK;
    outColor = vec4(mix(histRgb, cur.rgb, alpha), mix(histA, cur.a, alpha));
}
