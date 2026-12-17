# The real maps: detail passes

The 11 start-menu maps are the web game's places exported by `tools/export/place.test.ts` into
`data/places/<id>/` (grids as `*.gzdata`: never name an exported asset `*.gz`, Android's packaging
unpacks those). The plan for drawing them better than the web game, pass by pass, is the doc
"Godot maps: detail passes for Quest and PC" (David chose: realistic look, passes 1 and 2 first,
pictures kept in the repo).

## Detail levels (`data/detail.json`, `scripts/Detail.cs`)

`quest` on the headset's own Android build, `pc` elsewhere, `ultra` only by choice (`--detail=ultra`,
or a menu setting `detail`). A level's keys are laid over `data/stage1.json`'s before the menu's own
choices. Drawing settings only: nothing the truck's model reads.

## Pass 1: the ground's material

- **Land class per pixel.** `PlaceTerrain.Land` makes a picture with one texel per point of the web
  game's softness grid (R gravel, G a track's earth, B concrete, A softness). The ground's shader
  (`shaders/place_layers.gdshaderinc` `place_land`) reads it with the filter's blend and sharpens it
  (middle at 0.4, so a slantwise track one cell wide doesn't break), so a track's edge is a clean
  line at every distance. The mesh's colours then hold only the hill's cover (`Colour(..., ways)`);
  the fine patch round the truck still takes its made ground from the mesh (`ColourAt`).
- **Edges.** Near you (within `verge_near * 2.5`) the edge wanders (`groundEdgeRag` m) and the photos'
  heights move it (`groundEdgeHeight` m): a stone of the track stands proud of the grass. Together
  never more than a third of a cell.
- **Pictures.** Layers 0..5 the place's six photos with their heights (`-h`) in alpha; 6 the shared
  rock picture (`data/textures/`, CC0), a grey detail multiplying the ground's rock colour on steep
  ground, read from the three sides (`groundRock`, `groundRockFar`).
- **Relief.** The photos' heights tilt the ground's normal near you (`groundBump`, `groundBumpFar`).
- **Mud.** A wet track's earth takes the third track picture.
- `groundPerPixel: false` draws the old way (the made ground blended in the mesh's colours).

Keys and their values per level: `data/detail.json`. Quest cost: not yet measured on the headset.

## Pass 2: baked light

- `tools/bake/light.py` (numpy; run it again whenever a place is exported again) writes
  `data/places/<id>/light.u8.gzdata`: a byte per point of the height grid, the share of the sky seen
  from there (the horizon in 16 ways out to 400 m), darker again in small folds. About 1 to 2 MB a map.
- `PlaceTerrain.Light` lays each tree's shade into it (`groundTreeShade` a tree, at most
  `groundTreeShadeMost`) and hands it to the shaders' `place_light`: the ground and the fine patch
  round the truck both multiply their colour by it (`groundLight`, `groundLightOpen`).
- Every level has it: it costs one texture read. Not yet: the trees, rocks and buildings themselves
  aren't darkened in hollows; the PC's real-time shadows over the hills.

## Pass 3: grass by land class

`scripts/GrassField.cs`, `shaders/grass.gdshader`: the web game's PC grass (`view/grassField.ts`) on every
detail level. A clump of five one-triangle blades in every `grassCell` m square of open ground: none on
made ground (gravel, earth, concrete, with 0.3 m kept clear round it), in water, on slopes steeper than
`steepest`, where the land cover says nothing grows, or through a trunk; little under a crown; a share of
squares bare in drifts. Rushes, taller and the moor's colour, on wet ground. Colour: the mean of the
place's verge photos (what the ground near you is drawn with) times the baked light at its foot, so it
darkens in hollows and under trees as the ground does. Wind in the shader.

Worked out per 7 m square as it comes in range, nearest first, `grassBudget` ms a frame; out to
`grassFull` m every clump, beyond only (full / d)^2 of them by rank, wider, fading out to `grassRange`.
One draw call. While it is on, GroundClutter keeps only the heather.

| level | range | full | cell | most clumps |
|---|---|---|---|---|
| quest | 35 m | 12 m | 0.35 m | 16,000 |
| pc | 100 m | 25 m | 0.32 m | 90,000 |
| ultra | 150 m | 32 m | 0.32 m | 120,000 |

Etive's trail start, desktop: PC about 58,000 clumps (+290k triangles, no draw call more than the tufts
it replaces); Quest about 7,200 (+36k triangles). Quest frame time not measured yet.
Not ported: blades lying down in the wheel ruts, none on a trail's wheel lines or footpaths.

## The map things you carry (porting the web game's map features)

- **Paper map** (`scripts/MapHands.cs`, `shaders/paper_map.gdshader`): the web game's own printed sheet of each
  place, saved by its page (`tools/export/maps.cjs` with the web dev server running) as
  `data/places/<id>/map.jpg` + `map.json` (where the place falls on the sheet). Run it again when the web's map
  printing or a place changes. The red "you are here" arrow is drawn in the sheet's shader: one draw call.
  Desktop M (held 0.5 m before the eyes, over the world); headset: grip over the shoulder.
- **Hand compass**: the web's card picture (`data/compass/card.png`) on a disc that swings to north (world -Z)
  as the web's `Swing` does. Desktop K on foot; headset: grip at the belt. Two draw calls while out.
- **Dash compass** (`scripts/CabCompass.cs`): every exported cab already carries the web's compass housing and
  drum, frozen. The drum (the small piece wearing the 2048 x 256 drum picture) is left out of her merged body
  (`TruckMerge`) and drawn again on its own, swinging to north. One draw call more in her cab. A tipping cab's
  drum rides in her cab.
- **Dash GPS** (`scripts/GpsUnit.cs`): the web's 1990s unit on every cab's dash (works `cab.map`, turned and
  scaled as the web's). Its chart is the web's own (`data/places/<id>/gps.u8.gzdata`, a shade number a pixel, from
  `tools/export/maps.cjs`); the 240 x 180 screen is drawn on the CPU 5 times a second while you are within 12 m
  (map turned under her arrow, zoom by speed, dotted trail, speed / heading / height, north ring, scale, 5 x 7 pixel
  lettering). Zoom buttons on its chin. The Ranger's export already has the case and buttons (her screen is drawn
  over the exported one); other kinds get case + buttons drawn here. Draw calls: 1 (Ranger) or 4. Not yet: routes
  and rumours on it.
- **Your map rolled out as a table** (`scripts/MapTable.cs`, the web's map table, change sets 277/294/304): the same
  print, 1.2 m a side on a folding table, north to north, your arrow on it. Laid a step ahead of you: desktop G on
  foot (again: rolled up); headset: the trigger of the hand holding the map. Zoom: desktop mouse wheel while looking
  at the sheet (about where you look); the - and + buttons on the edge nearest you (about your arrow when it is in
  view), down to a 16th of the sheet (`shaders/paper_map.gdshader`'s `view_rect`; the arrow keeps its size).
  Headset: a grip on the sheet drags it; a trigger at a button presses it. ROLL UP puts it away. 4 draw calls while
  out. `--showtable --tablezoom=N` for pictures. Not yet: pencil lines and measuring, the photo side, rumours,
  sharing a table's view with other players.
