using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DeadIron.Golden;
using DeadIron.Sim;
using DeadIron.Sound;

namespace DeadIron.SoundTest;

/// <summary>
/// The engine's sound for a golden scenario, rendered offline as the web game's scripts/port/engineAudio.mjs
/// renders its references: the scenario stepped through the model (sim/), the sound (sound/) updated every
/// 1/60 s as a frame would, heard from 6 m off her left side with ears at 1.7 m facing her (`--inside`: from her
/// driver's seat). Writes `<out>/<id>[-inside].wav` (48 kHz, 16-bit stereo) for comparing with the web's by ear
/// and by tools/audio/compare.py; and says how long the sound took to make against the time it lasts.
///
///   cd tests/Sound && dotnet run -c Release -- OUT_DIR [scenario ids...] [--inside] [--gears]
///
/// (`--gears` plays the gear lever's clunks too: the web's references were made without the world's events.)
/// </summary>
public static class Program
{
    const double DT = 1.0 / 60;
    const int RATE = 48000;
    /// <summary>0 the engine alone (the references); 1 the engine and the rest of her (`--ground`); 2 the rest of her alone (`--ground-only`).</summary>
    static int chassisMode;
    static SteeringSound.Settings steeringSettings;
    /// <summary>--turns: the engine start with her wheel turned standing still (for the steering's sound).</summary>
    static bool Turns;

