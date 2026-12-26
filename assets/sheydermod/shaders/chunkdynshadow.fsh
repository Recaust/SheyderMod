#version 330 core

// SheyderMod: caster pass for the dynamic shadow cubes.
//
// Writes NOTHING but depth. The face's own perspective depth is the shadow map: the cube faces are depth
// array layers, which the lookup reads raw (four texels per tap) and compares against the receiver's depth
// rebuilt at each texel's centre -- see dl_accumulate in dynshadowapply.fsh. All this shader does is decide
// which fragments get to write: the light's own block, the glass struts, the cutout and the wind split.
//
// Which store a draw goes into (solid, foliage) is the layer the caster attached, so nothing has to be
// marked in the value itself.

uniform sampler2D tex2d;

/// Which half of a foliage pass this draw keeps: 1 = the WIND geometry (grass, leaves) that goes in the
/// faked/fluid foliage store, 0 = the NON-WIND geometry (roofs, doors, fences that merely render no-cull)
/// that belongs in the static solid store. The solid passes are drawn with 0 and carry no wind, so they
/// are kept. Set per draw by the caster.
uniform float dl_windPass;

/// The transparent pass casts only through these atlas rectangles (x1, y1, x2, y2): glass textures with
/// opaque texels, i.e. the lead struts of a pane (see GlassCastRects.cs). 0 for every other draw, which then
/// takes the plain cutout test. Must match GlassCastRects.MaxRects.
#define DL_MAX_CAST_RECTS 32
uniform int  dl_castRectCount;
uniform vec4 dl_castRects[DL_MAX_CAST_RECTS];

/// What a transparent-pass texel needs to cast: the strut is fully opaque, the glass around it is not.
const float DL_GLASS_ALPHA_CUT = 0.9;

/// 1 = the cube belongs to a light-emitting BLOCK and is drawn from inside it: everything inside that
/// block's cell is discarded (the lantern's own body, or a glowing full block's six faces, would otherwise
/// shadow the whole room). 0 = a carried light, which has no block of its own.
uniform float dl_ownBlock;

/// The light's own cell, as two half-widths (dl_cellRel is exact up to interpolation, ~1e-7).
///
/// The cell boundary itself holds two kinds of face, and the solid store records the NEAR side of things,
/// so they must be told apart. The light's OWN block's faces on the boundary face outward, AWAY from the light:
/// back-facing, so the solid passes cull them and the two-sided passes drop them here (!gl_FrontFacing). A
/// NEIGHBOUR's face on that same boundary faces the light -- it is the wall a lamp stands against, the face
/// that closes the lamp's cell -- and has to stay, or a lamp touching a wall would light straight through it.
/// Everything strictly INSIDE the cell is the light's own body (a lantern's frame, base and hook) and is
/// dropped whichever way it faces.
const float DL_OWN_CELL_INNER = 0.4999;   // strictly inside: the light's own body
const float DL_OWN_CELL_OUTER = 0.5001;   // the closed cell, its boundary faces included

in vec2 uv;
in vec3 dl_cellRel;
flat in float dl_hasWind;

void main()
{
	// The light's own block. Checked first: it is the cheapest test and spares the texture fetch.
	if (dl_ownBlock > 0.5)
	{
		// The cell is a cube, so "inside on every axis" is just the largest axis distance.
		vec3  dl_cellAbs = abs(dl_cellRel);
		float dl_cellMax = max(max(dl_cellAbs.x, dl_cellAbs.y), dl_cellAbs.z);
		if (dl_cellMax <= DL_OWN_CELL_OUTER && (!gl_FrontFacing || dl_cellMax < DL_OWN_CELL_INNER)) discard;
	}

	if (dl_castRectCount > 0)
	{
		// Transparent pass: only an opaque texel of a casting glass texture survives -- a web, an ice sheet
		// or the glass between the struts is discarded here. Base level on purpose: a strut is a line one
		// or two texels wide, and a minified mip averages it with the glass beside it far below the cut,
		// so a pane further from the lamp would lose its struts.
		bool inRect = false;
		for (int i = 0; i < dl_castRectCount; i++)
		{
			vec4 r = dl_castRects[i];
			if (all(greaterThanEqual(uv, r.xy)) && all(lessThan(uv, r.zw))) { inRect = true; break; }
		}
		if (!inRect || textureLod(tex2d, uv, 0.0).a < DL_GLASS_ALPHA_CUT) discard;
	}
	// Cutout foliage: the same test the engine's own chunkshadowmap.fsh does. Without it every leaf
	// block casts as a solid cube and a tree throws the shadow of a crate.
	else if (texture(tex2d, uv).a < 0.02) discard;

	// Wind-pass split: keep only the half this draw is for. A foliage pass is drawn twice -- once for its
	// wind grass (into the foliage store), once for its non-wind solids like roofs and doors (into the
	// static solid store) -- so each fragment lands in exactly one, and roofs/doors never get the fake sway.
	if ((dl_windPass > 0.5) != (dl_hasWind > 0.5)) discard;

	// A survivor writes its depth -- the fixed-function one, so nothing is output here.
}
