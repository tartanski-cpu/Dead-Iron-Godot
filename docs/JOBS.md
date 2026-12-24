# Heavy recovery jobs

David, 22 Dec 2026: recovery work in the way of Ice Road Truckers: a truck over on her side, or rolled off the road, that
needs the wrecker. This is the design; the numbers are in `data/jobs.json`.

## How it plays

1. A **call** comes. The first is in your notebook when the game starts; the next come over channel 16, as the radio's tips do.
   Unlike a tip, a driver knows where the truck is: the map has a ring on the exact spot, and the dash GPS too.
2. Drive out. Each map has a **Wetherby Drover** (the rotator) standing in the barn's first bay
   (unless you start in one). Any truck may be used.
3. The casualty is real in the model, lying where the ground lets her lie. Two sorts:
   - **on her side** by the road, within the boom's reach;
   - **down the bank**, over the edge below the road, to be stood up and wound back up.
4. **Pay** in two parts: when she stands on her own wheels on the road, and when she is at the barn. Nothing is timed.
   Tow her, carry her on the hook, or get in and drive her: some start, some do not.
5. The notebook (desktop `.`, the headset's breast pocket) keeps the jobs on a page of its own (`.` again, or the trigger): where each is, what each pays and what you have earned. The next call comes some minutes of listening later.

Nothing is scripted: "up", "on the road" and "home" are read from how she stands in the model.

## Where the casualties lie

`data/places/<id>/jobs.json`, worked out from each map's own ground by `tests/Golden -- --jobsites` (no Godot needed):
it drives the Drover along the road from the barn in the model and keeps a spot only if

- the rotator can stand there (the road near level along and across, no fallen tree or steep pitch on the way from the barn);
- the ground beside it is clear of trees, boulders and water, and slopes little enough for a truck to lie there;
- each kind of truck put down there **settles and stays over** in the model;
- the rotator, worked through her own intents in the model, **stands that truck up and gets it back to the road's edge**.

So no job is dealt that cannot be done, and nothing is put on the trail itself.

117 spots on 10 maps, the lorry's 22 among them: alpine 3, climies 9, etive 11, fogo 20, paul 14, rubicon 13, saddell 5, santoantao 18, savalleys 20, yungas 4. A new or re-baked map needs `--jobsites <place>` run again, then `--jobsites --lorries <place>`, then
`--jobsites --prove` (every spot proved once more from the file, those that fail struck out).

What the proof taught, and works in the game too: hook the uppermost roof edge and wind in to stand her up; then the sling,
with the boom's head only as far out as she can be held, and wind in: she drags in under the head, then lifts. Hauling by
one end or one lug tips her over again.

A casualty's handbrake is off while anything is fast to her, so she drags up on free wheels; once she has hung clear in the
slings for a second it goes on and stays on till she is let go (`Rumours.Tow`). Without that a lorry set down on a slope rolled away.

## How it is made

| What | Where |
| --- | --- |
| Numbers: pay, how many, the waits, the kinds | `data/jobs.json` |
| Dealing, calls, what counts as done, pay | `sim/Jobs.cs` (plain data in, no Godot) |
| Spots and the proof of each | `tests/Golden/JobSites.cs` |
| The rules checked | `tests/Golden -- --jobs` |
| In the world, notebook, marks, sound, saving | `scripts/JobWorld.cs`, `Notebook.cs`, `MapMarks.cs`, `GameSave.cs` |
| Played through, with pictures | `--jobcheck[=dir]` |

A casualty is a truck in the model with `wreck = "job"`: asleep until you come within 120 m, drawn within 450 m, as the
rumoured wrecks are. Once paid for in full her owner has her back: she is gone when the game is next loaded, and a new
job takes her place then.

## Stages

1. **This one:** the loop above with the trucks this game has (Ranger, Scout, Laird, Brock), first pay.
2. **Built:** a lorry to recover, the Lomond Carrier: 9.5 t and 10.6 m long. She is in the start menu's trucks too. She has spots of
   her own (`--jobsites --lorries`): 22 on 7 maps, up to 5 m down a bank; none found on Saddell, the Alpine Loop or the Yungas, where
   there is no verge or bank with room for her that the rotator can stand above. One of the first three jobs is hers where the map has a spot.
   Hung clear, she can be held no further out than about 4.7 m (0.8 of the rotator's cut-out), so she is dragged up the bank under the
   boom's head before she lifts. Not yet: a load on her, a truck on her deck (her ramps stay folded), a semi.
3. Harder places: on her roof, in a burn, across the road, two trucks at once. Snatch blocks and recovery straps (docs/ROTATOR.md stage 2).
4. Something to spend the money on: the web game's shop board.

## Checks

- `cd tests/Golden && dotnet run -- --jobs`: the dealing on every map, calls, lying still, one job proved, paid once, saved, replaced.
- `--place=savalleys --jobseed=7 --rumourseed=20261222 --jobcheck[=dir]` in the game: calls, notebook, map, GPS, and a Scout 4 m
  down a bank righted, lifted, set on the road and paid for. `--save`, then the same with `--resume`: what a save brings back.
  `--place=santoantao --jobseed=1 --jobkind=carrier` plays the lorry's; `--jobsling` plays only
  the slings of either, the truck already on her wheels. She turns as she hangs, so she may need slinging twice; set down with
  her tail on the rotator's own deck she is not on her wheels, and not paid for.
  The check puts the Drover on the spot; `--jobsites` is what drives her there.

## Cost

Each job is another truck in the world, drawn and stepped only when near (as the wrecks are). On a PC here a truck takes
0.2 to 0.3 s more at loading, four or five in all. On screen with the rotator and the casualty both close: 301 draw
calls and 1.03 million triangles in all (`--jobcheck`, desktop renderer). The Quest has not been measured.

With the lorry: 310 draw calls, 919 thousand triangles.

Not modelled: the hung truck against the boom itself (she can swing through it).
