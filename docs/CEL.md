# The cheap cel look (port goal 6)

The web game's `?style=celq` trial (change set 469), which David declined for the web game's Quest
build (WebXR draws each eye apart, so outlines cost twice); here the Quest draws both eyes in one
call (multiview), so it is offered again. Off unless chosen: Settings, Picture, **Cel look**
(`celLook` in `data/stage1.json`; `--cel` / `--nocel` for one start). Taken when a map starts.

`scripts/Cel.cs`, `shaders/ink.gdshader`:

- **Bands.** Every lit material takes the sun in two flat tones with a narrow soft edge (`celEdge`):
  Godot's own materials by their toon diffuse (`DiffuseMode.Toon`; its edge is the roughness, so
  roughness is set to `celEdge`, and specular and sky shine are off), our own shaders (ground, soil,
  grass, tufts, tyres) by a `light()` function added to a copy of the shader. Paint, rust, mud and the
  photo ground are in the materials' colours and pictures, so they stay. No draw call or triangle more.
  Applied as each mesh enters the scene (`SceneTree.NodeAdded`), so anything built later gets it too.
- **Ink.** An outline only round her body (every truck, within `celInkRange` m, 60) and the barn: an
  "ink twin", a copy of the mesh with each point's normal averaged over every point at that place,
  pushed out (`celInkWidth` m per m away, the web game's 0.0042, within `celInkMin`/`celInkMax`) and drawn
  back faces only in `celInk`. Glass is left out of the twin. One draw call more per twin in view
  (both eyes in it) and the twin's triangles.

Measured on a desktop here (Mesa's software OpenGL: Godot's Vulkan path hangs on this machine's
software GPU, so these are the Compatibility renderer's counts; the Quest's own readout is the measure):

| View (Saddell) | off | on |
|---|---|---|
| Beside her on the trail, one truck | 201 calls, 811k tris | 202 calls, 843k tris |
| Beside her, two trucks in view | 214 calls, 917k tris | 216 calls, 994k tris |
| The trail's start, eight trucks along the trail | 305 calls, 1,247k tris | 308 calls, 1,334k tris (+325k before the 60 m range) |
| In the barn, lights on | 105 calls, 703k tris | 106 calls, 716k tris |

So: about one draw call per truck near you plus one for the barn, and about 32,000 triangles per Ranger
outlined. Quest frame time not yet measured.
