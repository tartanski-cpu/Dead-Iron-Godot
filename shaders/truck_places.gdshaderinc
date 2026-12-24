// A truck's SKIN (scripts/TruckSkin.cs, docs/RESTORE.md): every piece of her in one mesh, in her design frame, shut
// and at rest. UV is (the place of the parts register a point is of, the hinge it turns on).
const int PLACES = 72;
/// By place: x gone (its points drawn in to nothing); y rusted through under this, z thick scale under this, w the paint gone under this (the rust field; -1 none).
uniform vec4 place_a[72];
/// By hinge, three rows of a matrix each (her design frame, shut to as it stands); hinge 0 does not move.
uniform vec4 hinge[24];

vec3 hinged(vec3 p, float w, int h) {
	if (h == 0) return p;
	vec4 q = vec4(p, w);
	return vec3(dot(hinge[h * 3], q), dot(hinge[h * 3 + 1], q), dot(hinge[h * 3 + 2], q));
}
