// The ground: vertex colour (surface, slope, wetness) times a tiling detail picture read at two
// scales, so it has grain close to and breaks up its repeat further off. Two texture reads.
shader_type spatial;
render_mode cull_back, specular_disabled;

uniform sampler2D detail : filter_linear_mipmap, repeat_enable;

// Where the finely drawn, deforming ground lies (x0, z0, x1, z1): the points strictly inside drop
// out of sight under it (scripts/DeformPatch.cs). Its edge is on whole metres, as these points are.
uniform vec4 hole = vec4(1e9, 1e9, -1e9, -1e9);

varying vec2 world_xz;

void vertex() {
	world_xz = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
	if (world_xz.x > hole.x + 0.01 && world_xz.x < hole.z - 0.01 && world_xz.y > hole.y + 0.01 && world_xz.y < hole.w - 0.01) {
		VERTEX.y -= 40.0;
	}
}

void fragment() {
	float near = texture(detail, world_xz * 0.35).r;
	float wide = texture(detail, world_xz * 0.023).r;
	ALBEDO = COLOR.rgb * (0.55 + 0.6 * near) * (0.75 + 0.5 * wide);
	ROUGHNESS = 0.95;
}
