shader_type spatial;
render_mode unshaded, depth_draw_never, cull_disabled, shadows_disabled, blend_add;
// Sparks and a welding arc off a tool (scripts/WorkEffects.cs): a soft dot turned to the eye, its size the
// instance's, its colour linear. One that flies is a streak along the way it goes: the instance's second axis, in the
// world, as long as it goes while the eye takes it in (none: a dot).
void vertex() {
	float s = length(MODEL_MATRIX[0].xyz);
	vec3 way = MODEL_MATRIX[1].xyz;
	vec3 across = cross(way, MODEL_MATRIX[3].xyz - INV_VIEW_MATRIX[3].xyz);
	if (length(way) > s * 1.01 && length(across) > 1e-5) MODELVIEW_MATRIX = VIEW_MATRIX * mat4(vec4(normalize(across) * s, 0.0), vec4(way, 0.0), INV_VIEW_MATRIX[2] * s, MODEL_MATRIX[3]);
	else MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0] * s, INV_VIEW_MATRIX[1] * s, INV_VIEW_MATRIX[2] * s, MODEL_MATRIX[3]);
}
void fragment() {
	float d = length(UV - vec2(0.5)) * 2.0;
	ALBEDO = COLOR.rgb;
	ALPHA = COLOR.a * pow(max(0.0, 1.0 - d), 1.5);
}
