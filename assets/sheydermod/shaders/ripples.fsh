// SheyderMod: Water ripples (analytic expanding rings), fragment include.
// Sums a set of CPU-maintained ripple events over each liquid fragment, each a
// world-anchored expanding ring modelled as amp * cos(k*d) * gaussian(d) around its
// current radius. Returns a signed crest height (the interference / foam texture) and
// an unsigned envelope (overlap density). Rings are rejected cheaply by Y band and
// squared distance so only nearby crests pay the transcendentals; zero rings cost nothing.

#define RP_MAX 64

uniform vec4 rp_a[RP_MAX];
uniform vec4 rp_b[RP_MAX];
uniform int  rp_count;

const float RP_K       = 3.0;
const float RP_BAND    = 0.35;
const float RP_INVBAND = 1.0 / RP_BAND;
const float RP_YBAND   = 1.5;
const float RP_CUT     = 1.5;
const float RP_FOAM   = 0.6;
const float RP_FOAMUP = 1;
const float RP_FOAMDN = 0.4;
const float RP_DENS    = 0.3;
const float RP_DENSMAX = 0.6;

vec2 rippleField(vec3 localPos) {
    if (rp_count <= 0) return vec2(0.0);

    float h = 0.0;
    float e = 0.0;
    for (int i = 0; i < rp_count; i++) {
        vec4 a = rp_a[i];

        if (abs(localPos.y - a.y) > RP_YBAND) continue;

        vec2 pq = localPos.xz - a.xz;
        float r2 = dot(pq, pq);
        float outer = a.w + RP_CUT;
        if (r2 > outer * outer) continue;

        float d = sqrt(r2) - a.w;
        if (d < -RP_CUT) continue;

        vec4 b  = rp_b[i];
        float g = exp(-d * d * b.y * RP_INVBAND);
        h += b.x * cos(RP_K * d) * g;
        e += b.x * g;
    }
    return vec2(h, e);
}

// Field for the Water-SSR reflection break-up: the overlap ENVELOPE (.x) and its analytic gradient
// in world XZ (.yz). The composite dims the reflection by the envelope and wobbles it by the
// gradient. The envelope is a gaussian shell at each source's expanding radius, so it already reads
// as an expanding ring -- no cos/sin needed (cheaper than the surface crest), only one exp per source.
vec3 rippleSsr(vec3 localPos) {
    if (rp_count <= 0) return vec3(0.0);

    float e  = 0.0;
    vec2  ge = vec2(0.0);
    for (int i = 0; i < rp_count; i++) {
        vec4 a = rp_a[i];

        if (abs(localPos.y - a.y) > RP_YBAND) continue;

        vec2 pq = localPos.xz - a.xz;
        float r2 = dot(pq, pq);
        float outer = a.w + RP_CUT;
        if (r2 > outer * outer) continue;

        float r = sqrt(r2);
        float d = r - a.w;
        if (d < -RP_CUT) continue;

        vec4 b = rp_b[i];
        float amp = b.x * exp(-d * d * b.y * RP_INVBAND);
        e += amp;

        // d(env_i)/d(d) = amp * (-2 d b.y RP_INVBAND); d(d)/d(xz) = pq / r (radial). Guard r -> 0.
        ge += (r > 1e-4 ? amp * (-2.0 * d * b.y * RP_INVBAND) / r : 0.0) * pq;
    }
    return vec3(e, ge);
}
