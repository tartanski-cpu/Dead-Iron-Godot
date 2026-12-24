# Getting into any free truck

David, 24 Dec 2026: "you should be able to get into any truck that is free, just as you could on the original game."

## What you can do

- Walk up to any truck and get in as you do your own: **F** on desktop, **Y** on the controller or in the headset. That is
  the barn's second truck, every rumoured wreck, and any other kind stood on a place (Ranger, Scout, Laird, Brock, Drover).
- Everything on her is worked as on the first: cab controls, engine bay, bolts and parts, winch hook, strap and rope, sound.
  Tools and parts in your hands come with you from one truck to another.
- Leave her running and she goes on running, heard and seen; go back to her when you like.
- A seat somebody is in is refused, so are a trailer and a cab that is tipped; the readout says why.
- A wreck is as she was found: she may need fixing, or a tow, before she goes anywhere.
- The save (one a map) keeps the other trucks and which one you were sitting in. Older saves still load.

## How it is built (`scripts/TruckRig.cs`)

- A **rig** is one truck drawn whole and worked by hand. The **focus** is the rig you are at: the one you sit in; else the
  one whose hook, or a control of hers, is in your hand; else the nearest by her body within `focusWithin`. Another takes
  over only when `focusMargin` nearer. (The web game's margin is 1 m; between two parked in the barn that left you at the
  wrong one, so here it is 0.25 m.)
- Everything in `Drive` that says "her" (`_t`, `_body`, `_controls`...) is the focus rig's own.
- The other trucks are drawn as one still shape each (`scripts/OtherTrucks.cs`), but for one left with something that shape
  cannot show (running, a panel open, her hook out), which goes on being drawn whole within `rigWithin`.
- Every rig is made while the place loads, not as you walk up: 0.15 to 0.3 s each on a PC, about 10 MB of picture memory.
- The numbers are in `data/stage1.json`.

## Cost

A wreck drawn whole and not still, standing by her: 0 to 5 draw calls more in the pictures' own views, 40,000 to 135,000
triangles more; only the truck you are at, and one left running or open near by. Not measured on the headset.

## Check

`--boardcheck[=dir]` with `--place=saddell --rumourseed=20261222`: every truck got into by the player's own key, the second
started, driven and left running. `--fakexr` for the headset's button; `--save`, then `--resume`, for the saved seat. It
stands a Brock and a Drover on level ground by the barn, for the check only.
