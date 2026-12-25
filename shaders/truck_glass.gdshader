// The glass of a truck's skin: clear, or a wreck's grimed over (scripts/TruckSkin.cs).
shader_type spatial;
render_mode cull_disabled, depth_draw_never;
#include "res://shaders/truck_places.gdshaderinc"
/// Its colour and how much is seen of it (a wreck's grime is as good as solid from outside).
uniform vec4 glass = vec4(0.36, 0.42, 0.42, 0.22);
uniform float glass_rough = 0.1;

void vertex() {
	int p = int(UV.x + 0.5), h = int(UV.y + 0.5);
	VERTEX = place_a[p].x > 0.5 ? vec3(0.0, -1000.0, 0.0) : hinged(VERTEX, 1.0, h);
	NORMAL = hinged(NORMAL, 0.0, h);
}

void fragment() {
	ALBEDO = glass.rgb;
	ALPHA = glass.a;
	ROUGHNESS = glass_rough;
}
