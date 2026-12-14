# Sound credits (the engine's recordings)

The truck's engine, starter and gear lever sounds are cut from recordings in the **USC Optical
Sound Effects Library** (the Gold, Red and Sunset Editorial libraries of film sound effects),
published on the Internet Archive by the USC School of Cinematic Arts' Hugh M. Hefner Moving
Image Archive, and dedicated to the public domain under
[CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/). No credit is required; this
file is here so anyone can find the originals.

Collection: https://archive.org/details/usc-sound-effect-archive

| File here | Cut from | Item on archive.org |
|---|---|---|
| `idle.mp3` | G40-14 "Diesel Engine" | `GOLD_TAPE_40_Motors` |
| `low.mp3` | G15-20 "Caterpillar Working" | `GOLD_TAPE_15_Tanks_Bulldozers` |
| `mid.mp3` | G15-02 "Steady Army Truck" | `GOLD_TAPE_15_Tanks_Bulldozers` |
| `high.mp3` | G14-08 "Diesel Truck" | `GOLD_TAPE_14_Trucks` |
| `load.mp3` | R03-32 "Old Truck Engine Working Hard" | `Red_Library_Trucks` |
| `starter.mp3`, `starterOff.mp3` | "Large car engine tries to start; never does" | `SSE_Library_VEHICLES` |
| `gear1.mp3` to `gear4.mp3` | "Car gear shift lever" | `SSE_Library_VEHICLES` |

Here they are the same files decoded by the browser at 48 kHz (`tools/audio/decode.cjs`), as 16-bit PCM.

How they were cut (steady stretches, levelled, looped without a seam):
`tools/audio/make_loops.py` in the game's repository. How the game plays them from the engine
model: `src/audio/engineVoice.ts`.


## The steering (`steering.pcm16`, new in the Godot port)

"Tractor Steering Axle" by DannWillis: a tractor's wheels turned standing on concrete, the steering axle's
resistance. Freesound [761067](https://freesound.org/s/761067/), CC0. Levelled (its turning stretches to
-20 dB) and decoded to 48 kHz; played by `sound/SteeringSound.cs` in pieces while her wheel turns.

## The water (`water/`, new in the Godot port)

From the same USC library (CC0, archive.org `usc-sound-effect-archive`), cut by `tools/audio/make_water.py`
(steady stretches levelled to -20 dB; single splashes found by their onsets), played by `sound/WaterSound.cs`.

| File here | Cut from | Item on archive.org |
|---|---|---|
| `wash.pcm16` | G54-05 "Varied Slosh" | `GOLD_TAPE_53_54_Water` |
| `bow.pcm16` | G54-02 "Bow Wave" | `GOLD_TAPE_53_54_Water` |
| `splash.pcm16` | G54-01 "Water Splash and Splosh" (10 splashes) | `GOLD_TAPE_53_54_Water` |
| `river.pcm16` | G53-20 "River Running" | `GOLD_TAPE_53_54_Water` |
| `lap.pcm16` | G54-31 "Water Lapping" | `GOLD_TAPE_53_54_Water` |
