# Stage 2: the truck model in Godot

The second stage of the port (the web repository's `docs/GODOT_PORT.md`): the web game's own
vehicle model, ported line for line to a plain C# library, checked against traces recorded from
the web game, and one Ranger driven with it in the stage 1 scene.

## The model: `sim/`

A plain C# library (no Godot in it), in doubles, as the browser's is. Each file names the web
file it follows, and keeps its names, so the two read side by side:

| C# | Web (`src/sim/`) | What |
|---|---|---|
| `Vehicle.cs` | `vehicle.ts` | the chassis, a ray and spring a wheel, tyres (brush model), mud and sinkage, the body touching the ground, posts and trees, water, the jib |
| `Driveline.cs` | `driveline.ts` | engine, clutch, gearbox, transfer box, diffs, brakes and tyres solved together |
| `Engine.cs` | `engine.ts` | starter, firing, governor, flywheel, stalling, the automatic clutch |
| `Systems.cs`, `Ignition.cs` | `systems.ts`, `ignition.ts`, `turbo.ts` | batteries, fuel and air, oil, cooling, a petrol engine's spark, the turbo |
| `Winch.cs` | `winch.ts` | cable and hook on a post or tree |
| `Dig.cs` | `dig.ts` | the ruts the ground remembers |
| `Simulation.cs` | `simulation.ts` | intents, the fixed 60 Hz tick (4 small steps), sleeping trucks, the driving controls and the hook |
| `Parts.cs`, `Faults.cs` | `catalogue.ts`, `parts.ts`, `faults.ts` | parts in slots, their wear and faults (only what the drive reads) |
| `Kit.cs`, `Spec.cs`, `Config.cs`, `Data.cs` | `specs.ts`, `config.ts` | a vehicle is data: `data/sim/vehicles/<kind>.json` and `data/sim/config.json`, from the web game (`npm run golden` writes them) |

A new kind of vehicle is a new file in `data/sim/vehicles/`: no code (goal 7, add-on packs).

**Not ported yet**: the soft body (the web game's is off on the Quest: the light tier's model is
what is ported), towing another truck, snatch blocks, ropes, planks, ramps, logs, rocks, bridges,
decks and trailers, the jack, the spade anchor, track throwing, tyre inflation, the parts and
tools. They come with the stages that need them.

## The golden traces: `tests/golden/`, `tests/Golden/`

21 scenarios recorded from the web game on its proving ground (`docs/port/` in the web
repository): the engine starting and failing to start, all nine kinds up the hard straight, a
turn, three mud runs with their ruts, the split-mud diff lock, a hill in low range, the winch out
of the split, wading. The proving ground itself is exported exactly (`data/proving/`,
`tools/export/proving.test.ts`).

The traces here were recorded with the soft body off (the web game's Quest setting); with it on
only the Laird's run differs.

Run them without Godot:

```
cd tests/Golden && dotnet run              # all of them
dotnet run -- winch-out-of-split --verbose # one, with its largest differences
```

Each field has a tolerance (`Tolerance` in `Program.cs`: 2 cm for place, 15 rpm, and so on). On
11 Dec 2026 every field of every scenario agreed to the traces' own rounding (six figures). A
5 % change to the winch cable's stiffness fails the winch scenario at 58 s, so the check bites.

## Driving her: `scripts/Drive.cs`

The Ranger at the start of the trail is driven by the model; the six others stand still and are
solid to her. Her body is one merged mesh, her four wheels their own meshes, hung on their
springs, steered and turned as the model says (the model exported from the web game now carries
its wheels apart: `tools/export/truck.cjs`). The model steps at a fixed 60 Hz and she is drawn
between its last two steps.

The ground she drives on is the place's near square on its 1 m grid, with its softness and
surfaces, and every grown tree solid.

Desktop: walk to her driver's door (her left), F to get in. In the seat: I master switch, E
starter (hold), Space handbrake, Shift / C gear up / down, W accelerator, S brake, A / D steer,
R high / low range, T four-wheel drive, K diff lock, O stop knob, V view from behind, F out.

Headset: Y (left controller) in and out. In the seat: X starter (hold; the master switch comes
on with it), A / B gear up / down, right trigger accelerator, left trigger brake, left stick
steers, left grip handbrake, right stick click low range with four-wheel drive, left stick click
diff lock. The headset is centred on her driver's eyes as you get in.

The readout's extra line says her engine, gear, speed and the model's time a tick.

`--autodrive` (with `--chase` for the view from behind and `--shot-at=s`) drives her up the
trail by herself, for pictures.

## Cost

The model: 0.3 ms a tick on the desktop (software rendering's machine); one truck.

Drawing her: her body is the merged truck (as the parked ones), and her wheels add up to 8 draw
calls (each wheel is two pieces with their own materials, about 5k triangles a wheel). Measured on the desktop's software renderer only.

## Not yet

- Her dials, controls, doors and steering wheel don't move (her cab is the merged model). Her
  axles and springs stay where they are at rest while her wheels move.
- No sound (stage 3), no mud on her. Ruts are drawn, and the ground gives by a new soil model: `docs/DEFORM.md`.
- Hands on controls in the headset: the buttons stand in for them for now.
