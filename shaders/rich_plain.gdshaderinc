// The trucks' scanned pictures (shaders/truck_rich.gdshaderinc) for what is not in a truck's skin: a plain tyre, a
// wreck's cab fittings. Laid on from the side the piece faces most, in its own frame.
uniform sampler2DArray tex_colour : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray tex_relief : filter_linear_mipmap, repeat_enable, hint_default_black;

vec4 laid(vec3 p, vec3 n, float tiles, float layer, vec3 px, vec3 py) {
	vec3 an = abs(n);
	int ax = an.x > an.y && an.x > an.z ? 0 : an.y > an.z ? 1 : 2;
	vec2 uv = ax == 0 ? p.zy : ax == 1 ? p.zx : p.xy;
	vec2 ux = ax == 0 ? px.zy : ax == 1 ? px.zx : px.xy, uy = ax == 0 ? py.zy : ax == 1 ? py.zx : py.xy;
	return textureGrad(tex_colour, vec3(uv * tiles, layer), ux * tiles, uy * tiles);
}
