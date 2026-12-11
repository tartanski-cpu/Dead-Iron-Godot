using System.Collections.Generic;
using System.Text.Json;

namespace DeadIron.Sound;

/// <summary>
/// The sound's numbers: `audio` in data/sim/config.json, the web game's CONFIG.audio as it is
/// (only the parts the engine's sound reads are typed here). Tune there, not in code.
/// </summary>
public sealed class SoundConfig
{
    public double range = 250, latency = 0.06;
    public EngineAudio engine;
    public Layers layers;

    public sealed class LoopDef { public string name; public double rpm, gain; }
    public sealed class Rate { public double min, max; }
    public sealed class HighFade { public double from, to, keep; }
    public sealed class LoadDef { public double gain, curve, rpm, follow; }
    public sealed class Tone { public double light, full; }
    public sealed class Bass { public double hz, db; }
    public sealed class Starter { public double rpm, minRate, maxRate, gain; }
    public sealed class Exhaust { public double down, run, bore; public double[] silencer; public string outlet; public double banks, clatter; }
    public sealed class PipesDef
    {
        public bool on;
        public double gain, loops, roar, pipe, turbo, miss;
        public Dictionary<string, double> size;
        public string @ref;
        public Dictionary<string, Exhaust> exhaust;
    }
    public sealed class EngineAudio
    {
        public double volume, light, motored, gearClunk, missDip;
        public LoopDef[] loops;
        public Rate rate;
        public HighFade highFade;
        public LoadDef load;
        public Tone tone;
        public Bass bass;
        public Starter starter;
        public PipesDef pipes;
    }
    public sealed class Whine { public double gain, teeth; }
    public sealed class Fan { public double gain, from, full; }
    public sealed class Layers { public Whine whine; public Fan fan; public double rattle; }

    /// <summary>The mixer's default levels (the web game's audio/mixer.ts DEFAULTS): master 0.9, engine bus 0.9.</summary>
    public double master = 0.9, engineBus = 0.9;

    public static SoundConfig FromConfigJson(string configJson)
    {
        using var doc = JsonDocument.Parse(configJson);
        var opts = new JsonSerializerOptions { IncludeFields = true };
        return doc.RootElement.GetProperty("audio").Deserialize<SoundConfig>(opts);
    }
}
