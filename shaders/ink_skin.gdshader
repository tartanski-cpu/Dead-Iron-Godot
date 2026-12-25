// The cel look's outline round a truck's skin (scripts/Cel.cs InkSkin): shaders/ink.gdshader, but its points swing on
// her hinges and draw in with the parts that are off her, as shaders/truck.gdshaderinc does. UV: (place, hinge).
shader_type spatial;
render_mode unshaded, cull_front, shadows_disabled, specular_disabled;
#include "res://shaders/truck_places.gdshaderinc"

uniform float width = 0.0042;
uniform float min_width = 0.0015;
uniform float max_width = 0.8;
uniform vec4 ink : source_color = vec4(0.082, 0.078, 0.059, 1.0);

void vertex() {
	int place = int(UV.x + 0.5);
	int h = int(UV.y + 0.5);
	if (place_a[place].x > 0.5) {
		VERTEX = vec3(0.0, -1000.0, 0.0);
	} else {
		VERTEX = hinged(VERTEX, 1.0, h);
		NORMAL = hinged(NORMAL, 0.0, h);
		float d = -(MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).z;
		VERTEX += NORMAL * clamp(width * d, min_width, max_width);
	}
}

void fragment() {
	ALBEDO = ink.rgb;
}
