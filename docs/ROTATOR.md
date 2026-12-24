# The rotator: the Wetherby Drover as a heavy recovery truck

David, 24 Dec 2026: turn the Wetherby "into a proper rotator ... winches and block and tackles and all the
kind of things that you can use to recover trucks regardless of whatever angle they're at."

She was a wrecker with one hook on a 6 m jib and two legs. A rotator works a casualty with several lines at
once: one lifts, another holds back, a third drags. That is what this adds. Nothing is scripted: a truck comes
upright because the cables' pulls turn her over.

## What she has

| | Was | Now |
| --- | --- | --- |
| Boom | 4.3 m + 1.8 m | 4.6 m + two sections, 10 m full out; slews all round |
| Lines | one, 110 kN | two over the boom head (150 kN each, 60 m) and a **tail winch** low at her tail (200 kN, 60 m) |
| Tackle | none | each line rove 1, 2 or 3 parts at its hook: 2 or 3 times the pull, half or a third the speed |
| Legs | two, 0.6 m out | four, 1.5 m out, each going down until it carries its share |
| Weight | 17.5 t | 22 t |
| Hooks on to | her own tow hooks, trees, posts | also any other truck: tow hooks, sills, roof edges, four frame lugs, and lifting slings round one that stands up |
| Worked from | the box on her side | the box, or a **radio remote** carried to where you can see the casualty |

The figures are engineering estimates for a truck this size, not any maker's.

## The model

- **Her refit is data**: `data/sim/refits/drover.json`, laid over the web game's own pack when the game loads.
  The golden traces load the pack without it, so they still check the port.
- `t.winch` is line 0 (left of the boom head), as before. `t.lines` holds the others, each a `WinchState` with its own
  `lever`; `VehicleSpec.lines` says where each leaves her (`boomX` over the head, or a `fairlead`) and its ratings.
  `Winch.Step` steps any of them. An intent names its line in `Intent.line`.
- **A pull on another truck** is one entry per line in `TruckState.pulls`, so three lines on one casualty add up.
- **Tackle** (`WinchState.falls`): n parts between the winch and the hook. The hook gets n times the tension.
- **The boom's own weight** (`crane.boomMass`) moves with it, so she leans toward it and can go over with her legs in.
- **Load moment**: the pull at the boom head times its distance out from her slewing ring. Over `crane.moment` a cut-out
  stops hoisting, lowering the boom and running it out. The way back (lower the hook, boom up, boom in) always works.

## The way a casualty is righted

1. Park beside her, legs out.
2. One boom line to the roof edge or sill that is uppermost, on the side away from the way she will roll.
3. The other to the opposite side, slack, to catch her as she comes over.
4. Hoist; ease the catching line as she passes her balance point.
5. Slings on, lift, slew, set her down on the road.

## Working her

The remote hangs on her left side over the crane's buttons (`scripts/RotatorRemote.cs`); hooks are taken and put on by hand
(`scripts/HookHands.cs`: a dot at each place on a truck near you while you carry one). Her engine must be running.

| | Desktop | Controller | Headset (the hand holding it) |
| --- | --- | --- | --- |
| Take it, put it back | click; Q | A; B | grip held; let go |
| Slew, raise the boom | arrows | D-pad | stick |
| Boom out, in | Home, End | LB + D-pad up, down | trigger held + stick |
| Wind in, out | Page Up, Down | RT, LT | top, lower button |
| Next line: left, right, both, tail | L | X | press the stick |
| Tackle, 1 to 3 parts | T | LB + X | trigger held + press the stick |
| Legs out, in | O, I | LB + D-pad right, left | trigger held + top, lower button |

Drawn by `scripts/RotatorRig.cs`: the shapes from her numbers, put in place of the exported crane's; parked Drovers too.

## Stages

1. **This one:** the model, her new boom, winches and legs drawn, hooks onto other trucks, the remote.
2. Snatch blocks on the casualty and on her own tail (changing a line's direction with no tree about), recovery straps over
   a body, crane and winch sounds, her cables wound on their drums.
3. Jobs: trucks over on their sides and down banks off the real maps' roads, with pay. **Built: docs/JOBS.md.**

## Checks

`cd tests/Golden && dotnet run -- --rotator` (the model: righting, lifting, tipping with and without legs, the cut-out);
`--rotatorcheck` in the game (`--truck=drover --fault=none --start=trail --along=200`: hooks, remote, drawing; `--rotatorright` or
`--rotatorlift` for one half, so the two can run side by side). `--truck=drover --fault=none --cranecheck` works
the crane buttons on her side.

## Cost

Her boom, four legs, three lines with their hooks, and the remote hung up: 10 draw calls and 3,988 triangles, counted
in the game (about 11 calls for the old crane, legs and hook, counted by hand). A hook carried or the remote in hand
adds a call or two. The Quest's frame rate has not been measured.
