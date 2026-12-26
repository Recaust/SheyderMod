// SheyderMod: WorldFog (atmospheric distance fog), fragment include.
// Blends each pixel toward a fog colour with distance (fog = 1 - exp(-fallOff*dist),
// beginning past a fade-start distance). The fog colour is an azimuthal gradient ring
// computed per frame on the CPU: warm toward the sun, cool on the opposite side, with
// adjustable sun-cone sharpness and saturation. Early-outs when off or in the near
// clear zone.

uniform float wf_Density;
uniform float wf_FadeStart;
uniform float wf_FallOff;
uniform vec3  wf_ColSun;
uniform vec3  wf_ColOpp;
uniform vec3  wf_SunAz;
uniform float wf_SunScatterExp;
uniform float wf_Saturation;
uniform float wf_Intensity = 1.0;

vec3 wf_fogColor(vec3 viewDir) {

    vec3  vh  = vec3(viewDir.x, 0.0, viewDir.z);
    float vhl = length(vh);
    vh = (vhl > 1e-4) ? vh / vhl : vec3(1.0, 0.0, 0.0);

    float t = 0.5 + 0.5 * dot(vh, wf_SunAz);

    t = pow(clamp(t, 0.0, 1.0), wf_SunScatterExp);

    vec3 col = mix(wf_ColOpp, wf_ColSun, t);

    float luma = dot(col, vec3(0.2126, 0.7152, 0.0722));
    return max(vec3(0.0), mix(vec3(luma), col, wf_Saturation));
}

vec4 applyWorldFog(vec4 color, vec3 worldPos) {

    if (wf_Density * wf_Intensity <= 0.001) return color;

    float dist = length(worldPos);
    float eff  = max(0.0, dist - wf_FadeStart);

    float factor = clamp(wf_Density * (1.0 - exp(-wf_FallOff * eff)), 0.0, 1.0);
    factor      *= wf_Intensity;

    if (factor <= 0.001) return color;

    vec3 fogCol = wf_fogColor(worldPos / dist);

    return vec4(mix(color.rgb, fogCol, factor), color.a);
}
