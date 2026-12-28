// Her metal, paint, rubber and seats (the web game's view/pixelPaint.ts in its flat look, no pictures). A point's
// colour is hers as built; its alpha says what it is (the paint's number, 128 more for a sheet that may rust through).
// WORN: rust, holes, moss and restoration work too; a truck with none of it wears the plain shader (no noise, no discard).
#include "res://shaders/truck_places.gdshaderinc"
#ifdef WORN
#include "res://shaders/rust.gdshaderinc"
#endif
#ifdef TYRE
#include "res://shaders/tyre.gdshaderinc"
/// The wheel's middle in the design frame its shape is drawn in (its node is put that much back).
uniform vec3 tyre_at;
#endif

/// Her livery's tint, and how faded; the colour she was painted since (w 1: it takes the place of her own).
uniform vec4 place_b[72];
uniform vec4 place_c[72];
/// Moss; where in the work picture its cells begin (-1: not worked on); 1 machinery's grime.
uniform vec4 place_d[72];
/// Its first cell; how many cells each way.
uniform vec4 place_e[72];
uniform vec4 place_f[72];
uniform sampler2DArray work : filter_nearest, hint_default_black;
uniform vec4 palette[16];
uniform vec3 rust_colour = vec3(0.21, 0.07, 0.027);
uniform vec3 moss_colour = vec3(0.0782, 0.1441, 0.0252);

/// A dented truck's own mesh: its points are pressed, and CUSTOM1 is where each was (her rust and work are kept by that).
uniform bool pressed = false;

varying vec3 at;
varying flat ivec2 which;   // place, paint
varying flat float sheet;   // may rust through
varying vec4 box;
#ifdef RICH
#include "res://shaders/truck_rich.gdshaderinc"
#endif

vec3 linear_of(vec3 c) {
	return mix(pow((c + vec3(0.055)) * (1.0 / 1.055), vec3(2.4)), c * (1.0 / 12.92), lessThan(c, vec3(0.04045)));
}

void vertex() {
	int p = int(UV.x + 0.5), h = int(UV.y + 0.5);
	int stuff = int(COLOR.a * 255.0 + 0.5);
	sheet = stuff > 127 ? 1.0 : 0.0;
	which = ivec2(p, stuff & 127);
	COLOR.rgb = linear_of(COLOR.rgb);
	at = pressed ? CUSTOM1.xyz : VERTEX;
	box = CUSTOM0;
	// (A place that is off her is no size at all, so nothing of it is drawn.)
	VERTEX = place_a[p].x > 0.5 ? vec3(0.0, -1000.0, 0.0) : hinged(VERTEX, 1.0, h);
#ifdef RICH
	nd = NORMAL;
	vec4 stands = MODEL_MATRIX * vec4(VERTEX, 1.0);
	vec2 off = max(vec2(0.0), abs(vec2(dot(roof_x, stands), dot(roof_z, stands))) - roof_half);
	indoors = 1.0 - smoothstep(0.0, 1.5, off.x + off.y);
	vec3 tx = hinged(vec3(1.0, 0.0, 0.0), 0.0, h), ty = hinged(vec3(0.0, 1.0, 0.0), 0.0, h), tz = hinged(vec3(0.0, 0.0, 1.0), 0.0, h);
	turn_x = normalize((MODELVIEW_MATRIX * vec4(tx, 0.0)).xyz);
	turn_y = normalize((MODELVIEW_MATRIX * vec4(ty, 0.0)).xyz);
	turn_z = normalize((MODELVIEW_MATRIX * vec4(tz, 0.0)).xyz);
#endif
	NORMAL = hinged(NORMAL, 0.0, h);
#ifdef TYRE
	VERTEX = squashed(VERTEX - tyre_at) + tyre_at;
#endif
}

#ifndef RICH
float speck_of(vec3 q) { return fract(sin(dot(q, vec3(12.9898, 78.233, 37.719))) * 43758.5453); }

#ifdef WORN
float moss_noise(vec3 p) { return rust_noise(p); }
// THICK RUST: scale, dark and crusted, flecked with bright rust and pitted; darker still and eaten thin round a hole.
vec3 crust(vec3 was, float rf, vec3 d, vec4 a) {
	float sc = rust_hash(ivec3(floor(d * 70.0)));
	float flake = rust_hash(ivec3(floor(d * 26.0)) + ivec3(7, 3, 1));
	vec3 c = mix(rust_colour * 0.42, rust_colour * 1.18, sc * sc) * (flake > 0.8 ? 0.6 : 1.0);
	float near = a.y > 0.0 ? smoothstep(a.y, a.y + 0.05, rf) : 1.0;
	c *= mix(0.32, 1.0, near);
	return mix(was, c, smoothstep(a.z, a.z - 0.025, rf));
}
#endif

