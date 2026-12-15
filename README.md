# Dead Iron (Godot)

Find a dead truck, work out why it won't start, fix it by hand, drive it through mud. The Godot
4 version of the browser game, for a standalone Meta Quest 3 and PC.

**Now: stage 2, the truck model.** One square of the Rubicon Trail, its trees, and seven
Rangers along the trail; the first can be driven, on the web game's own vehicle model ported to
C# (`sim/`). A frame-rate readout and a 60-second bench drive. See `docs/STAGE2.md` (and
`docs/STAGE1.md` for the scene and the Quest's numbers).

## Controls

Headset: left stick walks, right stick turns, right trigger (or A) starts the bench drive.
Y (or X) gets in and out of the truck. In the seat her controls are worked by hand, as in the
web game: the grip takes the wheel, the gear stick or a lever; the trigger presses a switch you
touch (or point at, with the trigger let go: a pale blue beam shows). Right trigger
accelerates, left trigger brakes, the right stick steers, A is the handbrake; the left stick
turns you in the seat and its click puts you back on her driver's eyes.

Desktop: click to look with the mouse (Esc lets go), WASD to walk, Shift to run, J to fly
(Space up, C down), B for the bench drive, H hides the readout. F at her driver's door gets in;
in the seat the middle of the screen picks a control: click a switch (hold the starter), or
click a lever or the wheel to put your hand on it and move the mouse to work it (right button
held: look round; click again or Q lets go). The keys still drive: I master switch, E starter
(hold), Space handbrake, Shift / C gears, W / S / A / D drive, R range, T four-wheel drive, K
diff lock, O stop knob, V view from behind, F out.

Your map and compass: M holds the paper map up (a red arrow is you), K the hand compass (on foot).
In the headset, grip with a hand reached over your shoulder for the map, at your belt for the compass;
let go to put it away. G (on foot) rolls your map out as a table in front of you: the mouse wheel zooms
where you look, - / + / ROLL UP on its edge. In the headset, the trigger of the hand holding the map lays it
out; grip the sheet to drag it, trigger a button to press it.

## Builds

Every push builds the Quest APK, Windows and Linux (GitHub Actions, the run's artifacts).
