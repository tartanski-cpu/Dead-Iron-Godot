extends SceneTree
## Draws Flowduro's clear midday sky (its scripts/world_sky.gd) once into a picture for
## data/look.json: one picture read a pixel in the headset, where drawing the clouds live took three
## and a good deal of sums. The sun is where Main.Sky's is.
##   godot --headless --path . -s tools/trees/sky.gd
## World axes: the picture's left edge looks along -Z and it runs round by +X.

const W := 2048
const H := 1024
const OUT := "res://data/textures/sky_clear.jpg"


func _initialize() -> void:
	var look: Dictionary = JSON.parse_string(FileAccess.get_file_as_string("res://data/look.json"))
	var lin := func(k: String) -> Color:
		var a: Array = look[k]
		return Color(a[0], a[1], a[2]).srgb_to_linear()
	var top: Color = lin.call("skyTop")
	var hor: Color = lin.call("skyHorizon")
	var sun_col: Color = lin.call("sun")
	var lit: Color = lin.call("cloudLit")
	var dark: Color = lin.call("cloudDark")
	var cover: float = look.cloudCover
	var a: Array = look.sunTurn
	var sun: Vector3 = Basis.from_euler(Vector3(deg_to_rad(a[0]), deg_to_rad(a[1]), 0.0)).z
	var noise := FastNoiseLite.new()
	noise.noise_type = FastNoiseLite.TYPE_SIMPLEX_SMOOTH
	noise.frequency = 0.012
	noise.fractal_octaves = 5
	var tex := noise.get_seamless_image(512, 512)
	tex.convert(Image.FORMAT_L8)
	var px := tex.get_data()
	var read := func(u: float, v: float) -> float:
		var x := u * 512.0 - 0.5
		var y := v * 512.0 - 0.5
		var i := floori(x)
		var j := floori(y)
		var fx := x - i
		var fy := y - j
		i &= 511
		j &= 511
		var i1 := (i + 1) & 511
		var j1 := (j + 1) & 511
		return lerpf(lerpf(px[j * 512 + i], px[j * 512 + i1], fx), lerpf(px[j1 * 512 + i], px[j1 * 512 + i1], fx), fy) / 255.0
	var img := Image.create_empty(W, H, false, Image.FORMAT_RGB8)
	var lo := lerpf(0.72, 0.22, cover)
	for y in H:
		var th := (y + 0.5) / H * PI
		var dy := cos(th)
		var h := clampf(dy, 0.0, 1.0)
		var base := hor.lerp(top, pow(h, 0.42))
		for x in W:
			var ph := (x + 0.5) / W * TAU
			var d := Vector3(sin(ph) * sin(th), dy, -cos(ph) * sin(th))
			var s := maxf(d.dot(sun), 0.0)
			var col := base + sun_col * ((pow(s, 6.0) * 0.22 + pow(s, 60.0) * 0.5) * (1.0 - h * 0.7))
			col += sun_col * (smoothstep(0.9995, 0.9998, s) * 14.0)
			if dy > 0.0:
				var uv := Vector2(d.x, d.z) / (dy + 0.14)
				var n: float = read.call(uv.x * 0.045, uv.y * 0.045) * 0.58 + read.call(uv.x * 0.12, uv.y * 0.12) * 0.3 + read.call(uv.x * 0.37, uv.y * 0.37) * 0.12
				var k := smoothstep(lo, lo + 0.22, n) * smoothstep(0.0, 0.1, dy)
				if k > 0.0:
					var thick := smoothstep(lo, lo + 0.45, n)
					var cc := lit.lerp(dark, thick * 0.85) + sun_col * (pow(s, 10.0) * 0.5 * (1.0 - thick))
					cc = hor.lerp(cc, smoothstep(0.0, 0.28, dy))
					col = col.lerp(cc, k)
			else:
				col = col.lerp(hor * 0.55, smoothstep(0.0, -0.1, dy))
			img.set_pixel(x, y, Color(minf(col.r, 1.0), minf(col.g, 1.0), minf(col.b, 1.0)).linear_to_srgb())
	img.save_jpg(OUT, 0.93)
	print("saved ", OUT)
	quit()
