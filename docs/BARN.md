# The barn and workshop

The web game's home base (its `world/barnPlan.ts`, `view/sceneryView.ts`, `view/barnLights.ts`,
`world/pit.ts`, `sim/gantry.ts`...), ported in stages, the smallest testable piece first. The barn is
the same building on every map; each map's place file says where it stands (`barn`: x, z, yaw).

## How it is made

- **Exported whole from the web game**: `node tools/export/barn.cjs` (the web game's dev server
  running) writes `data/barn/barn.glb` and `data/barn/barn.json`. Everything the web game draws under
  the barn's roof, in the barn's own frame (x across, +z to the back wall, the open front at
  -depth / 2, floor y 0): the building, racks and stock, signs and tags, bench, washer, board, radio,
  maps, photo wall, work stands, battens and the overhead crane. What moves is named apart
  (`gantryBridge`, `gantryTrolley`, `gantryHook`, `gantryWires`, `gantryPendant`, `tubes`, `rocker`);
  the rest is `static_<k>`. `barn.json` holds the web game's numbers for it (`made.barn`, the pit,
  `barnLights`, the crane's runway and pendant, the start, the bench, the bays, the wall sockets).
- **Drawn** by `scripts/Barn.cs`: what stands still merged by material (`TruckMerge`) into one mesh,
  drawn from both sides as the web game draws it. **16 surfaces (draw calls with all of it in view),
  14,228 triangles.** The old plain shed in `PlaceThings.cs` is drawn only where no barn is exported.

## Stages