    public static int Main(string[] args)
    {
        string root = FindRoot();
        Data.Load(Path.Combine(root, "data/sim"));
        var config = SoundConfig.FromConfigJson(File.ReadAllText(Path.Combine(root, "data/sim/config.json")));
        var recs = new Dictionary<string, Recording>();
        foreach (var (name, _) in EngineSound.LOOPS) recs[name] = Recording.FromPcm16(File.ReadAllBytes(Path.Combine(root, "data/audio", name + ".pcm16")), 48000);
        recs["steering"] = Recording.FromPcm16(File.ReadAllBytes(Path.Combine(root, "data/audio/steering.pcm16")), 48000);
        steeringSettings = SteeringSound.FromJson(File.ReadAllText(Path.Combine(root, "data/sound.json")));
        foreach (var name in EngineSound.SHOTS) recs[name] = Recording.FromPcm16(File.ReadAllBytes(Path.Combine(root, "data/audio", name + ".pcm16")), 48000);
        var ground = Proving.Load(Path.Combine(root, "data/proving"));
        var plain = args.Where(a => !a.StartsWith("--")).ToList();
        string outDir = plain.Count > 0 ? plain[0] : "sound-out";
        var ids = plain.Skip(1).ToList();
        if (ids.Count == 0) ids = new() { "engine-start", "straight-ranger" };
        bool inside = args.Contains("--inside"), gears = args.Contains("--gears"), steering = args.Contains("--steering");
        chassisMode = args.Contains("--ground-only") ? 2 : args.Contains("--ground") ? 1 : 0;
        Directory.CreateDirectory(outDir);
        Turns = args.Contains("--turns");
        foreach (var id in ids)
        {
            var sc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "tests/golden", id + ".json"))).RootElement.GetProperty("scenario");
            Render(sc, ground, config, recs, Path.Combine(outDir, $"{id}{(chassisMode == 2 ? "-ground" : chassisMode == 1 ? "-all" : "")}{(inside ? "-inside" : "")}.wav"), inside, gears, steering);
        }
        return 0;
    }

    static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "project.godot"))) d = d.Parent;
        return d?.FullName ?? throw new Exception("project.godot not found");
    }

    static void Render(JsonElement sc, GridGround ground, SoundConfig config, Dictionary<string, Recording> recs, string path, bool inside, bool gears, bool steering)
    {
        string kind = sc.GetProperty("kind").GetString();
        var at = sc.GetProperty("at").EnumerateArray().Select(e => e.GetDouble()).ToArray();
        double seconds = sc.GetProperty("seconds").GetDouble();
        var steps = sc.GetProperty("steps").EnumerateArray().Select(e => new
        {
            at = e.GetProperty("at").GetDouble(),
            intent = new Intent
            {
                playerId = "p1", targetId = "truck-1", control = e.GetProperty("control").GetString(),
                value = e.TryGetProperty("value", out var v) ? v.GetDouble() : 0,
                args = e.TryGetProperty("args", out var a) ? a.EnumerateArray().Select(x => x.GetDouble()).ToArray() : null,
                @ref = e.TryGetProperty("ref", out var r) ? r.GetString() : null,
            },
        }).ToList();
        if (Turns) // Her wheel turned standing still: lock to lock and back at a hand's pace, then quickly, then slowly.
        {
            void Sweep(double from, double to, double start, double secs)
            {
                for (double u = 0; u <= secs + 1e-9; u += 0.05)
                    steps.Add(new { at = start + u, intent = new Intent { playerId = "p1", targetId = "truck-1", control = "steer", value = from + (to - from) * u / secs } });
            }
            Sweep(0, -1, 3, 1.2); Sweep(-1, 1, 4.5, 2.0); Sweep(1, -1, 7, 1.0); Sweep(-1, 0, 8.5, 3.0);
        }
        steps = steps.OrderBy(s => s.at).ToList();
        var sim = new Simulation(ground);
        var t = sim.Add("truck-1", at[0], at[1], at[2], sc.TryGetProperty("condition", out var c) ? c.GetString() : "healthy", kind);
        var T = Data.SpecOf(t);
        var ears = new Listener();
        var sound = new EngineSound(config, T, kind, recs, RATE, ears);
        // (Her steering, new in the port, only with --steering: the web game's references have none.)
        if (steering) sound.steering = new SteeringSound(steeringSettings, recs["steering"], RATE);
        ChassisSound chassis = null;
        ChassisTracker tracker = null;
        ChassisConfig K = null;
        var cf = new ChassisFrame();
        if (chassisMode > 0)
        {
            string root = FindRoot();
            K = ChassisConfig.FromConfigJson(File.ReadAllText(Path.Combine(root, "data/sim/config.json")));
            Recording load(string dir, string id) => Recording.FromPcm16(File.ReadAllBytes(Path.Combine(root, "data/audio", dir, id + ".pcm16")), 48000);
            GroundProcessor.SAMPLES ??= ChassisSound.Pieces(K, File.ReadAllText(Path.Combine(root, "data/audio/chassis/creaks.json")), id => load("chassis", id), RATE);
            var rolling = new Dictionary<string, (Recording, double, double)>();
            using (var table = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "data/audio/ground/ground.json"))))
                foreach (var (use, id) in K.rolling.sets)
                {
                    if (id == null || !table.RootElement.TryGetProperty(id, out var entry) || !File.Exists(Path.Combine(root, "data/audio/ground", id + ".pcm16"))) continue;
                    var piece = entry.GetProperty("pieces")[0];
                    rolling[use] = (load("ground", id), piece[0].GetDouble(), piece[1].GetDouble());
                }
            double heft = T.mass / Data.Config.truck.mass;
            chassis = new ChassisSound(K, config, RATE, ears, Math.Min(1.9, Math.Max(0.75, Math.Cbrt(heft))), heft, 2654435761u, rolling);
            tracker = new ChassisTracker(K);
        }
        double lastTime = -1;
        int frames = (int)Math.Ceiling(seconds * RATE);
        int blocks = (frames + WebAudio.Block - 1) / WebAudio.Block;
        var L = new float[blocks * WebAudio.Block];
        var R = new float[blocks * WebAudio.Block];
        int ticks = (int)Math.Round(seconds / DT);
        int n = 0, next = 0;
        void Frame()
        {
            // The listener: 6 m off her left side, ears at 1.7 m, facing her (or in her seat), as the web's script.
            var q = t.quat;
            double yaw = Math.Atan2(-2 * (q[0] * q[2] + q[3] * q[1]), -(1 - 2 * (q[0] * q[0] + q[1] * q[1])));
            double side = inside ? 0 : 6;
            double lx = t.pos[0] - Math.Cos(yaw) * side, lz = t.pos[2] + Math.Sin(yaw) * side;
            ears.X.Set(lx); ears.Y.Set(t.pos[1] + (inside ? 1.6 : 1.7)); ears.Z.Set(lz);
            ears.FX.Set(inside ? Math.Sin(-yaw) : t.pos[0] - lx); ears.FY.Set(0); ears.FZ.Set(inside ? -Math.Cos(yaw) : t.pos[2] - lz);
            double clunk = 0;
            if (gears) foreach (var ev in sim.events) if (ev.kind == "gear") clunk = t.gear == 0 ? 0.4 : 1;
            sim.events.Clear();
            sound.Update(EngineFrame.Of(t, sim.time, clunk));
            if (chassis != null && sim.time != lastTime)
            {
                double dt = lastTime >= 0 && sim.time > lastTime ? sim.time - lastTime : 0;
                lastTime = sim.time;
                ChassisSound.Fill(cf, tracker.Update(t, dt, ground.Surface(t.pos[0], t.pos[2])), K, inside ? 1 : 0, t.pos[0], t.pos[1] + 1, t.pos[2]);
                chassis.Update(cf);
            }
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var soundWatch = new System.Diagnostics.Stopwatch();
        Frame();
        for (int b = 0; b < blocks; b++)
        {
            // Every tick due by this block's start (the web's suspend at n x DT, quantised to the block): step and sound her.
            while (n + 1 < ticks && Math.Floor((n + 1) * DT * RATE / WebAudio.Block) * WebAudio.Block <= b * WebAudio.Block)
            {
                n++;
                var due = new List<Intent>();
                while (next < steps.Count && steps[next].at <= (n - 1) * DT + 1e-9) due.Add(steps[next++].intent);
                sim.Step(due, DT);
                Frame();
            }
            soundWatch.Start();
            if (chassisMode != 2) sound.Render(L, R, b * WebAudio.Block);
            chassis?.Render(L, R, b * WebAudio.Block);
            soundWatch.Stop();
        }
        double ms = watch.Elapsed.TotalMilliseconds;
        WriteWav(path, L, R, frames);
        Console.WriteLine($"{Path.GetFileName(path)}: {seconds} s of sound, made in {ms:0} ms, the sound {soundWatch.Elapsed.TotalMilliseconds:0} ms of it ({soundWatch.Elapsed.TotalMilliseconds / seconds / 10:0.00} % of a core) · voice {sound.Mode}");
    }

    static void WriteWav(string path, float[] L, float[] R, int n)
    {
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + n * 4); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2);
        w.Write(RATE); w.Write(RATE * 4); w.Write((short)4); w.Write((short)16); w.Write("data"u8); w.Write(n * 4);
        for (int i = 0; i < n; i++)
        {
            w.Write((short)(Math.Clamp(L[i], -1, 1) * 32767));
            w.Write((short)(Math.Clamp(R[i], -1, 1) * 32767));
        }
    }
}
