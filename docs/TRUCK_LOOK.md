# The trucks' real metal

The owner, 28 Dec 2026: move away from the cel look; "make the trucks look good with textures and rust and shaders", with
"the rust and holes and things and the effects to be there for grinding them off and painting them in this new style".

Same skins (docs/RESTORE.md), same tables, same rust field, same 4 cm squares of work. Only the drawing changed: no draw
call and no triangle more. Setting `richTrucks` (menu, Picture, "Real metal and rust"; `--plaintrucks`, `--richtrucks`).
Off, the shaders are exactly the ones before. The cel look stays in the menu, off, and is not built on.

## What draws it

- `shaders/truck_rich.gdshaderinc`: the fragment, put in place of the plain one in `truck.gdshaderinc` when `RICH` is defined.
  `scripts/SkinLook.cs` defines it, and `FINE` for the PC (rust running down under the bare patches), and gives each material its pictures.
- `data/textures/truck_colour.webp` and `truck_relief.webp`: ten layers of 512 px (paint, rust, scale, ground steel, planks, cloth,
  chequer plate, rubber, castings, primer), made by `tools/textures/truck_layers.py` from CC0 scans. Colour with a ragged height;
  facing, roughness, height. Compressed, 3.5 MB each on the graphics card. They are laid on from the side, above or the end, whichever
  a face looks to most, so no skin needs unwrapping.
- `data/skins/<kind>.shade.gzdata`: how much sky each spot of her sees, a small 3D picture a kind, made by
  `tools/export/skin_shade.py` from her skin. **Run it again whenever a skin is exported again.** It darkens the engine bay, wheel arches and cab.
- `RADIANCE`: what bright metal mirrors is three colours of the place's own sky (`SkinLook.See`), or the barn's greys under its roof
  (`SkinLook.Roof`), in place of a reflection picture.
- `shaders/rich_plain.gdshaderinc`: the same pictures for a plain tyre (`tyre.gdshader`) and a wreck's cab fittings (`wreck.gdshader`).

## Where the rust is

From `sim/RustField.cs` / `shaders/rust.gdshaderinc`, which the tools read too: **change both together**. The rich look reads the field's
own lattice of numbers from a 3D picture (`SkinLook.Grid`) in place of working out sixteen hashes a point; the picture only roughens
the edges, by less than a tool's square, so a hole is still where the welder finds it.

## What a tool leaves (the squares' states)

| | drawn |
|---|---|
| 0 as found | paint lifting and browning at its edges, orange rust, brown scale where deep, ragged holes with thin edges |
| 1 ground | bright steel with the disc's arcs; dulls, then blooms orange from its pits as it stands |
| 7 a hole ground clean | the same, its edge falling away |
| 4 welded | a patch cut to the hole, a rippled bead round it, straw and blue from the heat |
| 6 filler | a tan smear, sanded flush |
| 2 primed | flat grey |
| 3 painted | even, glossy, in the can's colour |

A square is looked up a little to one side by the picture, so the edge of the work is ragged, not a stair of 4 cm squares.
Sparks are drawn as streaks along their flight (`shaders/sparks.gdshader`).

## Levels (`data/detail.json`)

`richFar`: how far off the relief is drawn (8 m on the Quest, 14 on the PC, 20 ultra). `richFine`: off on the Quest.
**What it costs the Quest's graphics chip has not been measured.** Compare by the menu switch at one spot with the readout open.

## Looking at it

`scenes/look.tscn` (`scripts/LookBench.cs`): one truck under the clear sky, no place loaded, about 30 s a run without a graphics card.
`--work` sets a door in strips, one a tool; `--film=112` films the door ground, welded, primed and painted.
In the game: `--place=saddell --restorecheck=metal,<dir> --blind`.

## Not done

Mud and wet on her in this style; the barn itself and its bench; reflections are not of what is really round her.
