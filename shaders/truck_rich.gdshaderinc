// THE TRUCKS' REAL METAL (docs/TRUCK_LOOK.md): paint with a skin to it, rust in two depths, holes, and what each tool
// leaves, out of scanned pictures (data/textures/truck_*.webp, made by tools/textures/truck_layers.py). Where the rust is
// and what has been done to her come from the same tables as the plain look (shaders/truck.gdshaderinc): only the drawing
// differs. Defined RICH by scripts/SkinLook.cs; WORN as there; FINE on the PC: rust running down, both reliefs.

/// Which way the metal faces in her design frame, and how that frame (as her hinge has turned it) lies in the view.
varying vec3 nd;
varying flat vec3 turn_x;
varying flat vec3 turn_y;
varying flat vec3 turn_z;
/// 1 under the barn's roof, 0 out from under it: metal in there has the barn to mirror, not the sky.
varying float indoors;
uniform vec4 roof_x = vec4(0.0);
uniform vec4 roof_z = vec4(0.0);
uniform vec2 roof_half = vec2(-1000.0);

/// Colour and a ragged height; facing, roughness and height. Layers: 0 paint, 1 rust, 2 scale, 3 ground steel, 4 planks, 5 cloth, 6 chequer plate, 7 rubber and hide, 8 castings, 9 primer and filler.
uniform sampler2DArray tex_colour : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray tex_relief : filter_linear_mipmap, repeat_enable, hint_default_black;
/// How much sky each spot of her sees (tools/export/skin_shade.py): its first point and 1 / its size; 0 without one (a part on its own).
uniform sampler3D shade_map : filter_linear, repeat_disable, hint_default_white;
uniform vec3 shade_from;
uniform vec3 shade_scale = vec3(0.0);
/// What bright metal and gloss see round them: overhead, level, below (scripts/SkinLook.cs).
uniform vec3 see_top = vec3(0.10, 0.22, 0.52);
uniform vec3 see_level = vec3(0.52, 0.62, 0.74);
uniform vec3 see_ground = vec3(0.10, 0.09, 0.06);
uniform float fine_far = 14.0;

const int LAYER_OF[13] = { 0, 0, 0, 1, 4, 5, 6, 8, 7, 7, 5, 7, 0 };
const float TILES[10] = { 2.0, 1.7, 2.6, 2.0, 1.0, 5.0, 3.0, 5.0, 5.0, 2.0 };
const float RELIEF[10] = { 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0, 1.0 };

vec3 see(vec3 way, float rough, float under) {
	float w = 0.04 + rough * 1.1;
	vec3 up = mix(mix(see_level, vec3(0.46, 0.48, 0.47), under), mix(see_top, vec3(0.27, 0.28, 0.275), under), smoothstep(0.0, 0.75 + rough * 0.4, way.y));
	return mix(see_ground, up, smoothstep(-w, w * 0.7, way.y));
}

vec2 on_plane(vec3 p, int ax) { return ax == 0 ? vec2(p.z, -p.y) : ax == 1 ? vec2(p.z, p.x) : vec2(p.x, -p.y); }

