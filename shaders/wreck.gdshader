// A WRECK's body (scripts/WreckLook.cs; the web game's decay looks, cheaply): the merged truck's vertex
// colours in one surface, her paint in the shade her livery gives it, faded, with rust coming through by
// noise in her own frame (so it stays put on her) and moss where rain sits. One draw call; no pictures.
// The vertices' alpha says what a piece is: 1 painted sheet, 0.5 other metal, 0 rubber, glass, seats.
shader_type spatial;
render_mode cull_disabled;

#ifdef RICH
#include "res://shaders/rich_plain.gdshaderinc"
#endif

instance uniform vec4 livery = vec4(1.0, 1.0, 1.0, 0.0);
/// How rusty (0..1), how mossy (0..1), and a number of her own to move the noise by.
instance uniform vec3 decay = vec3(0.5, 0.0, 0.0);

varying vec3 at;
varying vec3 up;

void vertex() {
	COLOR.rgb = mix(pow((COLOR.rgb + vec3(0.055)) * (1.0 / (1.0 + 0.055)), vec3(2.4)), COLOR.rgb * (1.0 / 12.92), lessThan(COLOR.rgb, vec3(0.04045)));
	at = VERTEX + vec3(decay.z);
	up = NORMAL;
}

float hash(vec3 p) {
	p = fract(p * 0.3183099 + vec3(0.1, 0.23, 0.37));
	p *= 17.0;
	return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
}
float noise(vec3 x) {
	vec3 i = floor(x), f = fract(x);
	f = f * f * (3.0 - 2.0 * f);
	return mix(mix(mix(hash(i), hash(i + vec3(1, 0, 0)), f.x), mix(hash(i + vec3(0, 1, 0)), hash(i + vec3(1, 1, 0)), f.x), f.y),
		mix(mix(hash(i + vec3(0, 0, 1)), hash(i + vec3(1, 0, 1)), f.x), mix(hash(i + vec3(0, 1, 1)), hash(i + vec3(1, 1, 1)), f.x), f.y), f.z);
}

void fragment() {
	float paint = smoothstep(0.6, 0.9, COLOR.a), metal = smoothstep(0.2, 0.4, COLOR.a);
	vec3 c = COLOR.rgb * mix(vec3(1.0), livery.rgb, paint);
	// Faded and dirty with standing.
	float grey = dot(c, vec3(0.3, 0.55, 0.15));
	c = mix(c, vec3(grey) * vec3(1.02, 1.0, 0.95), 0.35 + 0.35 * decay.x) * mix(1.0, 0.62, paint);
	float big = noise(at * 3.1), fine = noise(at * 17.0);
	float n = big * 0.68 + fine * 0.32;
	c *= 0.86 + 0.2 * fine;
	// Rust: from the noise's peaks down, further the older she is.
	float line = mix(0.72, 0.3, decay.x);
	float r = smoothstep(line, line + 0.17, n) * metal;
	vec3 rust = mix(vec3(0.115, 0.042, 0.018), vec3(0.27, 0.098, 0.034), fine);
	c = mix(c, rust, r);
	// Moss on what faces the sky.
	float m = smoothstep(0.72, 0.8, noise(at * 5.3 + vec3(7.0)) * 0.7 + fine * 0.3 + 0.16 * decay.y) * smoothstep(0.55, 0.85, up.y) * step(0.01, decay.y);
	c = mix(c, vec3(0.045, 0.075, 0.018) * (0.8 + 0.6 * fine), m * 0.9);
#ifdef RICH
	vec3 q = at - vec3(decay.z), px = dFdx(at), py = dFdy(at);
	vec4 rusty = laid(q, up, 1.7, 1.0, px, py), worn = laid(q, up, 2.0, 0.0, px, py);
	r = smoothstep(line - 0.01, line + 0.02, n + (rusty.a - 0.5) * 0.2) * metal;
	c = mix(COLOR.rgb * mix(vec3(1.0), livery.rgb, paint), c, 0.6) * worn.rgb * 4.67;
	c = mix(c, rusty.rgb * mix(1.0, 0.6, smoothstep(line, line + 0.25, n)), r);
	c = mix(c, vec3(0.045, 0.075, 0.018) * (0.5 + 1.1 * worn.a), m * 0.9);
#endif
	ALBEDO = c;
	ROUGHNESS = 0.9;
	METALLIC = 0.0;
}
