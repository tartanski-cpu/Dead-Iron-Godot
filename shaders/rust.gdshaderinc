// WHERE RUST STARTS, drawn (sim/RustField.cs, line for line: change both together, or the holes seen and the
// holes the tools find part company). The numbers are data/sim/config.json's `restore.field` and `restore.prone`.
uniform vec4 field_n = vec4(0.62, 3.2, 11.0, 0.03);      // coarse share, coarse scale, fine scale, ragged
uniform vec4 prone_a = vec4(0.3, 0.42, 0.07, 0.75);      // strength, mean, edge, edge weight
uniform vec4 prone_b = vec4(0.16, 1.0, 0.45, 1.3);       // bottom, bottom weight, low from, low to
uniform float prone_low = 0.35;

float rust_hash(ivec3 q) {
	uint h = (uint(q.x + 4096) * 0x8da6b343u) ^ (uint(q.y + 4096) * 0xd8163841u) ^ (uint(q.z + 4096) * 0xcb1ab31fu);
	h = (h ^ (h >> 13u)) * 0x2c1b3c6du;
	h ^= h >> 16u;
	return float(h) / 4294967296.0;
}
#ifdef RICH
/// The same noise looked up, not worked out (scripts/SkinLook.cs): its points in one small 3D picture, read half way between them by the card itself.
uniform sampler3D rust_grid : filter_linear, repeat_enable, hint_default_black;
float rust_noise(vec3 p) {
	vec3 i = floor(p), f = p - i;
	return textureLod(rust_grid, (i + f * f * (3.0 - 2.0 * f) + 0.5) / vec3(48.0, 48.0, 128.0), 0.0).r;
}
#else
float rust_noise(vec3 p) {
	ivec3 i = ivec3(floor(p));
	vec3 f = fract(p);
	f = f * f * (3.0 - 2.0 * f);
	float a = mix(mix(rust_hash(i), rust_hash(i + ivec3(1, 0, 0)), f.x), mix(rust_hash(i + ivec3(0, 1, 0)), rust_hash(i + ivec3(1, 1, 0)), f.x), f.y);
	float b = mix(mix(rust_hash(i + ivec3(0, 0, 1)), rust_hash(i + ivec3(1, 0, 1)), f.x), mix(rust_hash(i + ivec3(0, 1, 1)), rust_hash(i + ivec3(1, 1, 1)), f.x), f.y);
	return mix(a, b, f.z);
}
#endif
float rust_prone(vec4 b, float y) {
	float p = (1.0 - smoothstep(prone_b.z, prone_b.w, y)) * prone_low;
	if (b.x + b.y > 0.0001) {
		bool lying = b.z > 50.0;
		float lo = lying ? b.z - 100.0 : b.z;
		float e = min(min(b.x, b.y), min(lo, b.w));
		float edge = (1.0 - smoothstep(0.0, prone_a.z, e)) * prone_a.w;
		float bottom = lying ? 0.0 : (1.0 - smoothstep(0.0, prone_b.x, b.x)) * prone_b.y;
		p += max(edge, bottom);
	}
	return min(1.0, p);
}
/// The field without its last raggedness (the rich look's comes from a picture instead).
float rust_smooth(vec3 d, vec4 box) {
	float f = field_n.x * rust_noise(d * field_n.y) + (1.0 - field_n.x) * rust_noise(d * field_n.z + vec3(17.3, 5.1, 11.7));
	return f + prone_a.x * (prone_a.y - rust_prone(box, d.y));
}
float rust_field(vec3 d, vec4 box) {
	float f = field_n.x * rust_noise(d * field_n.y) + (1.0 - field_n.x) * rust_noise(d * field_n.z + vec3(17.3, 5.1, 11.7));
	return f + prone_a.x * (prone_a.y - rust_prone(box, d.y)) + (rust_hash(ivec3(floor(d * 85.0))) - 0.5) * field_n.w;
}
