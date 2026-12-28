// A tyre's foot (the web game's pixelPaint.ts TYRE_FLAT_GLSL, line for line; drawing only, no draw
// call or triangle more): let down, `tyre_flat`, its foot pressed flat by as much as the model has
// her hub lower; under its load, `tyre_load` (the web game's change set 453, squash Q), its lower
// half bulging out by up to that much at the foot, pressed flat again at the ground. The hub stands
// where the model has it and the foot stays on the ground, its walls bulge, the rim and the top of
// the tyre keep their shape. Each wheel sets its own values (instance uniforms: one material for all).
// Otherwise as the merged truck's plain material: vertex colours (sRGB), roughness 0.75.
shader_type spatial;
render_mode cull_back;

#include "res://shaders/tyre.gdshaderinc"
#ifdef RICH
#include "res://shaders/rich_plain.gdshaderinc"
varying vec3 at;
varying vec3 way;
#endif

/// A wreck's (scripts/OtherTrucks.cs): her rims gone to rust, her rubber grey.
instance uniform float tyre_age = 0.0;

void vertex() {
	COLOR.rgb = mix(pow((COLOR.rgb + vec3(0.055)) * (1.0 / (1.0 + 0.055)), vec3(2.4)), COLOR.rgb * (1.0 / 12.92), lessThan(COLOR.rgb, vec3(0.04045)));
#ifdef RICH
	at = VERTEX;
	way = NORMAL;
#endif
	VERTEX = squashed(VERTEX);
}

void fragment() {
	float bright = dot(COLOR.rgb, vec3(0.33));
	ALBEDO = mix(COLOR.rgb, mix(vec3(0.03, 0.028, 0.024), vec3(0.16, 0.062, 0.026), smoothstep(0.03, 0.08, bright)) * (0.75 + 0.9 * bright), tyre_age);
	ROUGHNESS = 0.75;
	METALLIC = 0.0;
#ifdef RICH
	vec3 px = dFdx(at), py = dFdy(at);
	float rubber = 1.0 - smoothstep(0.03, 0.06, bright);
	vec4 skin = laid(at, way, rubber > 0.5 ? 5.0 : 2.0, rubber > 0.5 ? 7.0 : 0.0, px, py), rusty = laid(at, way, 1.7, 1.0, px, py);
	ALBEDO = mix(COLOR.rgb, vec3(0.03, 0.028, 0.024), tyre_age * rubber) * skin.rgb * 4.67;
	float r = (1.0 - rubber) * smoothstep(1.0 - tyre_age * 1.1, 1.1 - tyre_age * 1.1, rusty.a);
	ALBEDO = mix(ALBEDO, rusty.rgb * 0.85, r);
	ROUGHNESS = mix(mix(0.5, 0.85, rubber), 0.92, r);
#endif
}