| Stage | What | State |
|---|---|---|
| B1 | The barn on every map, solid back and side walls (trucks: posts 0.5 m apart, as the web game's; feet: `Barn.KeepOut`), a game starting in it (her in the third bay nose out, you by the bench), the lights and their switch | built |
| B2 | The inspection pit: the ground's drawing cut at its mouth, feet and wheels dropping into it (the web game's `groundHeight` with `pitDrop`), its steps, kept in it | built (`sim/Pit.cs` = web `world/pit.ts`; `PlaceGround.Height` reads it, so wheels and feet drop in; the ground shaders discard at its mouth (`pit_at`, `pit_rect`); `--barncheck` tests floor, treads, kept in) |
| B3 | The overhead crane worked from its pendant (port `sim/gantry.ts` with golden traces; desktop arrow keys and Page Up/Down, VR the pendant in hand) | built: `sim/Gantry.cs` (= web `sim/gantry.ts` for trucks on the lifting beam; the wire's pull in `Vehicle.cs` as the web's `stepTruck`); new golden `gantry-lift` recorded from the web game (a Ranger hooked, lifted, carried, set down: agrees exactly); drawn and worked by `scripts/BarnCrane.cs` (5 draw calls, as the web's). Not yet: the hook on an engine's or gearbox's lifting eye and loose parts on it (wait for loose parts) |
| B4 | The shelves: take a thing off and it is yours (the web game's `SHELF_STOCK`, `Items.cs`); the bench's things on the bench; the toolkit and repair kit boxes | started: in the barn the toolkit's cans, booster pack and batteries stand on the bench where the web game stands them (barn.json `homes`, exported `item-<kind>` meshes left out of the still mesh), the spanner and penetrating oil at its ends; no mat. Planks off the rack (below). Not yet: the rest of the recovery kit and the supplies, the tool boxes, loose parts |
| B5 | Power: the wall sockets, the generator, the welder, grinder and washer | |
| B6 | The board (the shop: trucks, parts, money) and the map table | |
| B7 | The barn radio and its tips, the photo wall, the workshop sheets; the Kelso engine crane (a truck kind) | |

## B1 details

- **Start**: `data/stage1.json` `startAt` (`barn` or `trail`); `--start=` wins. The test drives
  (`--autodrive`, `--along`, `--chase`, `--bench`) keep the trail's start.
- **Lights**: the switch is on the left side wall by the open front, 1.05 m up. Desktop: look at it
  within 2.4 m and press E or click. VR: put a hand on it and pull the trigger. The light is four of
  Godot's omni lights under the battens (`barnLamp*` in `data/stage1.json`), no shadows, hidden while
  off so they cost nothing then. On the Quest's Mobile renderer a light is worked out only for what
  lies in its range (here only the barn and what stands in it), all in the same pass: no draw calls
  more. The tubes glow while on.
- **The ground's soil patch** (`DeformPatch`) is let down 0.2 m under the slab within the walls
  (`DeformPatch.Sunk`): drawing only.
- **Checks**: `--barncheck` (walls from inside and out, the open front, walking along a wall, the
  switch by the look) prints `BARN CHECK PASS`. Pictures: `--barnview=x,y,z,yaw,pitch` puts the eye
  in the barn's frame (degrees; yaw 0 looks out of the open front), `--barnlights` switches them on.
- **Not yet**: nothing on the shelves or bench can be taken; the board, maps and radio are pictures;
  the crane stands still; the pit's mouth shows the floor's hole with the ground in it.

## B3: the overhead crane

- Model: `sim/Gantry.cs`, the web game's `sim/gantry.ts` line for line for what the port has: the bridge, trolley and hoist motors (eased, stopped at the ends of their travel), the overload cut-out, the pendant taken and let go, the latch on a truck's lifting beam (over her centre of mass, `beam` m over her highest point), let off only once she bears `release` of her weight. `Simulation.gantry` (null without a barn) is stepped before the trucks; a truck on the hook is `TruckState.slung`, pulled in each small step by `Vehicle.cs` exactly as the web's `stepTruck`.
- Golden trace `tests/golden/gantry-lift.json`: recorded in the web game with a barn stood on the proving yard (scenario key `barn`, its floor at 0; the web harness change is in project files `godot-barn/web-gantry-golden.patch`). Agrees to the last digit.
- Drawn: `scripts/BarnCrane.cs`. The bridge, trolley, hook block and pendant are the exported meshes, moved by how far the crane has gone from its start (`CONFIG.gantry.start`); the rope, beam and slings one multimesh of six cylinders. 5 draw calls, a few hundred triangles.
- Worked: desktop, look at the pendant on the back wall's middle column and click (or E); then the arrow keys run the crane as you look, Page Up / = winds up, Page Down / - lets down, click latches or unhooks, Q hangs it back. VR: grip it; that hand's stick runs the crane, B/Y up, A/X down, trigger the latch; let go of the grip and it goes home. That hand's stick no longer walks or turns while it holds the pendant.
- `--gantrydemo`: for pictures, the crane put over her beam, the hook let down until it reaches, latched, wound in eight seconds.
- Not yet: the hook on an engine's or gearbox's lifting eye and a loose part hung on it (need loose parts, B4); the crane's recorded sounds (motors, brakes, latch).

## B4: planks off the rack

- Model: `sim/Planks.cs`, the web game's `sim/kit.ts` planks line for line (`plankLines`, `plankTop`, `stepKit`'s settling and cracking; `kitFromShelf`/`kitToShelf`, `takeKit`, `layKit` without the money). `Simulation.kit` (the web's `WorldState.kit`); intents `kitNew`, `kitShelf`, `kitTake`, `kitLay`. `Vehicle.cs` reads a plank's top under a wheel (the web's `underWheel`): firm wood, its own grip, no digging, the plank feeling the load. Numbers `CONFIG.kit.plank` (data/sim/config.json).
- Golden trace `tests/golden/planks-mud.json`: the Ranger driven into lane A's mud over four planks laid at the start (scenario key `planks`; web harness change in project files `godot-barn/web-planks-golden.patch`). Agrees; on the planks she gets 7 m further than in `mud-rear-drive` before bogging.
- Worked: `scripts/BarnKit.cs`. The rack at the left end of the back shelves never runs out. Desktop: look at it and click (or E) to take a plank; carried, a pale plank shows where it will lie along your look, click lays it; within 1.3 m of a wheel it is wedged against the tyre in line with her (the web's). Look at a laid plank and click to take it up. Q: back on the rack if by it, else at your feet. VR: grip by the rack to take one, let go to lay it where your hand is, along your hand (wedged near a wheel the same way), by the rack back on it; grip a laid plank to take it up.
- Drawn: every plank one multimesh (1 draw call, 12 triangles each), the pale plank 1 more while shown. A broken plank is no longer drawn (the web game draws its halves).
- `--plankdemo=carry` (a plank in hand) and `--plankdemo=drive` (two wedged before her front wheels, her driven up onto them) for pictures.
- Not yet: drive-up ramps, the shovel, straps, ropes and the rest of the kit; planks stowed on a truck; a crack sound.

