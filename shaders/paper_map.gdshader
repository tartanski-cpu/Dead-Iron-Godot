// THE PAPER MAP's sheet (scripts/MapHands.cs): the web game's printed sheet (data/places/<id>/map.jpg,
// drawn by its own src/view/paperMap.ts) and its red "you are here" arrow ringed in white, drawn here
// in the same pass, so the sheet in hand is one draw call. Its back is the board's brown.
shader_type spatial;
render_mode unshaded, cull_disabled;   // (MapHands adds depth_test_disabled for the desktop's, held before the eyes)

uniform sampler2D sheet : source_color, filter_linear_mipmap_anisotropic;
/// Where you are on the sheet (uv: across, down) and which way you face (rad, 0 up the sheet, turning left).
uniform vec2 mark_at = vec2(0.5);
uniform float heading = 0.0;
/// The arrow's size (uv) and whether it is shown (off the sheet: not).
uniform float mark_size = 0.013;
uniform float mark_on = 1.0;
/// The part of the sheet shown (a map table zoomed in): its top left corner (uv) and its span (uv).
uniform vec3 view_rect = vec3(0.0, 0.0, 1.0);
/// The radio's tips pencilled over the part shown (scripts/MapMarks.cs), its colours already times their cover.
uniform sampler2D marks : filter_linear, hint_default_transparent;
uniform float marks_on = 0.0;
// (A side of the edge a -> b a point p is on: the sign of the cross product.)
float side(vec2 p, vec2 a, vec2 b) { return (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x); }
bool tri(vec2 p, vec2 a, vec2 b, vec2 c) {
	float d1 = side(p, a, b), d2 = side(p, b, c), d3 = side(p, c, a);
	bool neg = d1 < 0.0 || d2 < 0.0 || d3 < 0.0, pos = d1 > 0.0 || d2 > 0.0 || d3 > 0.0;
	return !(neg && pos);
}
// The web's arrowhead: tip up, two barbs and a notch (paperMap.ts mapSheet), in its own frame (y up).
bool arrow(vec2 p) {
	vec2 tip = vec2(0.0, 1.0), l = vec2(-0.62, -0.75), n = vec2(0.0, -0.35), r = vec2(0.62, -0.75);
	return tri(p, tip, l, n) || tri(p, tip, n, r);
}

void fragment() {
	if (!FRONT_FACING) {
		ALBEDO = vec3(0.353, 0.29, 0.212);
	} else {
		vec2 suv = view_rect.xy + UV * view_rect.z;
		vec3 c = texture(sheet, suv).rgb;
		if (marks_on > 0.5) {
			vec4 m = texture(marks, UV);
			vec3 ink = m.a > 0.004 ? m.rgb / m.a : vec3(0.0);
			c = mix(c, pow(ink, vec3(2.2)), m.a);
		}
		if (mark_on > 0.5) {
			// (The sheet's v runs down; the arrow's frame is y up, turned by the heading.)
			// (The arrow keeps its size to the eye however far the sheet is zoomed.)
			vec2 d = (suv - mark_at) / (mark_size * view_rect.z);
			d.y = -d.y;
			float cs = cos(-heading), sn = sin(-heading);
			vec2 p = vec2(cs * d.x - sn * d.y, sn * d.x + cs * d.y);
			if (arrow(p)) c = vec3(0.816, 0.149, 0.11);
			else if (arrow(p / vec2(1.45, 1.35))) c = vec3(1.0);
		}
		ALBEDO = c;
	}
}
