# Stage 1: prove the Quest

The first stage of the Godot port (the web repository's `docs/GODOT_PORT.md`): before any of
the game is ported, show that Godot draws a scene as heavy as the game's own on a Quest 3 at
72 Hz, with room to spare, and that every push builds something to put on the headset.

Nothing of the game's simulation is ported here. The scene is built from data exported from the
web game, so it is the same place and the same truck.

## What is in the scene

| Piece | What | Cost (desktop measure, from fixed views) |
|---|---|---|
| Ground | 1 km of the Rubicon (around the start) on a 1 m grid in 128 m tiles; each tile draws at 1, 2, 4 or 8 m by its distance (`lodDistances`), with skirts over the cracks; 4 km round it at 16 m | 1 draw call per tile in view, about 30 |
| Colour | per vertex (grass, track, rock by slope, wet by softness) times one tiling detail picture read at two scales | 2 texture reads a pixel |
| Trees | the place's 6,872 trees within 2 km, as one instanced pine, one MultiMesh per 256 m square, none beyond 650 m | 1 draw call per square in range |
| Trucks | seven Rangers (the web game's model, 246 parts, 121k triangles) merged in Godot: all plain parts' colours baked into the vertices under one material, textured parts by material | a few draw calls each |
| Sky and light | procedural sky, depth fog, one sun; sun shadows on PC only (`questShadows` false) | |

All the numbers are in `data/stage1.json`.

## Headset settings

OpenXR on the Vulkan Mobile renderer, which draws both eyes in one pass (multiview: the web
game draws everything twice). Fixed foveation level 3 with dynamic foveation, 2x MSAA, render
scale 1.0, 72 Hz asked of the headset when the session starts (`refreshRate`).

## The readout and the bench drive

The readout hangs low in front of you in the headset (top left on a desktop): frame rate,
mean and worst frame time over the last half second, late frames a second (longer than 1.5
frames at the headset's rate), CPU and GPU time of the frame, draw calls, triangles, objects.

The bench drive (right trigger or A in the headset, B on a desktop) carries you along the
trail at 25 km/h at cab height for 60 s and records every frame. Its result stays on the
readout and goes to the log (`adb logcat -s godot`) and to `bench.txt` in the app's data
folder. On a desktop: `DeadIron -- --bench` runs it and quits.

## Pictures without a screen

`scripts/capture.sh OUT_DIR [start truck trail overview]` takes named pictures with Mesa's
software Vulkan under Xvfb. Their frame rates mean nothing (software rendering).

## Building

On every push GitHub Actions (`.github/workflows/build.yml`) builds the Quest APK (Gradle
build with the Godot OpenXR Vendors plugin's Meta loader, fetched by `tools/fetch_addons.sh`),
a Windows build and a Linux build, kept 14 days as the run's artifacts.

To get builds onto the headset without a cable, the workflow uploads the APK to the app's
ALPHA release channel when these repository secrets are set:

- `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_USER`, `ANDROID_KEYSTORE_PASSWORD`: the signing
  key (the same key for ever, or the headset refuses the update).
- `META_APP_ID`, `META_APP_SECRET`: the app on the Meta developer dashboard.

Until then, a build is sideloaded: download `quest-apk` from the run, then install it with
Meta Quest Developer Hub (or `adb install -r DeadIron.apk`). It shows under Unknown Sources.

## Getting the data again

`tools/export/` runs against a checkout of the web game:

- `terrain.test.ts`: a vitest file (run with a config whose root is the web repository and
  `EXPORT_OUT=... CX=-3500 CZ=2650`) that writes `data/rubicon/`.
- `truck.cjs`: a Playwright script that loads the web game (dev server on :5173) and writes the
  Ranger, in her parts, as `ranger.glb`.

## Not yet

- The cel look, water, mud, tyre squash, sound: later stages.
- Trees are one pine; far trees are not drawn (no impostors yet).
- Measured only on a desktop's software renderer so far: the Quest's numbers are David's first
  test.
