# Stage 5: find and fix (her engine worked by hand)

The port's fifth stage (the web repository's `docs/GODOT_PORT.md`; goal 4 of the owner's seven:
"more detailed engines to fix and tune"). First the web game's find-and-fix is carried across as
it is; new depth (timing, injector pressures, valve clearances) comes after, from the owner's choice.

## The steps

Each step ends in a build to try in the headset and on desktop.

1. **Open her up** (built): the bonnet's side panels, the battery locker's lid, the fuel, radiator
   and oil caps, the lift pump's priming lever, the injection pump's stop lever, the dipstick and
   the drain tap under the fuel filter's glass bowl, all worked by hand on foot. The readouts: the
   liquid down each neck, oil on the dipstick (its length the level, its colour the oil's age),
   the water and fuel in the glass bowl, what spits from the bleed screw, what runs from the tap.
2. **Tools and supplies** (built): the spanner (the bleed screw), the cans (diesel, engine oil,
   water, penetrating oil), the booster pack and the charged batteries, on a mat by her nose, so
   each starting fault can be found and fixed; a fault dealt at the start (`startFault`).
3. **Bolts and parts that come off** (built): the parts register, the spanner on bolts, the starter,
   the bonnet top and the radiator off and on.
4. **The old mechanic's opinion** (built; `hints.ts`): asked for, he names the one thing most in
   the way now, read from her state.

## How it is built

**The model** (`sim/`, plain C#, ported from the web game's `src/sim`):

| C# | Web | What |
|---|---|---|
| `Faults.cs` | `faults.ts` | the fault model as data: `FAULTS` (so far flat batteries, a dry tank, air in the line, water in the filter, a seized stop lever), `CONDITION_FAULTS`, `AtStart`, `FaultsOf` |
| `Systems.cs` | `systems.ts` | `PrimerStroke`, `WorkStopLever` |
| `Simulation.cs` | `simulation.ts` | the intents `bonnetLeft`/`bonnetRight`, `locker`, `fuelCap`, `radCap`, `oilCap`, `drainTap`, `bleed`, `prime`, `stopOil`, `stopWork`, `addFuel`, `addCoolant`, `addOil`, `boost`, `fitBatteries` |
| `State.cs` | `world.ts` | `TruckState.bonnet` |
| `Loose.cs` | `parts.ts`, `simulation.ts` | step 3: `LoosePart`, `TurnBolt` (by whoever holds the spanner), `CanTakeOff`, `InTheWay` / `Reachable` (the parts over it, her bonnet open if it wants it), `TakeOff`, `DetachPart` (her radiator off: her water on the ground, its cap gone with it), `TakePart`, `LayPart`, `FitPart` / `SeatPart` (on loose: its bolts to put back); intents `bolt`, `partOff`, `partTake`, `partLay`, `partFit`; numbers `CONFIG.parts` (`handMost`, `boltTime`) |
| `Hints.cs` | `hints.ts` | step 4: `Mechanic`, the old mechanic's opinion, line for line, for the faults the port has (not yet: engines and gearboxes out, wheels and tyres, coil springs, tracks, the lorry's deck) |
| `Items.cs` | `items.ts` | `ItemState`, `TakeItem`, `DropItem` (the booster and batteries on at her open locker), `PourItem` (a can into its own open filler), `StepItems` (the booster's leads pull off if she drives away); intents `itemTake`, `itemDrop`, `pour`; numbers `CONFIG.tools` |

`cd tests/Golden && dotnet run -- --fixes` deals each fault, shows she will not start, sends the
intents the hands and tools send, and shows she starts (`FixCheck.cs`). The golden traces still
agree (`dotnet run`).

**The parts worked by hand** (`scripts/EngineBay.cs`): the web game's controls `HingedPanel`,
`Cap`, `HandLever`, `Dipstick` and `Tap`, their grab maths unchanged, beside the cab's in
`scripts/Controls.cs`. Each one's moving part comes out of the exported truck as `liv<i>_<k>`
(`tools/export/truck.cjs`, list `outside` in `data/ranger.controls.json`, with the places of the
necks, the bowl and the bleed screw in `places`). What sits behind the shut left panel (the
primer, the stop lever, the dipstick, the tap) cannot be reached until it is lifted; the oil cap
wants either panel up. A second set of hands (`CabHands`) works them while you are on foot.

The exported truck is now WHOLE (her bonnet panels, right wing, mirror, screen and bumper were
off her before: the web game's start truck comes worn, and the export took her as she was).

**Headset, on foot**: the grip takes a lever or the dipstick within 13 cm of its handle and it
follows the hand; the trigger (or grip) presses a panel, cap or tap within 9 cm; further off, point
at it with the trigger let go and press (the blue beam).

**Desktop, on foot**: look at it (the ring in the middle of the screen turns green) and click. A
panel, cap or tap is pressed; a hand put on the priming or stop lever works it by itself, and the
dipstick is drawn out and held up, until another click or Q.

**Tools and supplies** (`scripts/Toolkit.cs`): the things lie on a mat at her left by her nose
(each one mesh, its pieces' colours in its vertices). Headset: a grip near one takes it, let go it
goes back to the mat (the booster and the batteries go ON if let go at her open battery locker); a
can pours tipped past `tools.pourTilt` with its spout over its own open filler; the spanner opens
or shuts the bleed screw and the penetrating oil wets the stop lever with the trigger. The hand
holding a thing does not work her controls (the other one does). Desktop: keys 1 to 7 take one
(again, or Q, puts it back); a click where it works uses it, held down a can pours. With a thing
in hand, where it works on her is ringed (any truck's place, never by fault), faint while it is
shut. They are plain shapes for now, not the web game's models.

**Parts that come off** (`scripts/PartHands.cs`, step 3): the starter, the bonnet top and the
radiator are exported apart (`prt<i>`, list `parts` in `data/ranger.controls.json`: the web game's
own loose shape of each, `partShape`), and her body without them; each is drawn on her at its place,
in a hand, or lying on the ground (turned flat, as the web game lays one). Their bolts' heads are
drawn while in (one draw call for all ten). The spanner held on a bolt for `parts.boltTime` s turns
it out, or back in (headset: its jaws on the bolt, the trigger held; desktop: the click held on it);
the ring shows the bolt and the readout how many are out. A part is got at only when what is over it
is off (the radiator is under the bonnet top) and her bonnet is open where it wants it (the starter).
With all its bolts out an EMPTY hand takes it off (headset: a grip on it; desktop: a click on it);
held, a pale copy shows its place, and let go there (desktop: a click at it) it goes on, loose;
anywhere else it lies on the ground (desktop: Q, or a click elsewhere) and a hand picks it up again.
Her radiator off, her water is on the ground: put back, it is to be filled again.

**The old mechanic** (`scripts/MechanicCard.cs`, step 4): desktop H on foot, a controller's D-pad
down on foot, the headset's right B (anywhere): a card stands in the air before your eyes where you
asked, with what to notice and what to do, read again each frame so it moves on as you do the job.
Asked again, it goes. The game still never says what is wrong unless you ask (the web game's rule).
`--mechanic` opens it 1.5 s in (pictures).

`data/stage1.json` `startFault`: `none` (she is sound, as before), a condition by name, or
`random` (one of flat batteries, a dry tank, the seized stop lever, as the web game deals).

## Checks

- `--footcheck` (with `--fault=fuel`, say): made-up mouse clicks and a made-up headset hand work the
  panel, cap, primer, dipstick, tap and stop lever; the log shows the intents.
- `--toolcheck --fault=abandoned`: a made-up headset hand pours the diesel can into her filler,
  opens and shuts the bleed screw with the spanner, puts the booster on at her locker, oils the stop
  lever; on desktop key 6 (the web game's hot bar) and a held click pour water into her radiator; then she starts.
- `--partcheck`: a made-up headset hand undoes the starter's two bolts with the spanner, takes it
  off, lays it on the ground, picks it up, puts it back and bolts it; then on desktop (key 2 and a
  held click) the bonnet top's four bolts come out, it is taken off and set down, and the same for the
  radiator; the log shows her `gone`, `unbolted` and the loose parts, and her water gone.
- `cd tests/Golden && dotnet run -- --fixes` has the same in the model alone (`starter: unbolt, off,
  down, up, on, bolt`; `radiator: bonnet top off first, then out`).
- `--fixes` also asks the mechanic as the web game's `tests/hints.test.ts` does: the tarpaulin, the
  master switch, the stop knob, no radiator, each fault, the abandoned truck one thing at a time, the
  fuel fix step by step, a loose starter, boiled, and nothing wrong once she runs.
- `--fault=stop|fuel|water|batteries|abandoned`: she is found with that fault (healthy otherwise).
- `--open=bonnetLeft,fuelCap,...` opens those at the start; `--bayview=x,y,z,yaw,pitch` puts the
  desktop's eye in her own frame, for pictures.
- Pictures in this container are taken with `--rendering-driver opengl3`: the Vulkan software
  renderer stalled on a shader compile here.

## Cost

Ten more meshes on the driven truck (one draw call each, about 3k triangles in all), and the
readouts: the bowl's glass and rim always (2 calls, the glass see-through), the rest only while
there is something to see. The whole truck's model is lighter than the worn one was (98k
triangles exported, from 140k: the worn one's dents and rust holes cut her faces finer).

Step 2: the mat and its seven things, one draw call each (8 in all, fewer than 1k triangles), the
ring one more while a thing is held.

Step 3: the three parts one draw call each (about 220 triangles; they were in her body before), the
bolts' heads one (10 hexagons), a loose part one each, the pale copy one while held.

## Not yet

- More parts off: the register has every panel, wheel, the engine and gearbox (the crane's); only
  the three above are drawn apart so far. A part off is the truck's in the model; it is not yet a
  thing that can go on another truck of her kind in play (the model allows it).
- Heavy parts in two hands (the web game drags one held in one hand); the screwdriver's screws.

- The bonnet's fold about its centre hinge (the web game folds each half up over the engine).
- The tools' own models (the web game's), and the drain pan, the starting spray and the rest.
- Sounds of pouring.
- The fuel and drain sounds (the primer's thunk, the bleed screw's spit, the stop lever's squeal):
  the model emits them (`prime`, `spit`, `squeal`); nothing plays them yet.
