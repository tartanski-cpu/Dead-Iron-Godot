// The finely drawn ground round the truck (scripts/DeformPatch.cs): a flat grid of points lifted
// in the vertex shader to the survey plus the soil map's mud (ruts, berms, thrown spoil), its
// slope worked out there too. Coloured as the ground round it, turned to wet mud where wheels have
// worked it, with water standing in deep ruts on soft ground. One draw call.
shader_type spatial;
render_mode cull_back;

uniform sampler2D survey : filter_nearest;      // R: the survey's height less base_y
uniform sampler2D mud : filter_linear;          // R: mud above (+) or below (-) the survey; G: how worked (0..1); B: the last tyre's heading (radians)
uniform sampler2D land : filter_nearest;        // R: the land class (the model's surface: 0 grass, 1 gravel, 2 tarmac, 3 a track's earth) / 4
uniform sampler2D ground_col : filter_linear;   // RGB: the ground's own colour (linear); A: softness
uniform sampler2D detail : filter_linear_mipmap, repeat_enable;
// On a whole place: RG its share of track and of the hill's own cover, B tree cover, for its photo
// layers (shaders/place_layers.gdshaderinc), as the ground round the patch draws them.
uniform sampler2D layer_share : filter_linear;
uniform float dry_specular = 0.3;
#include "res://shaders/place_layers.gdshaderinc"
uniform float n = 161.0;
uniform float cell = 0.1;
uniform float base_y = 0.0;
uniform vec3 rut_col;
uniform vec3 spoil_col;
uniform vec3 water_col;
uniform float puddle = 0.05;
uniform float puddle_soft = 0.55;
uniform vec3 crushed_col;
uniform vec3 soil_col;
uniform float packed = 0.85;
uniform float tear = 0.035;
uniform float mud_from = 0.45;
uniform float tread = 1.0;

varying vec2 world_xz;
varying float vh;
varying float away;

float height(ivec2 p) {
	p = clamp(p, ivec2(0), ivec2(int(n) - 1));
	return texelFetch(survey, p, 0).r + texelFetch(mud, p, 0).r;
}

void vertex() {
	ivec2 p = ivec2(round(UV * (n - 1.0)));
	float m = texelFetch(mud, p, 0).r;
	VERTEX.y = texelFetch(survey, p, 0).r + m + base_y;
	if (COLOR.a < 0.5) VERTEX.y -= 1.5;  // the skirt round its edge
	vh = m;
	float hx = height(p + ivec2(1, 0)) - height(p - ivec2(1, 0));
	float hz = height(p + ivec2(0, 1)) - height(p - ivec2(0, 1));
	NORMAL = normalize(vec3(-hx, 2.0 * cell, -hz));
	world_xz = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xz;
	away = length((MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz - CAMERA_POSITION_WORLD);
}

// A tyre's lugs as printed in soft ground: chevrons across her track, 0 in a groove, 1 on a lug's print.
float lugs(vec2 xz, float heading) {
	vec2 f = vec2(sin(heading), cos(heading));
	vec2 side = vec2(f.y, -f.x);
	float along = dot(xz, f), across = dot(xz, side);
	float v = fract(along * 5.5 + abs(fract(across * 3.2) - 0.5) * 1.2);
	return smoothstep(0.30, 0.42, v) * (1.0 - smoothstep(0.78, 0.9, v));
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
	vec4 g = texture(ground_col, UV);
	vec4 m = texture(mud, UV);
	float worked = clamp(m.g, 0.0, 1.0);
	int surf = int(texture(land, UV).r * 4.0 + 0.5);
	float near = texture(detail, world_xz * 0.35).r;
	float wide = texture(detail, world_xz * 0.023).r;
	float fine = texture(detail, world_xz * 1.7).r;
	vec3 ground = g.rgb * (0.55 + 0.6 * near) * (0.75 + 0.5 * wide);
	if (has_layers > 0.5) {
		vec4 cv = texture(layer_share, UV);
		ground = place_layers(ground, world_xz, away, cv.rg, cv.b) * place_light(world_xz);
	}
	float depth = -vh;
	// The mark by land class.
	vec3 marked;
	if (g.a >= mud_from) {
		// Mud: dark and wet down in a rut, paler where turned up; the tyre's lugs printed in a rut's floor.
		float down = smoothstep(0.004, 0.12, depth);
		marked = mix(spoil_col, rut_col, down) * (0.8 + 0.4 * fine);
		float print = lugs(world_xz, m.b) * smoothstep(0.02, 0.05, depth) * tread;
		marked *= mix(0.8, 1.12, print);
	} else if (surf == 0) {
		// Grass: flattened and darker where pressed; torn through to the soil where deeper.
		marked = mix(crushed_col * (0.7 + 0.6 * near), soil_col * (0.8 + 0.4 * fine), smoothstep(tear * 0.6, tear, depth));
	} else {
		// A track's earth or gravel: packed a little darker.
		marked = ground * packed;
	}
	// On a whole place the ground is drawn from photos, far paler than these set colours: a mark there
	// darkens the ground's own picture instead (deeper, darker), so a fresh rut is not a black hole.
	if (has_layers > 0.5) {
		float deep = smoothstep(0.004, 0.12, depth);
		marked = ground * (g.a >= mud_from ? mix(0.8, 0.55, deep) * mix(0.9, 1.05, lugs(world_xz, m.b) * smoothstep(0.02, 0.05, depth) * tread) : surf == 0 ? mix(0.85, 0.7, smoothstep(tear * 0.6, tear, depth)) : packed);
	}
	vec3 c = mix(ground, marked, worked);
	float water = smoothstep(puddle, puddle + 0.03, depth) * smoothstep(puddle_soft, puddle_soft + 0.1, g.a);
	ALBEDO = mix(c, water_col, water);
	float wet = worked * smoothstep(mud_from, mud_from + 0.1, g.a) * smoothstep(0.004, 0.12, depth);
	ROUGHNESS = mix(mix(0.95, 0.55, wet), 0.06, water);
	SPECULAR = mix(dry_specular, 0.6, water);
}
