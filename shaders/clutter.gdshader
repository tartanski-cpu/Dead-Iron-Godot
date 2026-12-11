// The tufts and heather round your eyes (scripts/GroundClutter.cs; the web game's view/groundClutter.ts):
// each sinks into the ground over the last of the range, and beyond `full` as the share kept there
// comes down to its rank (INSTANCE_CUSTOM.r), worked out here every frame from where your eyes are,
// so none pops in as you drive. Those kept beyond `full` are wider by as much as their neighbours
// are missing. A shape is a metre tall in its own frame, foot at 0; its colour is the instance's.
shader_type spatial;
render_mode cull_disabled, specular_disabled;

uniform vec3 eye;
uniform float range = 34.0;
uniform float fade_over = 6.0;
uniform float full = 14.0;
uniform float widest = 1.7;

void vertex() {
	vec3 foot = MODEL_MATRIX[3].xyz;
	float away = distance(foot.xz, eye.xz);
	float fade = clamp((range - away) / fade_over, 0.0, 1.0);
	float share = min(1.0, full * full / max(away * away, 1.0));
	fade *= 1.0 - smoothstep(share * 0.75, share, INSTANCE_CUSTOM.r);
	VERTEX.xz *= min(widest, inversesqrt(share));
	VERTEX.y -= 1.0 - fade;
}

void fragment() {
	ALBEDO = COLOR.rgb;
	ROUGHNESS = 1.0;
}