void fragment() {
	int place = which.x, paint = which.y;
	vec4 a = place_a[place], b = place_b[place], c4 = place_c[place];
	vec3 c = COLOR.rgb;
	float rough = paint == 0 || paint == 8 || paint == 9 || paint == 5 ? 0.92 : 0.72, shine = 0.0;
	vec3 fresh = c;
	if (paint == 1) {
		vec3 w = c * b.rgb;
		if (c4.w > 0.5) w = c4.rgb * dot(c, vec3(0.3, 0.55, 0.15));
		fresh = w;
		c = mix(w, vec3(dot(w, vec3(0.3, 0.55, 0.15))) * 1.25, b.w);
		rough = mix(0.5, 0.85, min(1.0, b.w * 2.5));
	}
#ifdef WORN
	vec4 m4 = place_d[place];
	bool metal = paint == 1 || paint == 2 || paint == 6;
	bool holey = sheet > 0.5;
	bool worked = false;
	float rf = 2.0;
	if (metal && max(a.y, max(a.z, a.w)) > 0.0 || m4.y >= 0.0 && metal) {
		vec3 d = at + vec3(0.00037);
		rf = rust_field(d, box);
		if (rf < a.w) {
			c = mix(rust_colour, c, 0.18) * (rf < a.w * 0.55 ? 0.72 : 1.05);
			rough = 0.95;
		} else if (rf < a.w + 0.02) c = mix(rust_colour, c, 0.55);
		if (m4.y < 0.0) {
			if (holey && rf < a.y) discard;
			if (rf < a.z + 0.03) { c = crust(c, rf, d, a); rough = 1.0; }
		} else {
			// RESTORATION WORK (sim/Restore.cs): the 4 cm cell this point is in, and what has been done to it (a
			// texel: its state times 32, plus how dull bare metal has gone, or its paint's colour).
			ivec3 q = ivec3(floor(d / 0.04) - place_e[place].xyz), n = ivec3(place_f[place].xyz);
			int v = 0;
			if (q.x >= 0 && q.y >= 0 && q.z >= 0 && q.x < n.x && q.y < n.y && q.z < n.z) {
				int k = int(m4.y + 0.5) + q.x + n.x * (q.y + n.y * q.z);
				v = int(texelFetch(work, ivec3(k & 255, (k >> 8) & 255, k >> 16), 0).r * 255.0 + 0.5);
			}
			int state = v >> 5;
			float dull = float(v & 31) / 31.0;
			float speck = speck_of(floor(d * vec3(90.0, 23.0, 90.0)));
			worked = state > 0 && state != 5;
			vec3 steel = vec3(0.66, 0.67, 0.7) * (0.82 + 0.3 * speck);
			vec3 dulled = mix(rust_colour, vec3(0.45), 0.25);
			if (state == 0) {
				if (rf < a.z + 0.03) { c = crust(c, rf, d, a); rough = 1.0; }
			} else if (state == 1) {
				c = mix(vec3(0.62, 0.63, 0.66) * (0.82 + 0.3 * speck), dulled, dull * 0.9);
				rough = 0.42; shine = 0.6 * (1.0 - dull);
			} else if (state == 2) {
				c = vec3(0.5, 0.51, 0.49);
				rough = 0.95;
			} else if (state == 3) {
				int tint = v & 31;
				c = tint > 0 && tint < 16 ? palette[tint].rgb : fresh;
				rough = 0.42;
			} else if (state == 4) {
				// A welded patch cut to the hole's own shape, its bead round that edge; past it, metal ground bright.
				float over = rf - (a.y + 0.07);
				rough = 0.5; shine = 0.5;
				if (a.y > 0.0 && over > 0.0) c = over < 0.014 ? vec3(0.78, 0.76, 0.7) * (0.8 + 0.4 * speck) : steel;
				else c = vec3(0.44, 0.45, 0.47) * (0.9 + 0.2 * speck);
			} else if (state == 5) {
				if (holey && rf < a.y) discard;
				c = rf < a.y ? rust_colour * 0.2 : crust(c, min(rf, a.z - 0.03), d, a);
				rough = 1.0;
			} else if (state == 7) {
				if (holey && rf < a.y) discard;
				vec3 clean = mix(steel, dulled, dull * 0.9);
				c = rf < a.y ? vec3(0.1) : rf < a.y + 0.012 ? clean * 1.18 : clean;
				rough = 0.42; shine = 0.6 * (1.0 - dull);
			} else {
				float over = rf - (a.y + 0.09);
				vec3 filler = vec3(0.6, 0.62, 0.54) * (0.94 + 0.12 * speck);
				c = a.y > 0.0 ? mix(filler, steel, smoothstep(-0.01, 0.02, over)) : filler;
				rough = 0.9;
			}
		}
	}
	// Moss on what faces the sky, in cushions, more of it the longer she has stood; none where she has been worked.
	if (m4.x > 0.0 && !worked && paint > 0 && paint != 8 && paint != 7) {
		vec3 facing = normalize(cross(dFdx(at), dFdy(at)));
		if (abs(facing.y) > 0.45) {
			vec3 mq = at / 0.11;
			float mn = moss_noise(mq) * 0.7 + moss_noise(mq * 3.1 + vec3(4.7, 1.9, 8.3)) * 0.3;
			float edge = 0.25 + m4.x * 0.175;
			float deep = smoothstep(edge - 0.05, edge - 0.16, mn);
			vec3 moss = mix(moss_colour * vec3(1.15, 1.2, 0.8), moss_colour * 0.7, deep) * (0.8 + 0.4 * speck_of(floor(at * 60.0)));
			c = mix(c, moss, smoothstep(0.45, 0.8, abs(facing.y)) * smoothstep(edge, edge - 0.05, mn) * mix(0.55, 0.9, deep));
		}
	}
	// (A caked engine or gearbox: grease and dirt until it is washed.)
	if (m4.z > 0.0 && paint != 1) c = mix(c, vec3(0.085, 0.066, 0.045) * (0.6 + 0.9 * speck_of(floor(at * 45.0))), m4.z * 0.8);
#endif
	if (!FRONT_FACING) NORMAL = -NORMAL;
	ALBEDO = c;
	ROUGHNESS = rough;
	METALLIC = shine;
}
#endif
