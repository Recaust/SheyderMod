// SheyderMod: vanilla reflective shine under Deferred, shared by the two terrain fills (chunkopaque.fsh,
// chunktopsoil.fsh) and the relight (deferredlighting.fsh).
//
// The forward chunk shaders multiply their FINISHED pixel: chunkopaque by applyReflectiveEffect (metal blocks,
// chiseled blocks of them, ingot/plate piles, crystals), faded out by clamp(2*fog + 2*(1-b)) with b the sun shadow +
// block light, plus a glow; chunktopsoil by its snow/frost sparkle. Under Deferred neither half can do it alone: the
// fill has the inputs (uv, renderFlags) but no shadow, and its RGBA8 gColor would clip a multiplier before the
// shadow; the relight has the shadow but not the inputs. So the fill works the multiplier out and the relight applies
// it at vanilla's point in the chain.
//
// Carrier: the scratch glow.r (RGBA16F, read only by the relight), otherwise the vertex glow level. A payload is
// written only where that is 0, and is negative:
//   glow.r = -(DR_OFFSET + 8 * band + p),   p = log2 of the multiplier in [0, DR_PMAX]
// The log keeps the 16F error relative (~0.5%; up to 2% in band 3 past F = 100, white anyway). The decode tolerates
// 0.07 at a band's ends (p stops 0.15 short of the next one), more than one 16F step there (<= 1/32).
// Every topsoil fragment that does not glow carries a band, so the relight also knows which fill wrote the pixel (the
// Specular tint differs between the two forward shaders).
// glow is alpha-blended (SrcAlpha, 1-SrcAlpha, alpha too): anything semi-transparent drawn over the pixel later mixes
// the payload and pulls glow.a below 1, so a payload only counts at glow.a = 1.

const float DR_OFFSET = 1.05;
const float DR_PMAX   = 7.85;

const float DR_BAND_WEAK       = 0.0;   // ReflectiveModeWeak / Medium:  rgb *= F (F = 1 + k/2),   glow += 0.15 k
const float DR_BAND_STRONG     = 1.0;   // ReflectiveModeStrong / Mild:  rgb *= F (F = 1.4 + k/2), glow += 0.15 k
const float DR_BAND_SOIL       = 2.0;   // topsoil sparkle:              rgb *= max(1, 1 + t * light hue)
const float DR_BAND_SPARK      = 3.0;   // ReflectiveModeSparkly:        rgb *= F (F = 1 + k/2),   glow += 0.03 k
const float DR_BAND_WHITE      = 4.0;   // reflective mode 5:            rgb = 1
const float DR_BAND_SOIL_PLAIN = 5.0;   // topsoil without a sparkle:    nothing

/// Fill side: the glow.r value carrying band + p.
float dr_encode(float band, float p)
{
    return -(DR_OFFSET + 8.0 * band + clamp(p, 0.0, DR_PMAX));
}

/// Relight side: the payload's band, -1 for none (a glow level, or diluted by an overlay); p out.
float dr_decode(vec4 glowVec, out float p)
{
    p = 0.0;
    if (glowVec.r > -0.5 || glowVec.a < 0.999) return -1.0;
    float v    = -glowVec.r - DR_OFFSET;
    float band = floor((v + 0.07) * 0.125);
    p = clamp(v - 8.0 * band, 0.0, DR_PMAX);
    return band;
}

/// True where chunktopsoil's fill wrote the pixel.
bool dr_isTopsoil(float band)
{
    return band == DR_BAND_SOIL || band == DR_BAND_SOIL_PLAIN;
}

/// Relight side: applies a decoded payload to the finished terrain colour as the forward shaders do. fog = the fill's
/// vertex fog, b = sun shadow + block light brightness (getBrightnessFromShadowMap's counterpart), vtxLight = the
/// fill's vertex light (its hue is the topsoil sparkle's light colour). The glow is added unfaded, as in vanilla.
void dr_apply(inout vec3 color, inout float glow, float band, float p, float fog, float b, vec3 vtxLight)
{
    if (band < 0.0 || band >= DR_BAND_SOIL_PLAIN) return;

    if (band == DR_BAND_SOIL) {
        color *= max(vec3(1.0), vec3(1.0) + (exp2(p) - 1.0) * vtxLight / max(dot(vtxLight, vec3(1.0 / 3.0)), 1e-4));
        return;
    }

    float w = clamp(2.0 * fog + 2.0 * (1.0 - b), 0.0, 1.0);
    if (band == DR_BAND_WHITE) {
        color = mix(vec3(1.0), color, w);
        return;
    }

    // F = base + k/2, glow += scale * k  ->  glow += 2 * scale * (F - base)
    float f = exp2(p);
    color *= mix(f, 1.0, w);
    glow  += (band == DR_BAND_SPARK ? 0.06 : 0.3) * max(f - (band == DR_BAND_STRONG ? 1.4 : 1.0), 0.0);
}
