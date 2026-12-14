// A place's photo layers (shaders/place_ground.gdshader, and the fine patch round the truck,
// shaders/soil.gdshader): the made track from its three track pictures, the hill's cover beside it
// from its three verge pictures, as the web game's ground shader draws them (view/terrainView.ts,
// CONFIG.terrain.trackTex and vergeTex). The parameters are set by scripts/PlaceTerrain.cs.
// Layers 0..2 the track's (main, patches, soft ground), 3..5 the verge's (main, patches, under trees).
uniform sampler2DArray layers : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform float has_layers = 0.0;
uniform float tex_shade = 0.8;

uniform float track_scale = 2.4;
uniform float track_patch = 40.0;
uniform float track_share = 0.5;
uniform float verge_scale = 3.0;
uniform float verge_patch = 37.0;
uniform float verge_share = 1.0;
uniform float verge_amount = 0.85;
uniform float verge_near = 35.0;
uniform float verge_far = 110.0;

// c: the ground's colour; share.x its share of track, share.y of the hill's own cover; trees: tree
// cover (0..1); away: metres from the eye.
vec3 place_layers(vec3 c, vec2 world_xz, float away, vec2 share, float trees) {
	if (has_layers > 0.5) {
		// The verge: near you the hill's cover from its photos, faded into its colour with distance.
		float vergeNear = (1.0 - smoothstep(verge_near, verge_far, away)) * share.y;
		if (vergeNear > 0.004) {
			vec2 huv = world_xz / verge_scale;
			vec3 h0 = texture(layers, vec3(huv, 3.0)).rgb;
			vec3 h1 = texture(layers, vec3(mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8)) * huv * 0.9 + vec2(0.3, 0.2), 4.0)).rgb;
			vec3 h2 = texture(layers, vec3(huv * 0.85 + vec2(0.6, 0.1), 5.0)).rgb;
			float lie = texture(layers, vec3(world_xz / verge_patch, 4.0)).g * 0.6 + texture(layers, vec3(world_xz / (verge_patch * 0.35) + vec2(0.4, 0.1), 3.0)).g * 0.4;
			vec3 cover = mix(h0, h1, verge_share * smoothstep(0.4, 0.55, lie));
			// (Under the trees, the third picture; its square edges broken by the patches' picture.)
			cover = mix(cover, h2, smoothstep(0.25, 0.65, trees * 1.2 + (lie - 0.5) * 0.8));
			c = mix(c, cover * tex_shade, verge_amount * vergeNear);
		}
		// The track: its photos at every distance (their smaller copies far off are their average).
		if (share.x > 0.004) {
			vec2 tuv = world_xz / track_scale;
			vec3 t0 = texture(layers, vec3(tuv, 0.0)).rgb;
			vec3 t1 = texture(layers, vec3(mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8)) * tuv * 0.83 + vec2(0.31, 0.17), 1.0)).rgb;
			float lie = texture(layers, vec3(world_xz / track_patch, 1.0)).g * 0.6 + texture(layers, vec3(world_xz / (track_patch * 0.37) + vec2(0.41, 0.07), 0.0)).g * 0.4;
			vec3 surf = mix(t0, t1, track_share * smoothstep(0.38, 0.52, lie + (t1.g - 0.45) * 0.3));
			c = mix(c, surf * tex_shade, share.x);
		}
	}
	return c;
}

// ---- Pass 1 (docs/MAPS.md): the ground's land class drawn per pixel ----
// The place's land class picture (scripts/PlaceTerrain.cs Land): one texel per point of the web game's
// softness grid, R gravel, G a track's earth, B concrete (each 1 where that point is that surface), A
// softness. Read with the filter's blend and sharpened here, so a track's edge is a clean line at every
// distance instead of the mesh's 5 m blend; near you the edge is broken by the photos' own heights (a
// stone of the track standing proud of the grass) and a ragged wander.
uniform sampler2D land_class : filter_linear, repeat_disable;
uniform vec4 land_at = vec4(0.0, 0.0, 5.0, 5.0); // scene x, z of texel 0's middle; the grid's cell (m) twice
uniform vec2 land_size = vec2(1.0);
uniform vec3 gravel_colour = vec3(0.4);
uniform vec3 earth_colour = vec3(0.3, 0.25, 0.2);
uniform vec3 bog_colour = vec3(0.15, 0.12, 0.1);
uniform vec3 concrete_colour = vec3(0.4);
uniform vec2 mud_soft = vec2(0.14, 0.5);   // a track's earth goes to mud between these softnesses
uniform vec2 hill_soft = vec2(0.56, 0.9);  // the open hill only when this wet
uniform vec2 rock_slope = vec2(0.2, 0.4);  // 1 - up's height: bare rock between these
uniform float edge_rag = 0.6;      // m the edge wanders
uniform float edge_rag_size = 9.0; // m between its wanders
uniform float edge_height = 0.6;   // m of edge the photos' heights may move it
uniform float bump = 1.0;          // the photos' relief, 0 for none
uniform float bump_far = 40.0;     // m: relief fades out by here
uniform float rock_detail = 1.0;   // the rock picture on steep ground, 0 for none
uniform float rock_far = 200.0;
uniform float rock_scale = 4.0;    // m the rock picture covers

