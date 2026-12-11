// The rivers', lakes' and pools' surface: the web game's PC water (view/waterView.ts LIT_VERT,
// LIT_FRAG), on the Quest too. One mesh, one draw call (scripts/Water.cs). Each point carries
// its colour (COLOR), and in CUSTOM0 the water's motion there (x, z m/s) and how much of it is
// white water.
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;

#include "res://shaders/water_shade.gdshaderinc"

uniform sampler2D ripples : repeat_enable, filter_linear_mipmap;
uniform float ripple = 2.4;

varying vec3 world;
varying vec2 flow;
varying float white;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	flow = CUSTOM0.xy;
	white = CUSTOM0.z;
}

// The ripples' slope at p (in ripple squares), carried along f (squares a cycle): read at two
// phases half a cycle apart and blended, so the picture moves with the water without ever
// being stretched where the flow changes.
vec2 carried(vec2 p, vec2 f, float cycle, float off) {
	float t = TIME / cycle + off;
	float a = fract(t), b = fract(t + 0.5);
	vec2 s0 = texture(ripples, p - f * a).rg - 0.5;
	vec2 s1 = texture(ripples, p + 0.37 - f * b).rg - 0.5;
	return mix(s0, s1, abs(1.0 - 2.0 * a));
}

void fragment() {
	vec2 p = world.xz / ripple;
	float speed = length(flow);
	// Two sizes of ripple, the small ones faster and more upset where the water runs fast.
	vec2 s = carried(p, flow * 2.0 / ripple, 2.0, 0.0) + carried(p * 2.3 + 0.21, flow * 2.0 * 2.3 / ripple, 1.3, 0.31) * (0.7 + 0.5 * speed);
	float k = 0.55 + 0.9 * min(1.2, speed) + 1.2 * white;
	vec3 n = normalize(vec3(-s.x * k, 1.0, -s.y * k));
	vec3 cam = INV_VIEW_MATRIX[3].xyz;
	vec3 V = normalize(cam - world);
	// White water: lace carried down fast, thick where it falls steepest.
	float foam = 0.0;
	if (white > 0.01) {
		float t = TIME / 0.8;
		float a = fract(t), b = fract(t + 0.5);
		vec2 fl = flow * 0.8 * 0.6;
		vec2 q = world.xz * 0.6;
		float amount = white * (0.55 + 0.4 * white);
		foam = mix(foam_cover(ripples, q - fl * a, amount), foam_cover(ripples, q + 0.43 - fl * b, amount), abs(1.0 - 2.0 * a));
	}
	vec3 col = water_shade(COLOR.rgb, n, V, foam);
	float fres = pow(1.0 - clamp(dot(n, V), 0.0, 1.0), 5.0);
	ALBEDO = col;
	ALPHA = clamp(0.8 + 0.25 * fres + 0.2 * foam, 0.0, 1.0);
}
