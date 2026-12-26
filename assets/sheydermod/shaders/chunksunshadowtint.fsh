#version 330 core

// SheyderMod: the colored glass pass (ColoredGlassMap). One glass face per fragment, into a shadow level's region of
// the colour map (its own grid: a fixed number of texels per block, see ColoredGlassMap):
//   rgb  the square root of what the face lets through, mix(1, texture colour, texture alpha) -- the blend the glass is
//        seen with. The map multiplies (cleared to white): light passes a block through two faces, so the root makes
//        each block count once, and glasses behind one another multiply like filters (grey smoky glass over pink keeps
//        the pink). Clear and milky glass passes grey, i.e. no colour (SS_GREY_SAT_LO).
//   a    the face's depth within the glass's own depth range, nearest = 1 (MAX blend: the nearest face; cleared to
//        0 = no glass, so a face never writes less than one step).
// Only glass textures count (sunshadowcaster.vsh, SS_GLASS_ONLY). A face counts where some receiver lies behind it: the
// level's depth map, looked up over the whole texel and half a texel round it, holds something deeper than the face.
// Where everything it holds is in front of the face -- a roof over a window -- the face colours nothing: the lit roof
// would take the colour otherwise. ss_tintMargin keeps faces that lie on a lit surface from colouring it (the lit solid
// faces sit half a block deeper in the map).

uniform sampler2D       tex2d;
uniform sampler2DShadow ss_levelDepth;   // the level's depth map
uniform float ss_tintMargin;             // how far (map depth) a face must lie in front of the map's depth
uniform vec4  ss_fragToMap;              // a fragment's window position -> the level's map: xy scale, zw offset
uniform vec2  ss_glassDepth;             // the glass's depth range in the map: nearest, 1 / (furthest - nearest)

// The atlas rectangles (x1, y1, x2, y2) of the glass textures on this atlas page (GlassTextureRects), for the classic
// vertex path, which cannot test a face (ss_faceTested = 0). Must match chunksunshadowtint.vsh and
// GlassTextureRects.MaxRects.
#define SS_MAX_GLASS_RECTS 96
uniform int  ss_glassRectCount;
uniform vec4 ss_glassRects[SS_MAX_GLASS_RECTS];

// A glass texel at least this opaque is a frame or a strut, not glass (the dynamic shadows' strut cut, GlassCastRects).
const float SS_OPAQUE_CUT = 0.9;

// Clear and milky glass -- quartz, vintage, smoky, plain -- is grey with a faint cast, which the receivers' hue
// saturation (ss_glassLight) would blow up into orange. A texel colours the light only as far as its own colour is
// saturated (HSV): none up to SS_GREY_SAT_LO, fully from SS_GREY_SAT_HI. Vanilla's grey glass lies at 0.17 (vintage)
// and up to 0.22 (single smoky texels), the palest coloured glass (violet) from 0.31; colourful texels of the
// multicoloured panes reach 0.6-0.99.
const float SS_GREY_SAT_LO = 0.20;
const float SS_GREY_SAT_HI = 0.28;

in vec2 uv;
flat in int ss_faceTested;

layout(location = 0) out vec4 outTint;

void main()
{
    if (ss_faceTested == 0)
    {
        bool glass = false;
        for (int i = 0; i < ss_glassRectCount; i++)
        {
            vec4 r = ss_glassRects[i];
            if (all(greaterThanEqual(uv, r.xy)) && all(lessThan(uv, r.zw))) { glass = true; break; }
        }
        if (!glass) discard;
    }

    // Base level: the colour grid has the textures' own resolution, and a strut is a texel or two wide -- a minified mip
    // would average it with the glass beside it below the cut.
    vec4 tex = textureLod(tex2d, uv, 0.0);
    // The empty texels of a frame overlay let everything through. The opaque ones -- a frame, lead struts -- colour
    // nothing either: they are struts, not glass.
    if (tex.a < 0.005 || tex.a >= SS_OPAQUE_CUT) discard;

    // The texel's centre and its four corners, each a 2x2 linear compare: together they cover the texel's depth
    // texels and one more round it. Any receiver behind the face keeps it.
    vec2  mapUv = gl_FragCoord.xy * ss_fragToMap.xy + ss_fragToMap.zw;
    vec2  h     = 0.5 * ss_fragToMap.xy;
    float ref   = gl_FragCoord.z + ss_tintMargin;
    float behind = texture(ss_levelDepth, vec3(mapUv, ref))
                 + texture(ss_levelDepth, vec3(mapUv + vec2(-h.x, -h.y), ref))
                 + texture(ss_levelDepth, vec3(mapUv + vec2( h.x, -h.y), ref))
                 + texture(ss_levelDepth, vec3(mapUv + vec2(-h.x,  h.y), ref))
                 + texture(ss_levelDepth, vec3(mapUv + vec2( h.x,  h.y), ref));
    if (behind <= 0.0) discard;

    // Grey glass passes grey: the light keeps only the hue, so it passes untinted.
    float hi   = max(max(tex.r, tex.g), tex.b);
    float lo   = min(min(tex.r, tex.g), tex.b);
    float tint = smoothstep(SS_GREY_SAT_LO, SS_GREY_SAT_HI, (hi - lo) / max(hi, 1e-4));
    vec3  col  = mix(vec3(dot(tex.rgb, vec3(0.2126, 0.7152, 0.0722))), tex.rgb, tint);

    float depthCode = 1.0 - clamp((gl_FragCoord.z - ss_glassDepth.x) * ss_glassDepth.y, 0.0, 1.0);
    outTint = vec4(sqrt(mix(vec3(1.0), col, tex.a)), max(depthCode, 1.0 / 255.0));
}
