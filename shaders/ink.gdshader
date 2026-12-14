// The cel look's outline (scripts/Cel.cs): an "ink twin" of a mesh, its points pushed out along their
// averaged normals and only its back faces drawn, so a dark rim shows round her silhouette and creases.
// Pushed by a width that grows with distance (a near constant thickness on the screen), within limits in metres.
// Multiview: one draw call for both eyes; each eye's distance is its own.
shader_type spatial;
render_mode unshaded, cull_front, shadows_disabled, specular_disabled;

uniform float width = 0.0042;     // metres of push per metre away
uniform float min_width = 0.0015; // never thinner than this (m)
uniform float max_width = 0.8;    // never thicker than this (m)
uniform vec4 ink : source_color = vec4(0.082, 0.078, 0.059, 1.0);

void vertex() {
	float d = -(MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).z;
	VERTEX += NORMAL * clamp(width * d, min_width, max_width);
}

void fragment() {
	ALBEDO = ink.rgb;
}
