// A tyre's foot (the web game's pixelPaint.ts TYRE_FLAT_GLSL, line for line; drawing only, no draw
// call or triangle more): let down, `tyre_flat`, its foot pressed flat by as much as the model has
// her hub lower; under its load, `tyre_load` (the web game's change set 453, squash Q), its lower
// half bulging out by up to that much at the foot, pressed flat again at the ground. The hub stands
// where the model has it and the foot stays on the ground, its walls bulge, the rim and the top of
// the tyre keep their shape. Each wheel sets its own values (instance uniforms: one material for all).
// Otherwise as the merged truck's plain material: vertex colours (sRGB), roughness 0.75.
shader_type spatial;
render_mode cull_back;

instance uniform float tyre_flat = 0.0;
instance uniform float tyre_load = 0.0;
instance uniform float tyre_spin = 0.0;
/// A wreck's (scripts/OtherTrucks.cs): her rims gone to rust, her rubber grey.
instance uniform float tyre_age = 0.0;
uniform float tyre_r = 0.61;
uniform float tyre_rim = 0.3;

void vertex() {
	COLOR.rgb = mix(pow((COLOR.rgb + vec3(0.055)) * (1.0 / (1.0 + 0.055)), vec3(2.4)), COLOR.rgb * (1.0 / 12.92), lessThan(COLOR.rgb, vec3(0.04045)));
	if (tyre_flat + tyre_load > 0.0001) {
		float tc = cos(tyre_spin), ts = sin(tyre_spin);
		vec3 th = vec3(VERTEX.x, tc * VERTEX.y - ts * VERTEX.z, ts * VERTEX.y + tc * VERTEX.z);
		float tr = length(th.yz);
		if (tr > tyre_rim && th.y < 0.0) {
			float tcos = -th.y / tr;
			float tro = tyre_r + tyre_load * tcos;
			float tr0 = tyre_rim + (tr - tyre_rim) * (tro - tyre_rim) / (tyre_r - tyre_rim);
			float tdepth = tyre_r - tyre_flat;
			float reach = max(tyre_rim, min(tro, tdepth / max(tcos, 0.001)));
			float tk = (reach - tyre_rim) / (tro - tyre_rim);
			float tnew = tyre_rim + (tr0 - tyre_rim) * tk;
			th.yz *= tnew / tr;
			float tlost = max(0.0, tr0 - tnew) / (tyre_r - tyre_rim);
			th.x *= 1.0 + 0.5 * tlost * min(1.0, (tr - tyre_rim) / (0.5 * (tyre_r - tyre_rim)));
		}
		VERTEX = vec3(th.x, tc * th.y + ts * th.z, -ts * th.y + tc * th.z);
	}
}

void fragment() {
	float bright = dot(COLOR.rgb, vec3(0.33));
	ALBEDO = mix(COLOR.rgb, mix(vec3(0.03, 0.028, 0.024), vec3(0.16, 0.062, 0.026), smoothstep(0.03, 0.08, bright)) * (0.75 + 0.9 * bright), tyre_age);
	ROUGHNESS = 0.75;
	METALLIC = 0.0;
}
