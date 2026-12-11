// How the water is lit: the web game's view/waterShade.ts (its PC water), the one rule shared by
// the rivers', lakes' and pools' surface (water.gdshader) and a truck's bow wave (bow_wave.gdshader),
// so where the wave runs out into the water the two match. Drawn unshaded: the light is worked out here.
//   - the water's own colour lit as the solid world is (the sun on its slope, the sky's glow);
//   - the sky reflected, much more at a glancing look than straight down (Fresnel), its haze low
//     and its overhead colour higher, by which way the reflected ray goes;
//   - the sun's glint off each ripple; foam white, lit by the sun and the sky and not glinting.
uniform vec3 sun_dir;
uniform vec3 sun_light : source_color;
uniform vec3 sky_light : source_color;
uniform vec3 ground_light : source_color;
uniform vec3 horizon : source_color;
uniform vec3 zenith : source_color;
uniform float reflect_most = 0.75;
uniform float glint = 0.6;
uniform float shine = 60.0;

vec3 water_shade(vec3 base, vec3 n, vec3 V, float foam) {
	float ndl = max(dot(n, sun_dir), 0.0);
	vec3 ambient = mix(ground_light, sky_light, 0.5 + 0.5 * n.y);
	vec3 body = base * (sun_light * ndl + ambient);
	float ndv = clamp(dot(n, V), 0.0, 1.0);
	float fres = reflect_most * (0.02 + 0.98 * pow(1.0 - ndv, 5.0));
	vec3 R = reflect(-V, n);
	// (The reflected sky: its haze low, its own colour higher; never from below the horizon.)
	vec3 sky = mix(horizon, zenith, smoothstep(0.0, 0.55, R.y));
	vec3 col = mix(body, sky, fres);
	// The sun's glint: sharp, off the ripples' slopes.
	float g = pow(max(dot(R, sun_dir), 0.0), shine) * glint;
	col += sun_light * g * (1.0 - foam) * 3.0;
	vec3 white = vec3(0.92, 0.95, 0.97) * (sun_light * (0.35 + 0.65 * ndl) + ambient * 1.25);
	return mix(col, white, foam);
}

// How much of the water at p (in the foam picture's squares) is white, for `amount` of foam
// (0 none .. 1 solid): the bubbles' walls on clumps, so a little foam is lace in patches and
// streaks and a lot is a white mass.
float foam_cover(sampler2D t, vec2 p, float amount) {
	float lace = texture(t, p).b;
	float clump = texture(t, p * 0.29 + 0.17).a;
	float n = lace * 0.2 + clump * 0.9;
	float th = 1.25 - amount * 1.5;
	return smoothstep(th, th + 0.25, n);
}
