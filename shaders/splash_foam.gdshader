// Foam and ripple rings lying on the water: the web game's PC foam (view/waterSpray.ts FOAM_VERT,
// FOAM_FRAG). Each an instance of one flat square (a MultiMesh, one draw call), turned and sized
// by its transform. INSTANCE_CUSTOM: age (0..1 of its life), strength, ring (1) or foam (0), a random number.
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;

uniform sampler2D lace_map : repeat_enable, filter_linear_mipmap;
uniform vec3 sun_light : source_color;
uniform vec3 sky_light : source_color;
uniform vec3 sun_dir;

varying vec2 lace_at;
varying vec4 look;

void vertex() {
	look = INSTANCE_CUSTOM;
	vec3 w = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	// (The lace is fixed to the water, not the patch, so it does not swim as the patch grows.)
	lace_at = w.xz * 0.35 + look.w * 7.0;
}

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	if (r > 1.0) discard;
	float age = look.x;
	float a;
	vec3 light = sun_light * (0.4 + 0.6 * max(sun_dir.y, 0.0)) + sky_light * 1.4;
	vec3 col;
	if (look.z > 0.5) {
		// A ripple ring: a bright line of the sky in the water, thinning as it widens.
		float w = 0.08 + 0.1 * age;
		a = smoothstep(1.0 - 2.0 * w, 1.0 - w, r) * (1.0 - smoothstep(1.0 - w, 1.0, r));
		a *= (1.0 - age) * (1.0 - age) * look.y * 0.7;
		col = vec3(0.85, 0.9, 0.95) * light;
	} else {
		// Foam: thick when new, breaking up into lace and thinning as it ages.
		float lace = texture(lace_map, lace_at).b;
		float clump = texture(lace_map, lace_at * 0.29 + 0.17).a;
		// (Mostly the soft clumps: the bubbles' walls alone looked like spiders' webs.)
		float n = lace * 0.15 + clump * 0.95;
		float amount = (1.0 - r * r) * (1.0 - age) * (0.5 + 0.7 * look.y);
		float th = 1.25 - amount * 1.5;
		a = smoothstep(th, th + 0.4, n) * min(0.85, look.y * 1.4) * (1.0 - age * age);
		col = vec3(0.93, 0.95, 0.96) * light;
	}
	if (a < 0.004) discard;
	ALBEDO = col;
	ALPHA = clamp(a, 0.0, 1.0);
}
