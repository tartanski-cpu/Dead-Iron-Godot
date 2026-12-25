// A tyre's foot (the web game's pixelPaint.ts TYRE_FLAT_GLSL, line for line): `v` a point about the wheel's middle.
instance uniform float tyre_flat = 0.0;
instance uniform float tyre_load = 0.0;
instance uniform float tyre_spin = 0.0;
uniform float tyre_r = 0.61;
uniform float tyre_rim = 0.3;

vec3 squashed(vec3 v) {
	if (tyre_flat + tyre_load > 0.0001) {
		float tc = cos(tyre_spin), ts = sin(tyre_spin);
		vec3 th = vec3(v.x, tc * v.y - ts * v.z, ts * v.y + tc * v.z);
		float tr = length(th.yz);
		if (tr > tyre_rim && th.y < 0.0) {
			float tcos = -th.y / tr;
			float tro = tyre_r + tyre_load * tcos;
			float tr0 = tyre_rim + (tr - tyre_rim) * (tro - tyre_rim) / (tyre_r - tyre_rim);
			float tdepth = tyre_r - tyre_flat;
			float reach = max(tyre_rim, min(tro, tdepth / max(tcos, 0.001)));
			float tk = (reach - tyre_rim) / (tro - tyre_rim);
			float tnew = tyre_rim + (tr0 - tyre_rim) * tk;
			th.yz *= tnew / tr;
			float tlost = max(0.0, tr0 - tnew) / (tyre_r - tyre_rim);
			th.x *= 1.0 + 0.5 * tlost * min(1.0, (tr - tyre_rim) / (0.5 * (tyre_r - tyre_rim)));
		}
		v = vec3(th.x, tc * th.y + ts * th.z, -ts * th.y + tc * th.z);
	}
	return v;
}
