// A grown tree, near (NEAR) or mid: trunk and limbs (COLOR.a 0) and sprays of scanned leaves (COLOR.a 1).
// COLOR.r shade, g how far up the bark, b each spray's own time; UV2 how far the wind moves it.
#include "res://shaders/tree_shared.gdshaderinc"
uniform sampler2DArray leaf_t : source_color, filter_linear_mipmap, repeat_disable;
uniform sampler2DArray bark_t : source_color, filter_linear_mipmap, repeat_enable;
#ifndef QUEST
uniform sampler2DArray bark_n_t : hint_normal, filter_linear_mipmap, repeat_enable;
#endif
uniform vec3 bark_top[16];
uniform float leaf_px = 1024.0;
uniform float through = 0.8;

varying flat vec4 own;          // species, light, autumn, how much of it shows
varying flat vec3 top;
varying vec3 wn;
#ifdef QUEST
varying vec3 light_here;
#endif

void vertex() {
	vec3 base = MODEL_MATRIX[3].xyz;
	float d = distance(base, eye);
	int sp = species_of[int(INSTANCE_CUSTOM.x + 0.5)];
#ifdef NEAR
	float shown = leaving(d, near_m);
#else
	float shown = min(arriving(d, near_m), leaving(d, mid_m));
#endif
#ifndef QUEST
	bool sun = PROJECTION_MATRIX[3][3] > 0.5;
#ifndef NEAR
	if (sun) shown = d < shadow_m ? 1.0 : 0.0;
#endif
#endif
	own = vec4(float(sp), INSTANCE_CUSTOM.y, INSTANCE_CUSTOM.w, shown);
	top = bark_top[sp];
	// Wind: the whole tree leans and recovers, each spray shivers on its own.
	float ph = INSTANCE_CUSTOM.z * 6.283 + base.x * 0.05;
	float gust = sin(TIME * 0.8 + ph) * 0.6 + sin(TIME * 1.7 + ph * 1.7) * 0.3 + 0.35;
	VERTEX.xz += vec2(1.0, 0.55) * gust * UV2.x;
	float sh = TIME * 3.3 + COLOR.b * 6.283 + ph;
	VERTEX += vec3(sin(sh), sin(sh * 1.31), cos(sh * 0.87)) * UV2.y;
	wn = NORMAL;
#ifdef QUEST
	light_here = lit(normalize(NORMAL), COLOR.a > 0.5 ? through : 0.0) * COLOR.r * INSTANCE_CUSTOM.y;
#endif
	if (shown == 0.0) VERTEX = base;
}

void fragment() {
	if (own.w < 1.0 && turn(FRAGCOORD.xy) >= own.w) discard;
	if (COLOR.a > 0.5) {
		vec4 c = texture(leaf_t, vec3(UV, own.x));
		// Small mipmaps wash thin leaves out: give them their cover back.
		ALPHA = clamp(c.a * (1.0 + lod_of(UV * leaf_px) * 0.2), 0.0, 1.0);
#ifdef QUEST
		ALBEDO = foliage(c.rgb, own.z) * light_here;
#else
		vec3 a = foliage(c.rgb, own.z) * COLOR.r * own.y;
		ALBEDO = a;
		BACKLIGHT = a * through;
		ROUGHNESS = 0.85;
		SPECULAR = 0.2;
#endif
	} else {
		ALPHA = 1.0;
		vec3 a = texture(bark_t, vec3(UV, own.x)).rgb * mix(vec3(1.0), top, COLOR.g);
#ifdef QUEST
		ALBEDO = a * light_here;
#else
		ALBEDO = a * COLOR.r;
		vec3 n = normalize(wn);
		vec2 m = texture(bark_n_t, vec3(UV, own.x)).xy * 2.0 - 1.0;
		vec3 tx = normalize(cross(vec3(0.02, 1.0, 0.01), n));
		n = normalize(n + (tx * m.x + cross(n, tx) * m.y) * 1.3);
		NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
		ROUGHNESS = 0.95;
		SPECULAR = 0.25;
#endif
	}
#ifndef QUEST
	if (COLOR.a > 0.5) NORMAL = normalize((VIEW_MATRIX * vec4(normalize(wn), 0.0)).xyz);
#endif
	ALPHA_SCISSOR_THRESHOLD = 0.42;
	ALPHA_ANTIALIASING_EDGE = 0.3;
	ALPHA_TEXTURE_COORDINATE = UV * leaf_px;
}
