# Taking a truck to bits and restoring her

The web game's workshop in the Godot game: every part of a truck comes off and goes back, on her or on another of
her kind; rust is ground out, holes welded or filled, dents beaten out, panels primed and painted; engine and
gearbox lifted by the crane; parts washed and rebuilt; new ones ordered. End to end: a complete wreck found,
recovered, mended and restored piece by piece.

## How a truck is drawn

`tools/export/skin.cjs` writes one SKIN a kind (`data/skins/<kind>.gzdata`): all her painted pieces in one mesh, in
her design frame, each point knowing its PLACE (the parts register, `places` in her vehicle file; 0 is her shell)
and its HINGE (door, bonnet, tailgate). `sim/SkinData.cs` reads it. `scripts/TruckSkin.cs` draws it: one mesh and
one material a truck (plus one for her glass), so two draw calls however many parts are off her or worked on. The
shader (`shaders/truck.gdshader`) reads a small table by place: is it gone, its colour, how rusty, where its worked
cells are. A part off her is its own mesh out of the same skin: one draw call each.

What was there before (one merged body a kind, plus separate pieces for the few parts that came off) is replaced.

## The rules (`sim/`, the web game's names)

| file | what |
|---|---|
| `Catalogue.cs` | what fits what: a slot's family and tags |
| `Loose.cs` | parts on and off, bolts, wheels (with a jack), fitting to another truck |
| `RustField.cs` | where rust is deepest: one field, also in `shaders/rust.gdshaderinc` (change both together) |
| `Dents.cs` | a wreck's dents, dealt from her number |
| `Restore.cs` | a part's surface as 4 cm cells and what each tool makes of a cell |
| `Hoist.cs` | an engine or gearbox on a crane's hook: lifted out, set down, let into an empty bay |
| `Workshop.cs` | the barn's stands, parts washer and wall sockets; rebuild kits |
| `Faults.cs` | every fault as data; it lives on the part and goes with it |
| `Shop.cs` | new, reconditioned and used parts, kits; what they cost |

A cell is 0 rust, 1 bare, 2 primed, 3 painted, 4 weld, 5 open hole, 6 filler, 7 clean hole. A part nine tenths
painted, with its holes closed (3 % of the holed squares may be strays, `strays`: the web game allows none), is restored: its look becomes a new one and its cells are dropped.

## Not the web game's

- Soft bodies are not in this port, so no crash bends to beat out: only the dents a wreck was found with.
- The dents are dealt over this skin's points, so a given wreck's are not in the same spots as in the web game.
- The web game's small painted tiles on the paint are not drawn: rust, moss, wear and work are.
- Accessories are not in the skins yet.
- Power tools run off the barn's sockets only: no field generator yet.
- The makers' stock days, buying and selling whole trucks, camouflage paint, greasing hinges, the washing lance
  and tool boxes that have to be carried are not here. The recovery kit laid out, ruts and the barn crane's
  place are not saved.

## Checks

`tests/Golden -- --workshop <ranger|scout|laird|drover|brock|carrier|tools>`: the rules, in the model alone.

In the game, `--place=saddell --restorecheck=<plan>,<dir>` works the real hands through a job (`scripts/RestoreBot.cs`)
and quits; `--truck=<kind>`, `--blind` for no pictures:

| plan | what |
|---|---|
| `hands` | every bolt, panel, door and wheel off and back |
| `metal` | one panel from rust to paint |
| `engine` | engine and gearbox out by the crane, washed, rebuilt, back in |
| `board` | a part ordered and fitted |
| `tools` | every diagnosis tool and fluid |
| `full` (`--rumourseed=N`) | a rumoured wreck found, brought home, restored, started and driven out |

`full` moves her home by her pose rather than a tow, and does the metalwork by the rules rather than by hand.
