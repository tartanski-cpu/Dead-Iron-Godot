// The grown trees' shared lines (scripts/TreeField.cs, docs/TREES.md; from Flowduro's tree_field.gd).
// QUEST: the headset's cheap form. The light is worked out at each corner instead of each pixel, one
// picture read a pixel on a tree and two on a card, no relief pictures, no shadows.
uniform vec3 eye = vec3(0.0);
uniform float near_m = 38.0;
uniform float mid_m = 115.0;
uniform float far_m = 2500.0;
uniform float shadow_m = 60.0;
uniform int species_of[48];     // by variant
uniform vec4 dims[48];          // by variant: a card's half width, the height of its middle
uniform vec3 sun_dir = vec3(0.0, 1.0, 0.0);
uniform vec3 sun_light = vec3(1.0);      // QUEST only: the scene's own sun and sky light, linear
uniform vec3 sky_light = vec3(0.4);

// The change-over round distance `at`: first the further version dissolves in on top of the nearer
// one, then the nearer one dissolves out, so there is never a hole in the tree.
float leaving(float d, float at) { return clamp((at - d) / (at * 0.07) + 1.0, 0.0, 1.0); }
float arriving(float d, float at) { return clamp((d - at) / (at * 0.07) + 1.0, 0.0, 1.0); }

float turn(vec2 p) { return fract(52.9829189 * fract(dot(floor(p), vec2(0.06711056, 0.00583715)))); }

// How many times smaller than the picture it is being drawn (its mipmap), from the uv's own rate.
float lod_of(vec2 texels) {
	vec2 a = dFdx(texels), b = dFdy(texels);
	return max(0.0, 0.5 * log2(max(dot(a, a), dot(b, b))));
}

// (Brighter than the scans: leaves pass and scatter light the sun and sky here don't account for.)
vec3 foliage(vec3 c, float autumn) {
	c *= vec3(1.75, 1.6, 1.5);
	float l = dot(c, vec3(0.3, 0.6, 0.1));
	return mix(c, l * vec3(1.75, 1.0, 0.16), autumn);
}

// The light on a face `n` whose far side lets `through` of the sun by (what BACKLIGHT does on the PC).
vec3 lit(vec3 n, float through) {
	float c = clamp(dot(n, sun_dir), 0.0, 1.0);
	return sky_light + sun_light * (c + through * (1.0 - c));
}
