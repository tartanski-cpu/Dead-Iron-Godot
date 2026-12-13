// A whole place's ground (scripts/PlaceTerrain.cs): the web game's colours in the vertices, and near
// you its photo layers, as the web game's ground shader draws them (view/terrainView.ts,
// CONFIG.terrain.trackTex and vergeTex): the made track (gravel, a track's earth) from the place's
// three track pictures, the hill's cover beside it from its three verge pictures. UV.x is a point's
// share of track, UV.y its share of the hill's own cover (scripts/PlaceTerrain.cs Colour).
shader_type spatial;
render_mode cull_back, specular_disabled;

uniform sampler2D detail : filter_linear_mipmap, repeat_enable;
#include "res://shaders/place_layers.gdshaderinc"

uniform vec4 hole = vec4(1e9, 1e9, -1e9, -1e9);
uniform vec3 forest_colour = vec3(0.05, 0.08, 0.04);
uniform float forest_from = 1e9;
uniform float forest_full = 2e9;

varying vec2 world_xz;
varying float away;

void vertex() {
	world_xz = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
	away = length((MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz - CAMERA_POSITION_WORLD);
}

// The barn's inspection pit's mouth (scripts/Barn.cs): the barn's middle and turn (x, z, cos, sin), the mouth in its frame (x0, z0, x1, z1). Not drawn there: you look down into the pit.
uniform vec4 pit_at = vec4(0.0, 0.0, 1.0, 0.0);
uniform vec4 pit_rect = vec4(1e9, 1e9, -1e9, -1e9);

void fragment() {
	{
		vec2 o = world_xz - pit_at.xy;
		vec2 l = vec2(o.x * pit_at.z - o.y * pit_at.w, o.x * pit_at.w + o.y * pit_at.z);
		if (l.x > pit_rect.x && l.x < pit_rect.z && l.y > pit_rect.y && l.y < pit_rect.w) discard;
	}
	// Under the fine patch round the truck (scripts/DeformPatch.cs) this ground is not drawn. Cut per
	// pixel, not by dropping points: a place's squares are 5 m or more apart off the fine ground, so a
	// dropped point pulled a slope down well outside the patch.
	if (world_xz.x > hole.x && world_xz.x < hole.z && world_xz.y > hole.y && world_xz.y < hole.w) {
		discard;
	}
	float near = texture(detail, world_xz * 0.35).r;
	float wide = texture(detail, world_xz * 0.023).r;
	vec3 c = COLOR.rgb * (0.55 + 0.6 * near) * (0.75 + 0.5 * wide);
	c = place_layers(c, world_xz, away, UV, COLOR.a);
	ALBEDO = mix(c, forest_colour, COLOR.a * smoothstep(forest_from, forest_full, away));
	ROUGHNESS = 0.95;
}
