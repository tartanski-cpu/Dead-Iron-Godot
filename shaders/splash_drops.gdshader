// Drops thrown up by a truck in water: the web game's PC drops (view/waterSpray.ts DROP_VERT,
// DROP_FRAG). Each an instance of one small quad (a MultiMesh, one draw call), drawn as the short
// line it makes in a moment along its motion across the view. INSTANCE_CUSTOM: its velocity
// (world, m/s) and its size (m).
shader_type spatial;
render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;

uniform float streak = 0.035;
uniform float opacity = 0.85;
uniform vec3 sun_light : source_color;
uniform vec3 sky_light : source_color;

varying float thin;

void vertex() {
	vec4 mv = MODELVIEW_MATRIX * vec4(0.0, 0.0, 0.0, 1.0);
	vec3 mvel = (VIEW_MATRIX * vec4(INSTANCE_CUSTOM.xyz, 0.0)).xyz;
	vec2 d = mvel.xy;
	float L = length(d);
	vec2 ax = L > 1e-4 ? d / L : vec2(0.0, 1.0);
	vec2 ay = vec2(ax.y, -ax.x);
	float size = INSTANCE_CUSTOM.w;
	float len = size + L * streak;
	mv.xy += ax * VERTEX.y * len + ay * VERTEX.x * size;
	// (A long streak is the same water spread thinner.)
	thin = clamp(size * 2.5 / len, 0.3, 1.0);
	POSITION = PROJECTION_MATRIX * mv;
}

void fragment() {
	vec2 p = UV * 2.0 - 1.0;
	float r = length(p);
	if (r > 1.0) discard;
	// A clear drop: bright at its middle where it catches the light, its edge the sky's.
	float body = 1.0 - r * r;
	float core = pow(body, 3.0);
	ALBEDO = vec3(0.86, 0.92, 0.96) * (sky_light * 1.5 + sun_light * (0.55 + 1.6 * core));
	ALPHA = opacity * thin * (0.35 + 0.65 * body);
}
