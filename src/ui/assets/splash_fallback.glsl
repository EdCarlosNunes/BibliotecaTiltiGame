uniform float u_time;
uniform vec2  u_resolution;
uniform float u_progress;

float hash(vec2 p) { return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453123); }
float noise(vec2 p) {
    vec2 i = floor(p); vec2 f = fract(p); vec2 u = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash(i), hash(i + vec2(1.0, 0.0)), u.x),
               mix(hash(i + vec2(0.0, 1.0)), hash(i + vec2(1.0, 1.0)), u.x), u.y);
}
float fbm(vec2 p) {
    float v = 0.0; float a = 0.5;
    for (int i = 0; i < 5; i++) { v += a * noise(p); p *= 2.03; a *= 0.5; }
    return v;
}
void main() {
    vec2 uv = gl_FragCoord.xy / u_resolution.xy;
    vec2 p = (gl_FragCoord.xy - 0.5 * u_resolution.xy) / u_resolution.y;
    float n1 = fbm(uv * 3.2 + vec2(u_time * 0.015, -u_time * 0.01));
    float n2 = fbm(uv * 6.5 - vec2(u_time * 0.02, u_time * 0.012));
    vec3 col = mix(vec3(0.02, 0.05, 0.12), vec3(0.06, 0.24, 0.42), n1);
    col += vec3(0.18, 0.08, 0.34) * pow(n2, 2.2) * 0.55;
    if (uv.y < 0.36) {
        float depth = 0.36 / max(0.36 - uv.y, 0.02);
        vec2 gridUV = vec2(p.x * depth * 1.4, depth * 0.45 + u_time * 0.65);
        vec2 g = abs(fract(gridUV - 0.5) - 0.5) / fwidth(gridUV);
        float line = 1.0 - min(min(g.x, g.y), 1.0);
        col += vec3(0.12, 0.65, 0.92) * line * 0.42 * smoothstep(0.36, 0.04, uv.y);
    }
    vec2 starCell = floor(uv * 180.0);
    float s = hash(starCell);
    if (s > 0.9965) { col += vec3(0.85, 0.96, 1.0) * (0.55 + 0.45 * sin(u_time * 3.0 + s * 60.0)); }
    if (uv.x > 0.12 && uv.x < 0.88 && uv.y > 0.09 && uv.y < 0.112) {
        float t = (uv.x - 0.12) / 0.76;
        if (t < u_progress) {
            col = mix(vec3(0.48, 0.36, 1.0), vec3(0.13, 0.85, 0.98), t) * (0.85 + 0.15 * sin(u_time * 5.0 - t * 12.0));
        } else { col = vec3(0.05, 0.10, 0.20); }
    }
    gl_FragColor = vec4(col, 1.0);
}
