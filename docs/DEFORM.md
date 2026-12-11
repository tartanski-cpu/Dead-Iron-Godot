# The ground that gives (port goal 1)

David's first goal for the port: mud and ground that deform better than the web game's. This is
a first look at it, built on stage 2 (the truck model in C#), to see and drive.

## What the web game does (the dig map)

The browser game remembers how far each spot of ground has been pressed below the survey, on a
12.5 cm grid, and a berm beside a rut a fixed share (30 %) of the rut's depth. Nothing moves after
it is pressed, the wheels never ride on a berm (only the chassis feels it), and the mud a tyre
moves is not counted: a deep rut and its thin berm don't add up. It is drawn as a texture plus a
small square of mesh round the eye. It is ported as it is (`sim/Dig.cs`) and the golden traces
still check it.

## What the soil map does (`sim/Soil.cs`)

The ground's surface on a 10 cm grid, kept as how far it stands above or below the survey,
only where wheels have been. Three things the dig map doesn't do:

1. **Mud keeps its volume.** A tyre pressing the ground down to its sinkage moves what it pressed.
   Soil pressed for the first time partly squeezes into itself (firm earth mostly, a bog hardly at
   all: it is mostly water); the rest, and all of any loose mud already moved once, goes
   somewhere: out to the sides as berms, ahead of a rolling tyre as a bow wave, and behind a
   spinning one, flung. What stands above and below the survey always adds up to minus what was
   squeezed (the soil check below holds it to a millionth of a cubic metre).
2. **Mud moves afterwards.** Any slope steeper than the soil can stand slumps toward the low side:
   firm earth keeps a rut's straight wall; in a bog the rut oozes back and its berms sag over a few
   seconds. Worked out 15 times a second, only on the patches of ground recently touched.
3. **The wheels feel all of it.** As before they read the rut's depth ahead and its walls; now a
   berm or a heap of flung spoil lifts a tyre and tilts it (its side pushes the tyre off), and a
   tyre presses it flat again. A bog rut that has oozed half full is shallower the next time
   through.

4. **It goes by land class** (David, 11 Dec: "a trail is not mud"). The mark a tyre leaves is its
   sinkage times its ground's share (`soil.marks`, by the model's surface): gravel and rock (the
   Rubicon's trail) and tarmac take none, a track's earth a shallow one, grass its full press
   (firm grass hardly sinks: a dent of a centimetre or two, torn through to soil only where a tyre
   spins or digs in). Ground softer than `soil.mudFrom` is mud whatever it is mapped as, and
   takes the full deformation. Each looks its own (`patch.land`): grass flattened and darker,
   torn turf showing soil, a track's earth packed darker, mud dark and wet with the tyre's lugs
   printed in a rut's floor. Dry gravel and earth raise dust instead (`patch.dust`: by land
   class, speed and spin; none on wet ground).

All its numbers are in `data/deform.json` (`soil`), each described there. `"model": "dig"` puts the
web game's dig map back (it is then drawn by the same patch), to compare the two.

## Drawing it (`scripts/DeformPatch.cs`, `shaders/soil.gdshader`)

A square of fine grid (24 m at 12.5 cm) is kept round the driven truck. The vertex shader lifts
its points to the survey plus the mud, and works out their slope, so ruts, berms and heaps are
real shape lit by the sun, not a painted picture. The ground's own points under it drop out of
sight (`Terrain.SetHole`); the patch's edge lies on the ground's own 1 m points, and the mud eases
to nothing in its last 0.6 m, so there is no crack. Worked mud is coloured wet dark brown in a rut
and paler where turned up; water stands in ruts deeper than 5 cm on soft ground. Mud flung by a
spinning tyre flies as clods (drawing only; the soil map lays it where it lands at once).

Beyond the patch the ruts are not drawn yet (the next step: a coarser ring further out, or the
ruts written into the ground's colour).

## Cost

- Drawing: one draw call and 74k triangles for the patch, one draw call for the clods (up to
  160), one for the dust (up to 90 see-through puffs: the one cost that grows with overdraw). The ground under the patch is still drawn (dropped out of sight), as before.
- Uploads: the mud picture (193 x 193, 150 KB) at most 20 times a second, only while mud moves;
  the survey and colour pictures only when the patch moves on (every 3 m).
- On the processor (11 Dec 2026, after the Quest dropped to 61-65 fps while driving build 22): the
  patch's move took 70 ms on the desktop's frame (the ground's colour was averaged over 5 m for every
  one of its 37k points); it is now made from the colour at the ground's own 1 m points, on a worker
  thread (about 9 ms there, none on the frame), and the patch moves when it is ready. The mud picture
  took 5.4 ms 20 times a second (every point made again); now only the points under soil tiles changed
  since the last (`SoilMap.Changed`), and on a move the rest is moved across and only the new edge made:
  about 0.5 to 2 ms. `DI_MUDCHECK=1` compares every redraw against a whole one (none differed in 487).
- The model: about 0.45 ms a tick on the desktop with the soil map (0.2 with the dig map),
  most of it pressing four tyres four times a tick.

Measured only on the desktop's software renderer, not yet on the Quest.

## Test bogs

`wallows` in `data/deform.json` lay two wet hollows in the grass beside the trail ahead of the
first truck (the trail itself is gravel and stays so): the first she gets through, leaving ruts;
the second is deep enough that she digs in and flings mud. The hands-off drive leaves the trail
through each, across grass, so all the land classes show in one run. `[]` takes them away.

## Checking it

```
cd tests/Golden && dotnet run              # the web game's traces: the dig map, unchanged
dotnet run -- --soil                       # the mud runs on the soil map: volume kept, ruts made
```

`--autodrive --chase=side` drives her through both bogs with the view from above her left rear
quarter, for pictures and clips.
