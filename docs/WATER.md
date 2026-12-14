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
| Foam and rings | one MultiMesh of a flat quad, `shaders/splash_foam.gdshader`: soft patches where drops fall and wheels churn, drifting with the current; rings where she stands and laps | 1, only while any float | 2 a patch, at most 400 |
| Wake | one mesh a truck, remade each frame, `shaders/wake.gdshader`: three ribbons along where her tail has been (a mark every 0.4 m, living 7 s), the two arms off her rear corners spreading in a V at the Kelvin angle and the churn in her track; streaked along their length; white by her speed through the water when laid: none below 0.7 m/s, full at 3 m/s | 1 a truck in water | up to about 540 |
| Bow wave | one mesh a truck, 33 x 10 points remade each frame, `shaders/bow_wave.gdshader`: heaped against her leading end as high as the model's own bow height, a crest breaking white running down her sides at the Kelvin angle | 1 a truck in water (at most 2) | 576 |

All of them are drawn unshaded, the light worked out in the shader by the web game's own rule
(`shaders/water_shade.gdshaderinc`, its `waterShade`), see-through, never writing depth. Nothing
is drawn and nothing is worked out for the spray while no truck is in water.

Lighter than the PC's spray, for the Quest: 1.2 times the light tier's drops where the PC throws 2.2,
no mist puffs (the PC's billows need sorting each frame), two bow waves at once instead of four,
400 foam patches instead of 700.

## Changed after David's first look (11 Dec 2026)

- The bow wave read as "a square hole cut in the water, all frothy": the web game whitens the water
  hard against her at any speed. Now only a breaking crest is white (from 0.2 m high, so above
  about 8 km/h), the wave stands further off her and rounds her corners.
- The foam behind her read as "spiders' webs" (the web game's foam is the walls between bubbles):
  her wake is now long streaks (above), and the foam patches are soft clumps.
- His second look: the softened bow wave lost what he liked most on the PC. The bow wave is back
  exactly as the web game's PC one (shape, crest, foam from 0.12 m); the streak wake is kept.
  It is small at walking pace and big and white from about 15 km/h.

## On the whole maps (merged with the start menu's maps, 11 Dec 2026)

- Each ported map with rivers or lakes has its own `data/places/<id>/water.json` (8 of the 11;
  `tools/export/water.test.ts` with `PLACE=<id> WHOLE=1`, in the place's scene frame), so the model
  wades in its real water and `scripts/Water.cs` draws it; `PlaceThings` then draws only its sea.
- The test ford and pond are laid on any map's trail (on a whole place over its survey:
  `PlaceGround.Reshape`). `--watercheck` on the whole Rubicon: 6,600 points, PASS.
- The sea is still drawn only: nobody wades in it yet.

## Its sound (14 Dec 2026)

`sound/WaterSound.cs`, in her sound's thread (scripts/EngineAudio.cs), numbers in `data/sound.json` `water`.
Real recordings (data/audio/water, CREDITS.md), not the web game's filtered hiss: the wash by the web's
`swash` (wet wheels' depth times speed through), the bow wave's rush by her speed and bow wave's height, a
splash when a wheel runs in fast (the web's `plunge`), and a river (by its current) or lapping still water at
the nearest edge within 60 m of your ears (looked for 4 times a second). Measured in a recording of a ford
run: the wash sits a few dB under the engine; nobody has listened to it from a session.

## Not yet

- Her tyres washed clean by it.
- Spate, the sea, fords on the real map's trail.
- Measured on the Quest: the readout's draws and tris, and a frame rate, are David's test.
