// A truck's wake (scripts/WaterSpray.cs DrawTrail): long streaks of foam trailing behind her.
// CUSTOM0: across the ribbon (0..1), along it (m), how white (0..1), which ribbon (0 left arm, 1 the churn, 2 right arm).
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;

#include "res://shaders/water_shade.gdshaderinc"

uniform sampler2D ripples : repeat_enable, filter_linear_mipmap;

varying vec3 world;
varying vec4 w;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	w = CUSTOM0;
}

void fragment() {
	float across = w.x;
	// Soft at both edges of the ribbon.
	float edge = sin(clamp(across, 0.0, 1.0) * PI);
	edge *= edge;
	// Streaks: the clump picture read stretched hard along the ribbon, two sizes.
	float s1 = texture(ripples, vec2(across * 0.9 + w.a * 0.31, w.y * 0.035)).a;
	float s2 = texture(ripples, vec2(across * 2.3 + w.a * 0.57 + 0.4, w.y * 0.09)).a;
	float streak = smoothstep(0.4, 0.7, s1 * 0.55 + s2 * 0.55);
	// Fine bubbles in it, fixed to the water.
	float fine = texture(ripples, world.xz * 0.45).a;
	float a = w.z * edge * (0.3 + 1.1 * streak) * (0.75 + 0.25 * fine);
	if (a < 0.004) discard;
	float ndl = max(sun_dir.y, 0.0);
	vec3 col = vec3(0.92, 0.95, 0.97) * (sun_light * (0.35 + 0.65 * ndl) + sky_light * 1.25);
	ALBEDO = col;
	ALPHA = clamp(a, 0.0, 0.92);
}