void fragment() {
	int place = which.x, paint = which.y;
	vec4 a = place_a[place], b = place_b[place], c4 = place_c[place];
	// Which way to lay the pictures on: from the side, from above, from the end, whichever this faces most.
	vec3 n = normalize(nd), an = abs(n);
	int ax = an.x > an.y && an.x > an.z ? 0 : an.y > an.z ? 1 : 2;
	vec2 uv = on_plane(at, ax), ux = on_plane(dFdx(at), ax), uy = on_plane(dFdy(at), ax);
	vec3 U = ax == 0 ? vec3(0.0, 0.0, 1.0) : ax == 1 ? vec3(0.0, 0.0, 1.0) : vec3(1.0, 0.0, 0.0);
	vec3 V = ax == 1 ? vec3(1.0, 0.0, 0.0) : vec3(0.0, -1.0, 0.0);
	float away = length(VERTEX), close = 1.0 - smoothstep(fine_far * 0.5, fine_far, away);

	int layer = LAYER_OF[clamp(paint, 0, 12)];
	vec3 c = COLOR.rgb, tint = c;       // what the picture's grey is multiplied by
	float own = 0.0;                     // the picture's own colour, not a grey
	float gloss = 0.0, metal = paint == 12 ? 0.8 : 0.0, rough_by = paint == 12 ? -0.06 : 0.0, relief = 1.0, step_h = 0.0, high = 0.0, dim = 1.0, wet = 0.0;
	vec3 lay = vec3(0.0); float lay_much = 0.0;   // a wash laid over the picture
	vec3 fresh = c;
	if (paint == 1) {
		vec3 w = c * b.rgb;
		if (c4.w > 0.5) w = c4.rgb * dot(c, vec3(0.3, 0.55, 0.15));
		fresh = w;
		// (Old paint chalks: paler, greyer, flat.)
		tint = mix(w, vec3(dot(w, vec3(0.3, 0.55, 0.15))) * 1.1, b.w * 0.75);
		rough_by = mix(-0.14, 0.34, min(1.0, b.w * 2.5));
		// (Kept paint is one even colour; the picture's clouding is for paint that has stood.)
		if (b.w < 0.02) gloss = 1.0;
	} else if (paint == 2) rough_by = 0.12;
	float sky = 1.0;
	if (shade_scale.x > 0.0) sky = clamp(texture(shade_map, (at + n * 0.075 - shade_from) * shade_scale).r * 1.9, 0.14, 1.0);

#ifdef WORN
	vec4 m4 = place_d[place];
	bool sheet_metal = paint == 1 || paint == 2 || paint == 6;
	bool holey = sheet > 0.5;
	bool worked = false;
	if (sheet_metal && (max(a.y, max(a.z, a.w)) > 0.0 || m4.y >= 0.0)) {
		vec3 d = at + vec3(0.00037);
		float rf = rust_smooth(d, box);
		vec4 e0 = textureGrad(tex_colour, vec3(uv * 2.0, 0.0), ux * 2.0, uy * 2.0);
		float rag = e0.a - 0.5;
		float rv = rf + rag * 0.19, rh = rf + rag * 0.035;
		float bloom = a.w, hole = a.y, thick = a.z;
		int state = 0, low = 0;
		if (m4.y >= 0.0) {
			// The 4 cm square this is in, looked up a little to one side by the picture, so a tool's edge is ragged, not a stair.
			float grain = textureGrad(tex_colour, vec3(uv * 7.0 + 0.37, 0.0), ux * 7.0, uy * 7.0).a - 0.5;
			vec3 side = (U * (rag * 0.7 + grain * 0.5) + V * (grain * 0.7 - rag * 0.5)) * 0.05;
			ivec3 n3 = ivec3(place_f[place].xyz);
			for (int go = 0; go < 2; go++) {
				ivec3 q = ivec3(floor((d + (go == 0 ? side : vec3(0.0))) / 0.04) - place_e[place].xyz);
				int v = 1;
				if (q.x >= 0 && q.y >= 0 && q.z >= 0 && q.x < n3.x && q.y < n3.y && q.z < n3.z) {
					int k = int(m4.y + 0.5) + q.x + n3.x * (q.y + n3.y * q.z);
					v = int(texelFetch(work, ivec3(k & 255, (k >> 8) & 255, k >> 16), 0).r * 255.0 + 0.5);
				}
				state = v >> 5;
				low = v & 31;
				// (1: no metal of hers in that square; look where it truly is.)
				if (v != 1) break;
			}
		}
		worked = state > 0 && state != 5;
		if (!worked) {
			if (rf < bloom) gloss = 0.0;
			if (holey && rh < hole) discard;
			float gone = smoothstep(bloom + 0.004, bloom - 0.004, rv);
			if (gone > 0.5) {
				// RUST. Thin and orange where the paint has just gone; old brown further in; scale where it is deep.
				float deep = thick > 0.0 ? smoothstep(thick + 0.02, thick - 0.05, rv) : 0.0;
				layer = deep > 0.5 ? 2 : 1;
				own = 1.0;
				high = deep > 0.5 ? 0.0022 : 0.0;
				dim = mix(1.0, 0.58, smoothstep(bloom - 0.02, bloom - 0.26, rf)) * mix(1.0, 0.78, smoothstep(0.0, 0.5, deep) * (1.0 - step(0.5, deep)));
				rough_by = 0.05;
				if (hole > 0.0) dim *= mix(0.5, 1.0, smoothstep(hole, hole + 0.03, rh));
				step_h = -0.0009 + high;
				// (Eaten thin, its edge falls away into the hole.)
				if (hole > 0.0) step_h -= 0.004 * smoothstep(hole + 0.03, hole, rh);
				metal = 0.0;
			} else {
				// PAINT over rust: it lifts and browns round where it has let go, and rust runs down from there.
				float near = bloom > 0.0 ? smoothstep(bloom + 0.07, bloom, rf + rag * 0.12) : 0.0;
				lay = vec3(0.23, 0.085, 0.03);
				lay_much = near * near * 0.62;
				step_h = 0.0007 * near;
				rough_by += near * 0.2;
#ifdef FINE
				if (ax != 1 && bloom > 0.0 && close > 0.0) {
					float above = rust_smooth(d + vec3(0.0, 0.085, 0.0), box);
					float run = smoothstep(bloom + 0.05, bloom - 0.12, above) * smoothstep(0.42, 0.75, textureGrad(tex_colour, vec3(uv * vec2(5.0, 0.35), 0.0), ux * vec2(5.0, 0.35), uy * vec2(5.0, 0.35)).a);
					lay_much = max(lay_much, run * 0.55);
				}
#endif
			}
		} else if (state == 1 || state == 7) {
			// GROUND TO STEEL: a disc's arcs, bright; it dulls, then blooms orange from its pits if it is left.
			layer = 3; own = 1.0; metal = 0.92; rough_by = 0.0;
			float dull = float(low) / 31.0;
			lay = vec3(0.30, 0.115, 0.035);
			lay_much = smoothstep(1.05 - dull * 1.15, 0.9 - dull * 1.15, rag + 0.5) * smoothstep(0.02, 0.2, dull) * 0.85;
			// (Pits the disc did not reach the bottom of, where it was scaled.)
			float pit = thick > 0.0 ? smoothstep(thick + 0.02, thick - 0.08, rf) * smoothstep(0.28, 0.40, rag) : 0.0;
			lay_much = max(lay_much, pit * 0.8);
			metal *= 1.0 - lay_much;
			rough_by += lay_much * 0.4 + dull * 0.12;
			if (state == 7) {
				if (holey && rh < hole) discard;
				if (rh < hole) dim = 0.12;
				step_h = -0.003 * smoothstep(hole + 0.022, hole, rh);
			}
		} else if (state == 2) {
			layer = 9; tint = vec3(0.27, 0.265, 0.25); metal = 0.0; rough_by = 0.0;
		} else if (state == 3) {
			layer = 0; metal = 0.0; rough_by = -0.24; gloss = 1.0; relief = 0.5;
			tint = low > 0 && low < 16 ? palette[low].rgb : fresh;
		} else if (state == 4) {
			// WELDED: a patch cut to the hole's shape, a bead of ripples round it, the metal blued by the heat; ground steel past that.
			float over = rf + rag * 0.01 - (hole + 0.055);
			layer = 3; own = 1.0; metal = 0.9;
			float bead = hole > 0.0 ? 1.0 - smoothstep(0.010, 0.017, abs(over)) : 0.0;
			vec2 g = vec2(dFdx(rf), dFdy(rf));
			vec3 along = dFdx(at) * -g.y + dFdy(at) * g.x;
			float ripple = 0.5 + 0.5 * sin(dot(at, normalize(along + vec3(1e-7))) * 760.0) * (1.0 - smoothstep(0.0012, 0.003, length(ux) + length(uy)));
			step_h = bead * (0.0028 + 0.0011 * ripple);
			float heat = smoothstep(0.085, 0.017, abs(over)) * (1.0 - bead);
			lay = mix(vec3(0.42, 0.27, 0.10), vec3(0.12, 0.13, 0.22), smoothstep(0.35, 0.75, heat));
			lay_much = hole > 0.0 ? smoothstep(0.05, 0.4, heat) * 0.62 : 0.0;
			dim = mix(over < 0.0 && hole > 0.0 ? 0.66 : 1.0, 0.72 + 0.2 * ripple, bead);
			if (bead > 0.5) { rough_by = 0.12; relief = 0.4; }
			else if (over < 0.0 && hole > 0.0) { relief = 0.35; rough_by = 0.1; }
		} else {
			// FILLER, sanded flush, over ground steel.
			float over = rh - (hole + 0.08);
			bool put = hole <= 0.0 || over < 0.004;
			layer = put ? 9 : 3; own = put ? 0.0 : 1.0; metal = put ? 0.0 : 0.92;
			tint = vec3(0.50, 0.43, 0.30);
			step_h = put ? 0.0007 : 0.0;
		}
	}
	// (A caked engine or gearbox: old oil and dirt until it is washed.)
	if (m4.z > 0.0 && paint != 1) {
		wet = m4.z * smoothstep(0.75 - m4.z * 0.7, 1.0 - m4.z * 0.6, textureGrad(tex_colour, vec3(uv * 2.6, 0.0), ux * 2.6, uy * 2.6).a + 0.25);
	}
#endif

	float t = TILES[layer];
	vec4 col = textureGrad(tex_colour, vec3(uv * t, float(layer)), ux * t, uy * t);
	vec4 rel = close > 0.0 ? textureGrad(tex_relief, vec3(uv * t, float(layer)), ux * t, uy * t) : vec4(0.5, 0.5, layer == 3 ? 0.42 : layer == 0 ? 0.45 : 0.85, 0.5);
	// (A grey's middle, 0.5 in the picture, is 0.214 once light.)
	c = (own > 0.5 ? col.rgb : tint * col.rgb * 4.67) * dim;
	c = mix(c, lay * (0.55 + 1.6 * col.a * 0.6), lay_much);
	if (gloss > 0.5) c = mix(c, tint, 0.8);
	float rough = clamp(rel.b + rough_by, 0.12, 1.0);

#ifdef WORN
	if (wet > 0.0) { c = mix(c, vec3(0.030, 0.022, 0.014) * (0.7 + 0.8 * col.a), wet * 0.9); rough = mix(rough, 0.38 + 0.4 * col.a, wet); metal *= 1.0 - wet; }
	// What has settled on a truck left standing: dust and leaf mould on what lies flat, then moss in cushions.
	if (!worked && b.w > 0.02 && m4.x >= 0.0) {
		float flat_ = smoothstep(0.55, 0.9, n.y) * smoothstep(0.25, 0.7, sky);
		float dust = flat_ * min(1.0, b.w * 3.0) * smoothstep(0.25, 0.8, col.a * 0.5 + rust_noise(at * 5.0 + 9.0) * 0.6);
		c = mix(c, vec3(0.115, 0.095, 0.062), dust * 0.6);
		rough = mix(rough, 0.95, dust);
	}
	if (m4.x > 0.0 && !worked && paint > 0 && paint != 8 && paint != 7 && an.y > 0.45) {
		vec3 mq = at / 0.11;
		float mn = rust_noise(mq) * 0.62 + rust_noise(mq * 3.1 + vec3(4.7, 1.9, 8.3)) * 0.22 + col.a * 0.16;
		float edge = 0.25 + m4.x * 0.175;
		float moss = smoothstep(edge, edge - 0.03, mn) * smoothstep(0.45, 0.8, an.y);
		float thickly = smoothstep(edge - 0.02, edge - 0.18, mn);
		c = mix(c, mix(moss_colour * vec3(0.95, 0.72, 0.6), moss_colour * vec3(0.55, 0.42, 0.5), thickly) * (0.55 + 0.9 * col.a), moss * mix(0.6, 0.95, thickly));
		rough = mix(rough, 1.0, moss);
		metal *= 1.0 - moss;
		step_h += moss * 0.006 * (thickly + 0.5 * col.a);
	}
#endif

	// Its facing: hers, the picture's relief on it, then the steps and edges worked out above.
	vec2 r2 = (rel.rg * 2.0 - 1.0) * relief * close * (own > 0.5 || layer > 3 ? 1.0 : 0.7);
	vec3 m = normalize(n + U * r2.x + V * r2.y);
	vec3 N = normalize(turn_x * m.x + turn_y * m.y + turn_z * m.z);
#ifdef WORN
	if (close > 0.0) {
		vec3 px = dFdx(VERTEX), py = dFdy(VERTEX);
		vec3 r1 = cross(py, N), r3 = cross(N, px);
		float det = dot(px, r1);
		vec3 grad = (dFdx(step_h) * r1 + dFdy(step_h) * r3) * sign(det) / max(abs(det), 1e-9);
		float gl = length(grad);
		N = normalize(N - grad * min(1.0, 1.1 / max(gl, 1e-4)) * close);
	}
#endif
	if (!FRONT_FACING) { N = -N; sky *= 0.55; }
	NORMAL = N;
	ALBEDO = c;
	ROUGHNESS = rough;
	METALLIC = metal;
	SPECULAR = own > 0.5 && metal < 0.1 || layer == 7 ? 0.2 : gloss > 0.5 ? 0.6 : 0.4;
	AO = sky;
	AO_LIGHT_AFFECT = 0.45;
	vec3 back = (INV_VIEW_MATRIX * vec4(reflect(-VIEW, N), 0.0)).xyz;
	RADIANCE = vec4(see(back, rough, indoors) * sky, 1.0);
}
