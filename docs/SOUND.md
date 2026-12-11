# The engine's sound

The owner, 9 Dec 2026: "I really like the audio, especially the trucks' engines. I'd like to keep that as 1:1
as possible." So the web game's engine sound is carried across as it is, not redone: the same recordings, the
same computed pipes, the same numbers and the same graph, on the Web Audio specification's own formulas.

## What is where

| Godot | Web game | What |
|---|---|---|
| `sound/WebAudio.cs` | the browser | `setTargetAtTime`, the biquad filter (the specification's formulas: a low or high pass's Q in dB), a looped buffer source read as Chromium reads one, the equal-power panner with inverse distance |
| `sound/Pipes.cs` | `src/audio/pipesProcessor.js` | the computed exhaust, line for line (its float arrays kept as floats, its noise the same xorshift) |
| `sound/EngineSound.cs` | `src/audio/engineVoice.ts`, the engine's part of `truckAudio.ts` | the six loops crossfaded by revs, the load roar, the starter and its release, the gear clunks, the pipes over them, her gear whine, idle rattle and fan; her panner, the engine bus and master levels |
| `sound/SoundConfig.cs` | `CONFIG.audio` | the numbers, read from `data/sim/config.json` |
| `scripts/EngineAudio.cs` | `audio/spatial.ts` | the sound made on its own thread into one stereo `AudioStreamGenerator`, the game handing over her state and your ears once a frame |
| `data/audio/*.pcm16` | `public/audio/*.mp3` | the recordings, decoded by the browser itself at 48 kHz (`tools/audio/decode.cjs`), 5 MB |
| `sound/ChassisModel.cs` | `src/audio/chassisModel.ts` | what happened to her each frame: the springs' blows, the ground under her, sliding, mud, the frame's twist, the leaves' loads, the wind past her |
| `sound/GroundProcessor.cs` | `src/audio/groundProcessor.js` | line for line: the ground's dry clicks and crunch bursts, lugs, rumble, slide, mud suck, blows into her body's notes, the six friction joints that play the recorded creaks, bangs and rattles; two outputs, air and structure |
| `sound/ChassisSound.cs` | `src/audio/chassisSound.ts` + its part of `truckAudio.ts` | the tyres' recorded loops by ground (`rolling`), the cab's walls, the air and structure routes, her panners |
| `data/audio/ground/`, `data/audio/chassis/` | `public/audio/ground/`, `public/audio/chassis/` | the tyres' loops and the creaks' and knocks' pieces, decoded the same way (`decode.cjs <names>`), 14 MB |

Which voice a kind gets is the game's: a diesel the pipes over the recordings; a petrol engine with her exhaust
drawn (the Laird, the Brock) the pipes alone, the starter recorded. The pipes' revs stop at 4,000, as in the
game (the Laird and the Brock rev past it: their pitch stops rising there in both).

**New in the port: her steering heard** (owner, 11 Dec 2026; `sound/SteeringSound.cs`, `data/sound.json`
`steering`). An unassisted truck's tyres scrubbed round and her steering groaning as the wheel turns, from a CC0
recording of a tractor's wheels turned on concrete (`data/audio/CREDITS.md`; the BBC's archive was asked
about, but its licence is for personal, educational and research use only, not a game). Overlapping pieces
of the recording's turning stretches, chosen at random, as loud as the wheel turns fast, loudest standing
still, a third as loud rolling. In the cab, turned at a hand's pace standing still, about 3 dB under her idle.
`tests/Sound`: `--turns --steering` turns her wheel standing still.

The rest of her (stage 3, 11 Dec 2026) is carried too: the tyres on the ground, the springs' blows, creaks and
knocks, the wind past her. Left out of it for now: wear and grease (her joints are as new: `jointAge` 0, dry 1),
bolts out (`loose` 0), the snow's loop (no snow map), a door's opening of the cab's walls (no doors in the model
yet). Not carried yet: the brakes' squeal, the winch, the horn, the tools, the world's ambience.

## Checked against the web game

`tests/Sound` plays a golden scenario through the model and the sound, offline, heard as the web game's
`scripts/port/engineAudio.mjs` hears its references (6 m off her left side, ears at 1.7 m):

```
cd tests/Sound && dotnet run -c Release -- OUT_DIR engine-start straight-ranger [--inside] [--gears]
python3 tools/audio/compare.py WEB.wav OUT_DIR/engine-start.wav [--plot out.png]
```

11 Dec 2026, against the web game's own renders with only the engine sounding (its chassis, creaks and squeal
off): the loudness every tenth of a second within 0.4 to 0.6 dB on average (no bias: -0.04 to +0.02 dB), every
octave band from 63 Hz to 8 kHz within 0.2 dB on average, on the engine start and the Ranger, Scout, Drover and
Laird straights. Not the same samples: each loop starts at a random place in its turn and the noise differs.
The blind A/B for the owner: project files `godot-sound/ab/`.

The ground and chassis (`--ground-only`; `--ground` for both), 11 Dec 2026, against the web's ChassisSound alone
rendered the same way (a scratch copy of the reference script routing only it): loudness each second within about
1 to 2 dB (random blows and grains differ), octave bands within 1 dB on the straight, up to 3 dB in single bands on
the turn and in the mud.

The game itself, recorded by Godot's movie writer (the Ranger driving herself, `--autodrive --chase`): no gaps,
no clicks.

## Cost

One truck's engine: about 2 % of one desktop core; the ground and chassis add about 0.4 to 0.7 % (2.3 GHz Xeon), on the sound's own thread, not the frame's.
The readout's line says the share on the machine it runs on. Not yet measured on the Quest. No draw calls.
