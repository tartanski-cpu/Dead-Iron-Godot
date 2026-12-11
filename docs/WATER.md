# Water (port goal 2): PC-level water on the Quest

The web game's water, its wading model and its PC look (the lit surface, the bow wave, foam and
spray), here with the PC look on the Quest too and the spray lighter. Every number is in
`data/water.json`.

## What the model reads: `sim/Water.cs`

A line-for-line port of the web game's `src/sim/water.ts` `waterAt`: where there is water, how
high its surface stands, how deep it is over the ground and which way it runs. The rivers are
ribbons along their line with a surface at each point and a current fastest in the middle; a
real place's lakes stand at their level wherever their outline's grid mask holds and the ground
is below it; pools are flat and round. Looked up by 25 m squares. Not yet: spate (weather), the
sea.

`Ground.WaterAt` asks it when a place's water has been loaded (`Ground.Water`), so everything the
web model does in water already works: her body's 18 points buoyed and dragged against the
current, her air intake (or snorkel) under the water or her bow wave is `wading`, and an engine
turning with water at its intake drinks it and drowns (`sim/Engine.cs`). With no water loaded
(the golden checks) it answers from `Ground.Pools` as before, so the goldens are unchanged.

The data is the web game's own, exported with the place: `tools/export/water.test.ts` writes
`data/rubicon/water.json` (the rivers' lines, widths, surfaces and currents; the lakes' masks,
levels and their outlines triangulated by the web game's own code; and 3,430 spot answers of
`waterAt`) and `data/water/ripples.rgba` (the web game's ripple and foam picture, as made).

Check: `godot -- --watercheck` asks the C# model at every spot the web game answered:
on 11 Dec 2026 every surface and current agreed to 3 mm and every depth to 0.2 cm.

## Test water: `data/water.json` "pools"

The Rubicon's real water in the square is a lake 15 m below the trail's end and a river at the
bottom of the valley: a long drive. So, as the test bogs are, two pools are laid on the trail near
the start: a ford across it (120 m along, 9 m round, 0.6 m deep: to her hubs) and a pond beside
it (165 m along, 18 m to the right, 12 m round, 1.35 m deep: over her air intake, so her engine
drowns if you drive in and keep her turning). The trail runs downhill across a hillside, so each
is made level as a farm pond is: a flat-bottomed bed dug, a low bank (0.2 m above the water) built
round it, the ground cut back beyond. `--startat=97` starts her 97 m up the trail, just before the
ford.

## What is drawn

| Thing | How | Draw calls | Triangles |
|---|---|---|---|
| Surface: rivers, lakes, pools | one mesh, `shaders/water.gdshader`: ripples carried with the current (two sizes, two phases), the sky reflected by Fresnel, the sun's glint, white water broken into moving foam where a river falls steeply | 1 | about 3,000 |
| Drops | one MultiMesh of a quad, `shaders/splash_drops.gdshader`: lit streaks along their motion; a drop falling onto water leaves a ring | 1, only while any fly | 2 a drop, at most 500 |
| Foam and rings | one MultiMesh of a flat quad, `shaders/splash_foam.gdshader`: patches that spread, drift with the current and break into lace; her wake down her sides and behind her; rings where she stands and laps | 1, only while any float | 2 a patch, at most 400 |
| Bow wave | one mesh a truck, 33 x 10 points remade each frame, `shaders/bow_wave.gdshader`: heaped against her leading end as high as the model's own bow height, a crest breaking white running down her sides at the Kelvin angle | 1 a truck in water (at most 2) | 576 |

All of them are drawn unshaded, the light worked out in the shader by the web game's own rule
(`shaders/water_shade.gdshaderinc`, its `waterShade`), see-through, never writing depth. Nothing
is drawn and nothing is worked out for the spray while no truck is in water.

Lighter than the PC's spray, for the Quest: 1.2 times the light tier's drops where the PC throws 2.2,
no mist puffs (the PC's billows need sorting each frame), two bow waves at once instead of four,
400 foam patches instead of 700.

## Not yet

- Her sound in water (the wash) and her tyres washed clean by it.
- Spate, the sea, fords on the real map's trail.
- Measured on the Quest: the readout's draws and tris, and a frame rate, are David's test.
