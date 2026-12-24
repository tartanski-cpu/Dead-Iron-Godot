# Rumours and barn finds

The web game's rumoured wrecks (its `sim/rumours.ts`, change sets 275, 306, 355, 394) in the Godot game.
No map marks a wreck. Each game deals five on the place; the radio tells you roughly where, and you go and look.

## How it plays

- Three **projects**, nearly whole, left standing for years (stop lever seized, air in the fuel), some shut away
  in an old byre; two **donors**, old and stripped, some over on their side, the engine solid.
- The radio brings a tip over **channel 16**: a cab's CB set (with her master switch on), or the barn's own radio
  switched on, while you are within 30 m of the barn. The first after 90 s of listening, then every 5 to 10 minutes of
  listening, never more than two out unfound. The clock is time spent *listening*, so none is missed with the radio off.
- Two notes sound and MSG shows on the set. What was said is in your notebook. The place it puts her in is a
  dashed wedge from the barn on the paper map and the map table, and a dotted ring on the dash GPS.
- Come within 35 m and she is found: a tick in the notebook, a red cross on the maps.

## How it is made

| What | Where |
| --- | --- |
| Numbers | `data/rumours.json` (the web's `CONFIG.rumours`, `cb`, `notebook`) |
| Where a wreck could be, for each place | `data/places/<id>/wrecks.json`, worked out by the web game (`tools/export/wrecks.test.ts`) |
| The dealing, the tips, the listening clock, finding | `sim/Rumours.cs`; a wreck's age, livery, missing pieces, tyres: `sim/Decay.cs` |
| Checked against the web game's own deals and words | `tests/Golden -- --rumours`, `tests/golden/rumours/` |
| Into the world, the tone, the marks, saving | `scripts/RumourWorld.cs` |
| Wrecks drawn | `scripts/OtherTrucks.cs`, `scripts/WreckLook.cs`, `shaders/wreck.gdshader` |
| The byres | `scripts/Sheds.cs` |
| The radios | `scripts/CabRadio.cs`, `scripts/BarnRadio.cs`, `scripts/RadioScreen.cs` |
| The notebook, the map marks | `scripts/Notebook.cs`, `scripts/MapMarks.cs`, `shaders/paper_map.gdshader` |
| A run through it all, with pictures | `--rumourcheck=<dir> --rumourseed=N` (`--rumourwrecks`: the wrecks alone) |

A wreck is a truck in the model like any other (`TruckState.wreck` says what she is there for, `wreckAt` where, `shed`
her byre, `decay` her record). She is not stepped until somebody comes within 120 m, then settles and
sleeps as a parked truck does. A new kind of job later (a lorry on her side off a road, for the heavy recovery
trucks) is another word in `wreck` and its own sites; nothing here assumes only two. (Done: docs/JOBS.md, `wreck = "job"`.)

**Saving:** the game's number, the tips and the listening clock, and only those wrecks somebody has come near, as they
stand. The rest are dealt again from the number, just as they were.

**Cost, drawn:** a wreck is one draw call for her body and one a wheel, only within 450 m; a byre one; a radio's
display one, only near; the notebook two while it is out; the marks none (they are in the sheet's own shader).

## Left out

- A wreck nobody has yet sat in has her handbrake let off while a hook or a rope is on her; once somebody has sat in
  her it is worked from her seat (`docs/ANYTRUCK.md`).
- No pay for finding or bringing one home, no parts taken off a donor, no scout's report.
- Of the web's decay looks: no dents, no holes rusted through; doors, wings and lamps are always there.
- TALK, WEB and the volume knob on the cab set are drawn only. No forecast on the radio.
