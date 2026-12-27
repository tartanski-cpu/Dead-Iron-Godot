// A far tree: a flat card with a photo of that tree from the right side (8 round it, at 3 heights), two
// triangles. The cards are in the world all the time; each folds itself up while its tree is drawn better.
// It turns to the point between your eyes, never to each eye, or the two would not agree in the headset.
#include "res://shaders/tree_shared.gdshaderinc"
uniform sampler2DArray card_t : source_color, filter_linear_mipmap, repeat_disable;
#ifndef QUEST
uniform sampler2DArray card_n_t : filter_linear_mipmap, repeat_disable;
#endif
uniform float through = 0.65;

varying flat vec4 own;          // variant, light, autumn, how much of it shows
varying flat vec3 frame;        // the two photos either side of this view, and how far between
varying flat vec2 turned;       // cos, sin of the tree's own yaw
varying flat float row;
varying vec2 cell;
#ifdef QUEST
varying vec3 light_here;
#endif

void vertex() {
	vec3 base = MODEL_MATRIX[3].xyz;
	float w = length(MODEL_MATRIX[0].xyz);
	float h = length(MODEL_MATRIX[1].xyz);
	int layer = int(INSTANCE_CUSTOM.x + 0.5);
	float d = distance(base, eye);
	float shown = arriving(d, mid_m) * step(d, far_m);
	vec3 mid = base + vec3(0.0, dims[layer].y * h, 0.0);
	vec3 to = normalize(eye - mid);
#ifndef QUEST
	bool sun = PROJECTION_MATRIX[3][3] > 0.5;
	if (sun) {
		shown = d < shadow_m || d > 260.0 ? 0.0 : 1.0;
		to = normalize(INV_VIEW_MATRIX[2].xyz);
	}
#endif
	turned = normalize(vec2(MODEL_MATRIX[0].x, -MODEL_MATRIX[0].z));
	// Which photo: its height by row, its side by column (in the tree's own frame).
	float el = asin(clamp(to.y, -1.0, 1.0)) + (INSTANCE_CUSTOM.z - 0.5) * 0.12;
	row = el < 0.2618 ? 0.0 : (el < 0.7854 ? 1.0 : 2.0);
	float e = row * 0.5236;
	vec2 dh = normalize(to.xz + vec2(1e-5, 0.0));
	vec2 local = vec2(turned.x * dh.x - turned.y * dh.y, turned.y * dh.x + turned.x * dh.y);
	float f = fract(atan(local.y, local.x) / 6.2831853) * 8.0;
	frame = vec3(mod(floor(f), 8.0), mod(floor(f) + 1.0, 8.0), smoothstep(0.25, 0.75, fract(f)));
	vec3 out_h = vec3(dh.x, 0.0, dh.y);
	vec3 fwd = out_h * cos(e) + vec3(0.0, sin(e), 0.0);
	vec3 right = cross(vec3(0.0, 1.0, 0.0), out_h);
	vec3 up = cross(fwd, right);
	float hw = dims[layer].x;
	float hh = (dims[layer].y * cos(e) + hw / 1.03 * sin(e)) * 1.03;
	VERTEX = mid + right * UV.x * hw * w + up * UV.y * hh * mix(h, w, sin(e) * 0.5);
#ifndef QUEST
	if (sun) VERTEX -= to * hw * w * 0.5;    // stand the shadow card behind the tree, or it halves its own light
	else
#endif
	VERTEX.xz += vec2(1.0, 0.55) * (UV.y + 1.0) * 0.03 * sin(TIME * 0.8 + INSTANCE_CUSTOM.z * 6.283);
	NORMAL = fwd;
#ifdef QUEST
	// (Rounded across the card, so a wood has a sunny side and a shaded one.)
	light_here = lit(normalize(fwd * 0.6 + right * UV.x + vec3(0.0, 0.35 + 0.3 * UV.y, 0.0)), through) * INSTANCE_CUSTOM.y;
#endif
	cell = vec2(UV.x, -UV.y) * 0.5 + 0.5;
	own = vec4(INSTANCE_CUSTOM.x, INSTANCE_CUSTOM.y, INSTANCE_CUSTOM.w, shown);
	if (shown == 0.0) VERTEX = base;
}

void fragment() {
	if (own.w < 1.0 && turn(FRAGCOORD.xy) >= own.w) discard;
	vec2 size = vec2(8.0, 3.0);
	vec2 c = clamp(cell, vec2(0.006), vec2(0.994));
	vec3 ua = vec3((vec2(frame.x, row) + c) / size, own.x);
	vec3 ub = vec3((vec2(frame.y, row) + c) / size, own.x);
	vec4 a = mix(texture(card_t, ua), texture(card_t, ub), frame.z);
	ALPHA = clamp(a.a * (1.0 + lod_of(cell * vec2(128.0, 256.0)) * 0.22), 0.0, 1.0);
	ALPHA_SCISSOR_THRESHOLD = 0.42;
	ALPHA_ANTIALIASING_EDGE = 0.3;
	ALPHA_TEXTURE_COORDINATE = cell * vec2(128.0, 256.0);
	float leaf = smoothstep(0.9, 1.25, a.g / max(a.r, 0.001));    // trunks don't turn in autumn
	vec3 col = mix(a.rgb, foliage(a.rgb, own.z), leaf);
#ifdef QUEST
	ALBEDO = col * light_here;
#else
	ALBEDO = col * own.y;
	BACKLIGHT = ALBEDO * through * leaf;
	ROUGHNESS = 0.9;
	SPECULAR = 0.15;
	vec3 n = mix(texture(card_n_t, ua).xyz, texture(card_n_t, ub).xyz, frame.z) * 2.0 - 1.0;
	n = normalize(n + vec3(0.0, 0.001, 0.0));
	n = vec3(turned.x * n.x + turned.y * n.z, n.y, -turned.y * n.x + turned.x * n.z);
	NORMAL = normalize((VIEW_MATRIX * vec4(n, 0.0)).xyz);
#endif
}
