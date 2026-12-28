# CLAUDE.md

Dead Iron in Godot 4 (C#), for a standalone Meta Quest 3 and PC. The port of the browser game
in `tartanski-cpu/Dead-Iron` (its `docs/GODOT_PORT.md` is the plan). Read `docs/STAGE1.md`
`docs/STAGE2.md`, `docs/DEFORM.md` (the ground that gives: `sim/Soil.cs`, `data/deform.json`) and `docs/ENGINES.md` (stage 5, find and fix: her engine bay worked by hand) and `docs/WATER.md` (water, wading, bow wave and spray: `sim/Water.cs`, `data/water.json`) for where it stands.
`docs/MENU.md`: the start menu the game opens on (`scripts/menu/`, `data/maps.json`).
`docs/CEL.md`: the cheap cel look, a Picture setting (`scripts/Cel.cs`: bands on every material, an ink outline on trucks and barn).
`docs/BARN.md`: the barn and workshop (`scripts/Barn.cs`, `data/barn/`, exported by `tools/export/barn.cjs`), its stages.
`docs/ANYTRUCK.md`: getting into any free truck (`scripts/TruckRig.cs`: a rig a truck, the focus is the one you are at).
`docs/RUMOURS.md`: the radio's tips, the rumoured wrecks and barn finds, the notebook (`sim/Rumours.cs`, `scripts/RumourWorld.cs`, `data/rumours.json`).
`docs/ROTATOR.md`: the Drover as a rotator (`data/sim/refits/drover.json` over her pack; `TruckState.lines`; `scripts/RotatorRig.cs`, `RotatorRemote.cs`).
`docs/TREES.md`: grown trees and the clear sky from Flowduro, on Saddell so far (`scripts/TreeField.cs`, `data/trees.json`, `data/look.json`).
`docs/JOBS.md`: heavy recovery jobs: calls, spots off the real roads proved in the model, pay (`sim/Jobs.cs`, `scripts/JobWorld.cs`, `data/jobs.json`, `data/places/<id>/jobs.json`).
`docs/RESTORE.md`: taking a truck to bits and restoring her: skins with every part apart, bolts, metalwork, engine by crane, washer and kits, order board (`sim/Loose.cs`, `Restore.cs`, `Hoist.cs`, `Workshop.cs`, `Shop.cs`; `scripts/TruckSkin.cs`, `Toolkit.cs`, `PartHands.cs`, `ShopBoard.cs`); checks `--restorecheck=<plan>,<dir>`.
`docs/TRUCK_LOOK.md`: how the trucks are drawn (scanned paint, rust, steel, what each tool leaves; `scripts/SkinLook.cs`, `shaders/truck_rich.gdshaderinc`; run `tools/export/skin_shade.py` after a new skin). The owner is moving away from the cel look (28 Dec 2026): do not build on it.

- **The owner is a naval architect and doesn't write code.** Engineering terms are welcome;
  explain everything else in plain words. He tests in the headset and on desktop.
- Godot 4.7.2 .NET, Vulkan Mobile renderer, OpenXR (multiview). C# targets net9.0 (the Android
  export template's). The Quest export is a Gradle build with the Godot OpenXR Vendors plugin,
  fetched by `tools/fetch_addons.sh` (pinned, not in the repo). Keep `xr/openxr/foveation_with_subsampled_images`
  OFF in `project.godot`: on (4.7's default) the Quest showed one flat grey picture once its dynamic foveation rose
  under a map's load (Godot issue 123406, fixed in 4.8: the viewport's VRS mode is not XR, so the game draws full size
  pictures that the headset then read as squeezed ones). `--sub` and `--fovfixed=N` (`scripts/Diag.cs`) test it.
- **The scene is built from data.** `data/stage1.json` holds the tuning numbers; place data
  and models are exported from the web game (`tools/export/`). Nothing hand-placed in scenes.
- **72 Hz on the Quest is the bar.** Say what a change costs in draw calls and triangles.
  The readout and the bench drive (`Bench.cs`) are the measure; never claim a Quest frame rate
  that wasn't measured on the headset.
- **Keep the desktop path working**: everything playable with mouse and keys.
- **The vehicle model is `sim/`, a plain C# library ported line for line from the web game's
  `src/sim`** (names kept). Any change to it must keep `cd tests/Golden && dotnet run` agreeing
  with the web game's golden traces (`tests/golden/`); a new trace comes from the web repo's
  `npm run golden`.
- **The engine's sound is the web game's, node for node** (`sound/`, `docs/SOUND.md`): change it only with
  `tests/Sound` and `tools/audio/compare.py` still agreeing with the web game's renders.
- Verify before reporting: `dotnet build`, then `scripts/capture.sh` for pictures (Xvfb and
  Mesa's software Vulkan: `apt-get install mesa-vulkan-drivers`), and look at them.
- Original designs only: no real maker's name or badge on any vehicle.
- Ask before adding a dependency or changing CI. Never put a model name or id in commits,
  code or docs.
