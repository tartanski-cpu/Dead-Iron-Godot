// Map pass 3's grass (scripts/GrassField.cs; the web game's view/grassField.ts shader lines): each clump
// shrinks away over the last of the range, and beyond `full` as the share kept there comes down to its
// rank (INSTANCE_CUSTOM.r); those kept are wider by as much as their neighbours are missing. The wind
// bends the blades downwind, the tips most, in gusts that run across the ground. A clump is a metre tall
// in its own frame, foot at 0; COLOR is the shade up the blade (dark foot) times the instance's colour.
shader_type spatial;
render_mode cull_disabled, specular_disabled;

uniform vec3 eye;
uniform float range = 35.0;
uniform float fade_over = 5.0;
uniform float full = 12.0;
uniform float widest = 2.2;
uniform float wind_amp = 0.12;
uniform float wind_speed = 1.8;
uniform float wind_across = 9.0;
uniform vec2 wind_to = vec2(0.6, 0.8);

varying vec3 tint;

void vertex() {
	vec3 foot = MODEL_MATRIX[3].xyz;
	float away = distance(foot.xz, eye.xz);
	float fade = clamp((range - away) / fade_over, 0.0, 1.0);
	float share = min(1.0, full * full / max(away * away, 1.0));
	fade *= 1.0 - smoothstep(share * 0.8, share, INSTANCE_CUSTOM.r);
	float u = VERTEX.y;
	float gust = 0.55 + 0.45 * sin(dot(foot.xz, wind_to) * 6.2832 / wind_across - TIME * wind_speed);
	// (The wind's way in the clump's own frame: it is turned and scaled.)
	vec3 d = transpose(mat3(MODEL_MATRIX)) * vec3(wind_to.x, 0.0, wind_to.y);
	VERTEX.xz += normalize(d.xz + 1e-5) * u * u * wind_amp * gust / max(length(MODEL_MATRIX[0].xyz), 0.05);
	VERTEX *= fade;
	VERTEX.xz *= min(widest, inversesqrt(share));
	tint = COLOR.rgb;   // (the instance's colour times the blade's own shade)
	NORMAL = vec3(0.0, 1.0, 0.0);   // (lit as the ground under it)
}

void fragment() {
	ALBEDO = tint;
	// (Lit as the ground is from either side: a blade seen from behind would otherwise face down, and go dark.)
	NORMAL = normalize((VIEW_MATRIX * vec4(0.0, 1.0, 0.0, 0.0)).xyz);
	ROUGHNESS = 1.0;
}
