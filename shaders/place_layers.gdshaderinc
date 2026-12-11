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
