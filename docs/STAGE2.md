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
decks and trailers, the jack, track throwing, tyre inflation, the parts and tools. They come with
the stages that need them.

**The winch's hook on foot (the recovery kit, step 1, 15 Dec 2026; `scripts/HookHands.cs`).** The
web game's hook hands: desktop, look at her hook and click (E, a controller's A) to take it; it is
carried in front of you on its cable; look at a tree or post within reach (a yellow ring shows which)
and click: it goes round it; click at the ground to put it down there, Q (B) at your feet, by her
bumper home. Headset: grip (or trigger) by the hook takes it, carried while held, let go by a trunk
(the ring shows it) hooks on, anywhere else it is put down. Then the winch lever in her cab (Z, a
controller's X) winds her in. Carried past her cable it is pulled from your hand. The ring is one
draw call while shown. `--hookcheck` (with `--place=rubicon --start=trail --fault=none`) does it all
with made-up hands and winds her 1.5 m to a tree. The Scout's and Laird's exports have no hook yet.

**Her planks ride on her (the recovery kit, step 2).** Each player's truck (`truck-<n>`) starts with her
loadout's planks stowed (`Planks.NewKit`, `CONFIG.kit.loadout`; only the kinds worked so far, `Planks.WORKED`),
drawn where the web game carries them (`kitStow`, on edge two deep or flat on a roof rack: `Barn.StowAt`), in
the planks' one multimesh. Desktop: look at her stack and click to take one; Q by her puts it back on her
(intent `kitStow`). Headset: grip on her stack takes one; let go by it puts it back. `--kitcheck` does it all.

Recovery kit step 3, the tree strap and snatch block (web `sim/kit.ts` strap and `sim/winch.ts` `via`): the strap rides
coiled on her side (`kitStow.strap`); take it, put it round a tree (desktop click at the trunk, headset trigger by the
trunk), take the hook and click the block (headset: the other button by the block) to run the cable through it, then put
the hook back on her own front tow hook: two lines, twice the pull at half the speed (`WinchState.via`, the block's load
weighed against the strap's rating in `Planks.StepStraps`: it frays, and parts on a hard snatch). Drawn by
`scripts/StrapHands.cs` (two draw calls a strap). `--strapcheck` does it all (use flat ground, e.g. `--along=120`).

Recovery kit step 4, the ground anchor (web change set 406: `sim/kit.ts` `stepAnchors`, `anchorHold`; `sim/terrain.ts`
`useKitAnchors`): no truck goes out with one; a pair lies on the barn floor in front of the planks' rack (as many as
you take), and once taken Q by her puts it on her load floor. Laid on the ground (a click at the ground, shackle toward
you) it is an anchor like a tree, `ground:<id>` (`Planks.UseKitAnchors` keeps it in `Ground.Anchors`), so the hook and
the strap take it. Pulled harder than it holds (`CONFIG.kit.anchor`: 60 kN set, a quarter of that just laid, less in
bog or on rock) it drags toward the pull and digs in as it goes. Not taken up with a hook or strap on it.
`scripts/AnchorHands.cs` (two draw calls an anchor). `--anchorcheck` (with `--along=120`): it dragged 0.5 m, set to
83 % and held 21 kN.

Recovery kit step 5, the shovel (web `sim/kit.ts` `shovelStroke`, `sim/dig.ts` `spade`): clipped flat to her side
(`kitStow.shovel`). A stroke with the blade empty takes a rounded spadeful (`CONFIG.kit.shovel`: 10 cm deep at its middle,
0.4 m across) out of the ground, the next throws it where it is to land; at most one stroke in 0.6 s. Both ground models
have it (`IDig.Spade`: the dig map as the web's, the soil map keeping the volume, its walls slumping by its own rule).
Desktop: click at the ground within 2.9 m digs, then within 4.5 m throws. Headset: blade to the ground and the trigger
digs; the trigger again throws the way the shovel points. `scripts/ShovelHands.cs` (one draw call, one more for the
spadeful). `--shovelcheck` (e.g. `--along=200`).

Recovery kit step 6, the lifting bag (web `sim/liftBag.ts`, line for line in `sim/LiftBag.cs`; `CONFIG.kit.bag`, the
Ranger's the large one by `loadout.ranger.bagSize`): rolled on her bed; laid flat under her with its hose in hand
(intent `bagLay`), the hose on any exhaust it reaches (`bagHose`; a tall stack is taken anywhere up from `stackFrom`).
Her running engine's exhaust fills it (half her swept volume a turn, less as its pressure nears `engineMost`); it rises
to meet her body's box and pushes there, pressure times its flat, steadied, as `TruckState.haul` in her step; hose off,
it lets down. Taken by its hose's end (`kitTake` third arg 1) the bag stays lying. `scripts/BagHands.cs` (one draw
call, one more for the hose). `--bagcheck` (`--along=200`): at 2,000 rpm it lifted her right side 35 cm in 40 s.
(The planks are worked by `scripts/BarnKit.cs`, so on a map with a barn: every real map.)

Recovery kit step 7, other trucks and the kinetic rope (22 Dec 2026). **Every truck in the model is simulated**
(`Simulation.Step` steps them all, each solid to the others as three posts), and **any truck you are not driving is
drawn by `scripts/OtherTrucks.cs`**: any id, any exported kind, as many as there are; her body merged whole at rest (one
shape a kind, shared) and her wheels apart, hung and turned as the model says, so she rolls, tips or lies on her side
as she is (her doors, dials and cable are not drawn moving). `Drive.Others` lists trucks to add (ids `truck-2` on);
a game started in the barn has a second truck of yours in the bay beyond hers (`data/stage1.json` `secondTruck`, a
kind or "" for none; not saved yet). `Drive.DesignOf(id)` answers for them too, so their stowed kit is drawn and taken.
A tow point is `<truck id>/<name>` for any truck (`Vehicle.TowPointWorld`, the web's `towPointWorld`): a winch hook
goes on another truck's tow point and pulls her (`TruckState.pulled`, set by the puller's step, cleared each tick
while no hook is on her). The kinetic rope (`sim/Rope.cs`, the web's `sim/rope.ts` line for line; `CONFIG.kit.rope`):
first end on a tow hook, the second on another truck's within its length (intent `ropeEnd`, ref `piece|tow hook`),
a spring that only pulls between them, felt by both as `TruckState.snatch`; frays, then parts over its strength;
taken by an end (`kitTake` third arg 1 = the second), that end comes off and the other stays on.
`scripts/RopeHands.cs` (one draw call a rope: a coil, or a tube that sags slack and runs straight taut). `--ropecheck`
(`--along=200`; a second truck 13 m behind hers, handbrake on, for the check only): all steps pass; driving off in
first, the snatch peaked at 35 kN and dragged the braked truck 3.7 m. The Ranger's model (`tools/export/truck.cjs`)
now goes out without her stowed recovery kit, which the Godot side draws itself.

**Tracked kinds (the Morvern Brock, 11 Dec 2026).** Her driving was in the model from the first
port (`straight-brock`); added: her SPADE ANCHOR (`sim/Spade.cs`, the web's `spade.ts`; the force in
`Vehicle.Step` where the web's is), the winch box's `hoistIn` / `hoistOut`, and three traces of hers
(`brock-pivot`: turned on the spot in neutral and round on one lever; `brock-winch-free`: her rear
winch draws her back to a post; `brock-spade-winch`: the spade holds her against it). Drawn: her
road wheels and track plates as two instanced draw calls (`scripts/TrackGear.cs`, the web's
`view/truck/tracks.ts` line for line, from `data/<kind>.tracks.json` and `.tracks.glb`, made by
`tools/export/tracks.cjs <kind>`); her two steering levers (`scripts/SteerLever.cs`); her spade
turned down as it winds (`scripts/Movers.cs`, from the exporter's `movers`). Drive her with
`--truck=brock` (or `"truck": "brock"` in `data/stage1.json`). Any other tracked kind needs only
her exports: no code.

## The golden traces: `tests/golden/`, `tests/Golden/`

27 scenarios recorded from the web game on its proving ground (`docs/port/` in the web
repository): the engine starting and failing to start, all nine kinds up the hard straight, a
turn, three mud runs with their ruts, the split-mud diff lock, a hill in low range, the winch out
of the split, wading; and the Laird's own six (her petrol V8 started cold on her choke and with it
in, her lock front and rear on the split strip, a sagged and a snapped coil spring and a leaking
shock absorber: the web's coil faults, `Faults.cs`). The proving ground itself is exported exactly (`data/proving/`,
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

### Her cab's controls, by hand (`scripts/Controls.cs`, `scripts/CabHands.cs`)

The web game's controls (its `src/controls`): the steering wheel, the gear stick in its H-gate,
the range, front axle, diff lock, handbrake, hand throttle and winch levers, the master and lamp
switches, the starter button and the stop knob. Their grab maths is ported unchanged (the wheel
hand over hand, one or two hands, with a bump at the lock and a tick every 30 degrees; the
gate's rules; notches with a click; a sprung winch lever). Each control's moving part comes out
of the exported model on its own (`tools/export/truck.cjs` names them `ctl<i>_<k>` and writes
`data/ranger.controls.json`: where each stands and how it works), merged into one mesh with its
own material that glows while a hand is on it. What stands still (a switch's plate, the labels)
stays in her merged body. The interaction numbers (`grabRadius`, `touchRadius`, `rayLength`...)
are in `data/stage1.json`.

Headset, as the web game: Y (or X) in by her door and out. The grip takes the wheel, the stick
or a lever within 13 cm of its handle; the trigger (or grip) presses a switch within 9 cm; a
switch further off is pressed by pointing at it with the trigger let go (a pale blue beam shows;
off while she moves faster than a crawl), so a trigger already on a pedal stays a pedal. Right
trigger accelerator, left trigger brake (not while that hand is on a switch); the right stick
steers while no hand is on the wheel; A the handbrake. The left stick pushed aside turns you a
step in the seat about your head, its click puts you back on her driver's eyes. A hand is where the
controller's grip pose is (the box in each hand is drawn there).

Desktop: walk to her driver's door (her left), F to get in. In the seat the middle of the screen
picks a control (a ring there; what it is on lights up and the readout names it): a click
presses a switch (held, the starter cranks), or puts your hand on a lever or the wheel, and the
mouse then works it (right button held looks round instead) until another click or Q. The keys
still drive: I master switch, E starter (hold), Space handbrake, Shift / C gear up / down, W
accelerator, S brake, A / D steer, R high / low range, T four-wheel drive, K diff lock, O stop
knob, V view from behind, F out.

The readout's extra line says her engine, gear, speed and the model's time a tick.

`--autodrive` (with `--chase` for the view from behind and `--shot-at=s`) drives her up the
trail by herself, for pictures. `--handcheck` works her controls with made-up headset hands
(master on, starter held, handbrake pushed off, first gear, a quarter turn of the wheel) and
logs what she did; `--deskcheck` does the same with made-up mouse clicks and drags;
`--seatlook=yawDeg,pitchDeg` points the desktop's look from the seat, for pictures.

### Every truck's extras: dials, lamps, a tipping cab, a crane (`scripts/TruckParts.cs`, `Dials.cs`, `CabLamp.cs`)

The exporter (`tools/export/truck.cjs <kind>`, with `tools/export/extras.cjs`) writes, beside her
controls, an `extras` block in `data/<kind>.controls.json`, and names the moving pieces in the
model by kind-free prefixes, each in its own frame: needles `ndl<i>`, the inclinometer's `inc<i>`,
controls the old list missed `xct<i>` (cab) and `xou<i>` (outside), a tipping cab `cab_`, a crane's
turntable `crn`, jib `jib`, inner boom `jbi`, its cable `jbc`, ram `jbr`, legs `lgb<s>`/`lgr<s>`,
and the hook `hok`. Nothing in the Godot code names a kind: a truck with a crane in her data gets
one.

- `TruckParts` hangs them: the cab tips about its hinge at the pump's pace (`cabTilt` in her
  spec; anything in the cab rides with it, and she can't be boarded tipped), the crane slews,
  luffs and telescopes from `TruckState.jib`, the ram follows the jib, the legs run out and down,
  the hook hangs on its cable from the fairlead. Parked trucks are drawn with the crane stowed as
  a new one starts (`stowDeg`, `startDeg`).
- `Dials` works the needles from `sim/Gauges.cs` (a port of the web `gauges.ts`), the two
  inclinometer dials, and the warning lamps (one mesh, redrawn only when one changes).
- `CabLamp`: the courtesy lamp's lens is a push switch (intent `dome`), lit with the master switch
  on; one small light, no shadows, off when dark.
- In the sim: intents `cabTilt`, `jibLeft/Right/Up/Down/Out/In`, `legsOut/In`, `hoistIn/Out`,
  `ctis`, `dome`; central tyre inflation is stepped in `Systems.cs`. Goldens `crane-drover`
  and `ctis-drover` check them against the web game.
- `--truck=drover --fault=none --cranecheck` works her crane box and cab tilt with made-up desktop
  and VR hands and logs it.

## Cost

The model: 0.3 ms a tick on the desktop (software rendering's machine); one truck.

Drawing her: her body is the merged truck (as the parked ones), and her wheels add up to 8 draw
calls (each wheel is two pieces with their own materials, about 5k triangles a wheel). Her
twelve cab controls are 12 more draw calls (one mesh each). Measured on the desktop's software
renderer only.

The export took the web game's cel-look ink twins and its own merged copies as well as her
parts until 11 Dec 2026: every truck was drawn about twice over (a second steering wheel stood
still behind the one that turns). Without them the model file is 6.4 MB (was 13.1) and the
stage 1 scene from her seat draws 769k triangles (was 1035k).

## Not yet

- Her dials and doors don't move yet (her controls do). Her axles and springs stay where they
  are at rest while her wheels move.
- No mud on her. Ruts are drawn, and the ground gives by a new soil model: `docs/DEFORM.md`.
- No hands drawn on the controls (the controllers' boxes only), and nothing bonnet-side yet.
