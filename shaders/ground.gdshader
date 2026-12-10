// The ground: vertex colour (surface, slope, wetness) times a tiling detail picture read at two
// scales, so it has grain close to and breaks up its repeat further off. Two texture reads.
shader_type spatial;
render_mode cull_back, specular_disabled;

uniform sampler2D detail : filter_linear_mipmap, repeat_enable;

varying vec2 world_xz;

void vertex() {
	world_xz = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
}

void fragment() {
	float near = texture(detail, world_xz * 0.35).r;
	float wide = texture(detail, world_xz * 0.023).r;
	ALBEDO = COLOR.rgb * (0.55 + 0.6 * near) * (0.75 + 0.5 * wide);
	ROUGHNESS = 0.95;
}
