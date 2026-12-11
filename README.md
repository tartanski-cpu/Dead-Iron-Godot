# Dead Iron (Godot)

Find a dead truck, work out why it won't start, fix it by hand, drive it through mud. The Godot
4 version of the browser game, for a standalone Meta Quest 3 and PC.

**Now: stage 2, the truck model.** One square of the Rubicon Trail, its trees, and seven
Rangers along the trail; the first can be driven, on the web game's own vehicle model ported to
C# (`sim/`). A frame-rate readout and a 60-second bench drive. See `docs/STAGE2.md` (and
`docs/STAGE1.md` for the scene and the Quest's numbers).

## Controls

Headset: left stick walks, right stick turns, right trigger (or A) starts the bench drive.
Y gets in and out of the truck; in the seat X starts her (hold), A / B change gear, right
trigger accelerates, left trigger brakes, left stick steers, left grip is the handbrake, right
stick click low range and four-wheel drive, left stick click the diff lock.

Desktop: click to look with the mouse (Esc lets go), WASD to walk, Shift to run, J to fly
(Space up, C down), B for the bench drive, H hides the readout. F at her driver's door gets in;
in the seat I master switch, E starter (hold), Space handbrake, Shift / C gears, W / S / A / D
drive, R range, T four-wheel drive, K diff lock, O stop knob, V view from behind, F out.

## Builds

Every push builds the Quest APK, Windows and Linux (GitHub Actions, the run's artifacts).
