// A truck's bow wave: the web game's view/waterSpray.ts WAVE_VERT, WAVE_FRAG. CUSTOM0: how far
// out (0 at her, 1 at its edge), foam, how much shows (0 over dry ground and at its edges).
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;

#include "res://shaders/water_shade.gdshaderinc"

uniform sampler2D ripples : repeat_enable, filter_linear_mipmap;
uniform vec3 water : source_color;

varying vec3 world;
varying vec3 wnormal;
varying vec3 wave;

void vertex() {
	world = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	wnormal = (MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz;
	wave = CUSTOM0.xyz;
}

void fragment() {
	if (wave.z < 0.01) discard;
	vec3 n = normalize(wnormal);
	if (n.y < 0.0) n = -n;
	// Small ripples on it, and the foam's lace streaming out from her.
	vec2 rip = texture(ripples, world.xz * 0.6 + vec2(TIME * 0.13, -TIME * 0.09)).rg - 0.5;
	n = normalize(n + vec3(-rip.x, 0.0, -rip.y) * 0.5);
	vec3 V = normalize(INV_VIEW_MATRIX[3].xyz - world);
	float foam = foam_cover(ripples, world.xz * 0.6 + vec2(TIME * 0.05, TIME * 0.11), wave.y);
	vec3 col = water_shade(water, n, V, foam);
	float fres = pow(1.0 - clamp(dot(n, V), 0.0, 1.0), 5.0);
	float a = (0.8 + 0.2 * fres) * mix(1.0, 0.98, foam);
	ALBEDO = col;
	ALPHA = clamp(a * wave.z, 0.0, 1.0);
}
