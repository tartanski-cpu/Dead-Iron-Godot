shader_type spatial;
// A tool held before the eyes on a flat screen (scripts/ToolModels.cs): drawn in front of whatever it would poke into,
// its own pieces still sorted among themselves (its depth squeezed into the nearest slice).
render_mode shadows_disabled;

void vertex() {
	POSITION = PROJECTION_MATRIX * (MODELVIEW_MATRIX * vec4(VERTEX, 1.0));
	POSITION.z = POSITION.w * 0.6 + POSITION.z * 0.4;
}

void fragment() {
	ALBEDO = pow(COLOR.rgb, vec3(2.2));
	ROUGHNESS = 0.75;
}
