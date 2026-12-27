extends SceneTree
## Trees from Flowduro (David's other game: its tools/trees grows them from CC0 scans, Poly Haven and
## ambientCG) put into this game's files. Run it with Flowduro cloned beside this repository:
##
##   godot --headless --path . -s tools/trees/pack.gd -- --from=../flowduro/maps/_trees --kinds=spruce,scots,birch
##
## For each kind, in data/places/_trees/ (named .gzdata: Android's packaging unpacks anything named .gz):
##   <kind>.mesh.gzdata    the shapes, as Flowduro's
##   <kind>.pc.gzdata      the pictures in the PC's compression, as Flowduro's
##   <kind>.quest.gzdata   the pictures in the headset's (ASTC 4x4): leaf sheet and bark at half size, the
##                         cards at full size, no relief pictures (the headset's shader reads none)
## Sizes and order are fixed: scripts/TreeField.cs reads them the same way.

const PC := {
	"leaf": [Vector2i(1024, 1024), Image.FORMAT_DXT5],
	"bark": [Vector2i(512, 512), Image.FORMAT_DXT1],
	"bark_n": [Vector2i(512, 512), Image.FORMAT_DXT1],
	"card": [Vector2i(1024, 768), Image.FORMAT_DXT5],
	"card_n": [Vector2i(1024, 768), Image.FORMAT_DXT1],
}
const QUEST := {"leaf": Vector2i(512, 512), "bark": Vector2i(256, 256), "card": Vector2i(1024, 768)}
const OUT := "res://data/places/_trees/"


func _initialize() -> void:
	var from := "../flowduro/maps/_trees"
	var kinds := "spruce,scots,birch"
	for a in OS.get_cmdline_user_args():
		if a.begins_with("--from="):
			from = a.substr(7)
		elif a.begins_with("--kinds="):
			kinds = a.substr(8)
	DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(OUT))
	for k in kinds.split(","):
		_pack(from, k)
	quit()


func _pack(from: String, kind: String) -> void:
	var mesh := FileAccess.get_file_as_bytes("%s/%s.mesh.gz" % [from, kind])
	var tex := FileAccess.get_file_as_bytes("%s/%s.tex.gz" % [from, kind])
	_store(kind + ".mesh.gzdata", mesh)
	_store(kind + ".pc.gzdata", tex)
	var blob := tex.decompress_dynamic(-1, FileAccess.COMPRESSION_GZIP)
	var out := PackedByteArray()
	var at := 0
	var names := ["leaf", "bark", "bark_n"]
	while at < blob.size():
		var name: String = names.pop_front() if not names.is_empty() else ""
		if name == "":
			names = ["card", "card_n"]
			continue
		var size: Vector2i = PC[name][0]
		var fmt: int = PC[name][1]
		var n := Image.create_empty(size.x, size.y, true, fmt).get_data().size()
		if QUEST.has(name):
			var img := Image.create_from_data(size.x, size.y, true, fmt, blob.slice(at, at + n))
			img.decompress()
			img.convert(Image.FORMAT_RGBA8)
			img.clear_mipmaps()
			var want: Vector2i = QUEST[name]
			if want != size:
				img.resize(want.x, want.y, Image.INTERPOLATE_BILINEAR)
			img.generate_mipmaps()
			var err := img.compress(Image.COMPRESS_ASTC, Image.COMPRESS_SOURCE_GENERIC, Image.ASTC_FORMAT_4x4)
			assert(err == OK and img.get_format() == Image.FORMAT_ASTC_4x4)
			out.append_array(img.get_data())
		at += n
	_store(kind + ".quest.gzdata", out.compress(FileAccess.COMPRESSION_GZIP))
	print("%s: headset pictures %.1f MB on the graphics chip" % [kind, out.size() / 1048576.0])


func _store(name: String, b: PackedByteArray) -> void:
	var f := FileAccess.open(OUT + name, FileAccess.WRITE)
	f.store_buffer(b)
	f.close()
