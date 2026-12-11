// The ground: vertex colour (surface, slope, wetness) times a tiling detail picture read at two
// scales, so it has grain close to and breaks up its repeat further off. Two texture reads.
shader_type spatial;
render_mode cull_back, specular_disabled;

uniform sampler2D detail : filter_linear_mipmap, repeat_enable;

// Where the finely drawn, deforming ground lies (x0, z0, x1, z1): the points strictly inside drop
// out of sight under it (scripts/DeformPatch.cs). Its edge is on whole metres, as these points are.
uniform vec4 hole = vec4(1e9, 1e9, -1e9, -1e9);

// A whole place's forest (scripts/PlaceTerrain.cs): the vertex colour's alpha is how much of the
// ground is under trees; from forest_from to forest_full metres away (where its trees are no longer
// drawn) that share of it is painted the dark green of a forest seen from afar, as the web game does.
uniform vec3 forest_colour = vec3(0.05, 0.08, 0.04);
uniform float forest_from = 1e9;
uniform float forest_full = 2e9;

varying vec2 world_xz;
varying float away;

void vertex() {
	world_xz = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
	away = length((MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz - CAMERA_POSITION_WORLD);
	if (world_xz.x > hole.x + 0.01 && world_xz.x < hole.z - 0.01 && world_xz.y > hole.y + 0.01 && world_xz.y < hole.w - 0.01) {
		VERTEX.y -= 40.0;
	}
}

void fragment() {
	float near = texture(detail, world_xz * 0.35).r;
	float wide = texture(detail, world_xz * 0.023).r;
	vec3 c = mix(COLOR.rgb, forest_colour, COLOR.a * smoothstep(forest_from, forest_full, away));
	ALBEDO = c * (0.55 + 0.6 * near) * (0.75 + 0.5 * wide);
	ROUGHNESS = 0.95;
}