// (Its middle a little under half: a track one cell wide running slantwise blends to half at each step, and must not break there.)
float ph_sharp(float share, float aa) { return smoothstep(0.4 - aa, 0.4 + aa, share); }

// The height (alpha) of layer `l` at uv, and its slope per uv unit, by two more reads.
vec3 ph_relief(vec2 uv, float l) {
	float e = 1.0 / 256.0;
	float h = texture(layers, vec3(uv, l)).a;
	return vec3(h, (texture(layers, vec3(uv + vec2(e, 0.0), l)).a - h) / e, (texture(layers, vec3(uv + vec2(0.0, e), l)).a - h) / e);
}

// c: the hill's colour from the mesh (no made ground in it); wn: the world up of the mesh; trees: tree
// cover. Returns the colour; `n_out` the world normal with the photos' relief.
vec3 place_land(vec3 c, vec3 wp, float away, vec3 wn, float trees, out vec3 n_out) {
	vec2 world_xz = wp.xz;
	n_out = wn;
	vec2 luv = ((world_xz - land_at.xy) / land_at.z + 0.5) / land_size;
	vec4 L = texture(land_class, luv);
	float soft = L.a;
	float rock = smoothstep(rock_slope.x, rock_slope.y, 1.0 - wn.y);
	float near = 1.0 - smoothstep(bump_far * 0.6, bump_far, away);
	// How sharp the edge is drawn: about a pixel wide, never sharper than the filter allows.
	float aa = clamp(fwidth(L.r + L.g + L.b) * 0.75, 0.01, 0.5);
	// The ragged edge, in share units (the grid's blend crosses 0..1 in about one cell).
	float rag = 0.0;
	if (has_layers > 0.5 && away < verge_near * 2.5) {
		float w = texture(layers, vec3(world_xz / edge_rag_size, 4.0)).g + texture(layers, vec3(world_xz / (edge_rag_size * 0.31) + vec2(0.37, 0.11), 1.0)).g * 0.5;
		rag = (w / 1.5 - 0.5) * 2.0 * edge_rag / land_at.z * (1.0 - smoothstep(verge_near, verge_near * 2.5, away));
	}
	// The photos (when near enough to matter); their heights decide the edge where track meets grass.
	vec2 tuv = world_xz / track_scale, huv = world_xz / verge_scale;
	vec3 tr = vec3(0.5, 0.0, 0.0), vr = vec3(0.5, 0.0, 0.0);
	vec4 t0 = vec4(0.0), h0 = vec4(0.0);
	bool photo = has_layers > 0.5;
	if (photo) {
		t0 = texture(layers, vec3(tuv, 0.0));
		if (away < verge_far) h0 = texture(layers, vec3(huv, 3.0));
		tr.x = t0.a; vr.x = h0.a;
	}
	float hb = photo && away < verge_far ? (tr.x - vr.x) * edge_height / land_at.z * (1.0 - smoothstep(verge_near, verge_far, away)) : 0.0;
	// (Never more than a third of a cell either way, so a track one cell wide is never cut through.)
	float wobble = clamp(rag + hb, -0.33, 0.33);
	float gravel = ph_sharp(L.r + wobble, aa);
	float earth = ph_sharp(L.g + wobble, aa);
	float concrete = ph_sharp(L.b + rag * 0.3, aa);
	float way = max(gravel, earth) * (1.0 - rock);
	float wet_earth = smoothstep(mud_soft.x, mud_soft.y, soft) * earth;
	// The made ground's own colours (what the photos average to, far off).
	vec3 made = mix(mix(earth_colour, bog_colour, smoothstep(mud_soft.x, mud_soft.y, soft)), gravel_colour, gravel / max(gravel + earth * (1.0 - gravel), 1e-3));
	c = mix(c, made, way);
	c = mix(c, concrete_colour, concrete * (1.0 - way));
	if (photo) {
		// The verge: near you the hill's cover from its photos, faded into its colour with distance.
		float hill = (1.0 - max(way, concrete)) * (1.0 - rock) * (1.0 - smoothstep(hill_soft.x, hill_soft.y, soft) * 0.8);
		float vergeNear = (1.0 - smoothstep(verge_near, verge_far, away)) * hill;
		if (vergeNear > 0.004) {
			vec3 h1 = texture(layers, vec3(mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8)) * huv * 0.9 + vec2(0.3, 0.2), 4.0)).rgb;
			vec3 h2 = texture(layers, vec3(huv * 0.85 + vec2(0.6, 0.1), 5.0)).rgb;
			float lie = texture(layers, vec3(world_xz / verge_patch, 4.0)).g * 0.6 + texture(layers, vec3(world_xz / (verge_patch * 0.35) + vec2(0.4, 0.1), 3.0)).g * 0.4;
			vec3 cover = mix(h0.rgb, h1, verge_share * smoothstep(0.4, 0.55, lie));
			cover = mix(cover, h2, smoothstep(0.25, 0.65, trees * 1.2 + (lie - 0.5) * 0.8));
			c = mix(c, cover * tex_shade, verge_amount * vergeNear);
		}
		if (way > 0.004) {
			vec3 t1 = texture(layers, vec3(mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8)) * tuv * 0.83 + vec2(0.31, 0.17), 1.0)).rgb;
			float lie = texture(layers, vec3(world_xz / track_patch, 1.0)).g * 0.6 + texture(layers, vec3(world_xz / (track_patch * 0.37) + vec2(0.41, 0.07), 0.0)).g * 0.4;
			vec3 surf = mix(t0.rgb, t1, track_share * smoothstep(0.38, 0.52, lie + (t1.g - 0.45) * 0.3));
			// A wet track's earth: the soft ground's picture.
			if (wet_earth > 0.004) surf = mix(surf, texture(layers, vec3(tuv * 0.9 + vec2(0.13, 0.42), 2.0)).rgb, wet_earth);
			c = mix(c, surf * tex_shade, way);
		}
		// Relief near you: the track's or the hill's photo heights tilt the ground's normal.
		if (bump > 0.0 && near > 0.0) {
			vec3 g = vec3(0.0);
			if (way > 0.02) g += ph_relief(tuv, 0.0) * way / track_scale * 0.06;
			if (way < 0.98 && away < verge_far) g += ph_relief(huv, 3.0) * (1.0 - way) / verge_scale * 0.04;
			n_out = normalize(wn - vec3(g.y, 0.0, g.z) * bump * near);
		}
	}
	// Bare rock on steep ground: the rock picture, read from the side it faces (three ways, blended).
	if (rock_detail > 0.0 && rock > 0.004 && away < rock_far) {
		vec3 a = abs(wn); a = a * a * a; a /= (a.x + a.y + a.z);
		float d = texture(layers, vec3(wp.xz / rock_scale, 6.0)).r * a.y
			+ texture(layers, vec3(wp.zy / rock_scale + 0.31, 6.0)).r * a.x
			+ texture(layers, vec3(wp.xy / rock_scale + 0.63, 6.0)).r * a.z;
		c *= mix(1.0, d * 2.0, rock * rock_detail * (1.0 - smoothstep(rock_far * 0.6, rock_far, away)));
	}
	return c;
}

// ---- Pass 2 (docs/MAPS.md): baked light ----
// The place's sky light (tools/bake/light.py, with the trees' shade laid in by scripts/PlaceTerrain.cs
// Light): 1 open to the whole sky, less in hollows, gullies, under steep slopes and under trees. It
// darkens the ground's colour (so the sun's light as well as the sky's), by `light_amount`.
uniform sampler2D light_map : filter_linear_mipmap, repeat_disable;
uniform float has_light = 0.0;
uniform vec4 light_at = vec4(0.0, 0.0, 5.0, 5.0); // scene x, z of texel 0's middle; the grid's cell twice
uniform vec2 light_size = vec2(1.0);
uniform float light_amount = 1.0;
uniform float light_open = 0.92;   // sky light counted as fully open (most open ground reads unshaded)

float place_light(vec2 world_xz) {
	if (has_light < 0.5) return 1.0;
	vec2 uv = ((world_xz - light_at.xy) / light_at.z + 0.5) / light_size;
	float v = texture(light_map, uv).r;
	return mix(1.0, clamp(v / light_open, 0.0, 1.0), light_amount);
}
