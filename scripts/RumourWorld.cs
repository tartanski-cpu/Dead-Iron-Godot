using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// The rumoured wrecks in the game (docs/RUMOURS.md): the model's side is sim/Rumours.cs; here the wrecks are
/// dealt into the world (or taken back from a saved game), their sheds built, the barn's radio and your notebook
/// kept, the call tone sounded and the tips pencilled on the maps. None of it on a place without wreck sites or a barn.
/// </summary>
public sealed class RumourWorld
{
    public readonly Rumours R;
    readonly Simulation _sim;
    readonly Drive _drive;
    readonly Place _place;
    public readonly Notebook Book;
    public readonly BarnRadio Barn;
    readonly AudioStreamPlayer _tone;
    readonly List<MapMarks> _marks = new();
    string _marked = "?";
    /// <summary>The recovery jobs, called over the same radio (scripts/JobWorld.cs), or null.</summary>
    public JobWorld Jobs;
    /// <summary>What the maps and the GPS mark: the tips, and the jobs called.</summary>
    public readonly List<Rumour> Told = new();
    /// <summary>A tip or a call has come that you have not opened your notebook on.</summary>
    public bool Unread { get; private set; }

    /// <summary>--rumourseed=N: the same wrecks each time (checks, pictures).</summary>
    public static double? Seed;

    /// <summary>For the place, or null if it has none.</summary>
    public static RumourWorld Make(Drive drive, Place place, Simulation sim, RumourState saved, List<TruckState> wrecks)
    {
        string path = place == null ? null : $"res://data/places/{place.Id}/wrecks.json";
        if (path == null || !FileAccess.FileExists(path) || !DeadIron.Barn.PoseOf(place, out var barn)) return null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var R = new Rumours(RumourConfig.FromJson(FileAccess.GetFileAsString("res://data/rumours.json")), FileAccess.GetFileAsString(path),
            barn.Origin.X + place.Ox, barn.Origin.Z + place.Oz, place.Ox, place.Oz);
        if (R.Sites.Count == 0) return null;
        // (A game's number: a saved one's own, so the wrecks not yet come to are dealt again just as they were.)
        R.NewGame(sim, saved?.seed ?? Seed ?? 1 + GD.Randi() % 1000000);
        foreach (var t in Rumours.Wrecks(sim)) WreckLook.Lose(t);
        if (saved != null)
        {
            R.S = saved;
            foreach (var t in wrecks ?? new())
                if (sim.trucks.TryGetValue(t.id, out var dealt) && dealt.spec == t.spec) { sim.trucks[t.id] = GameSave.Settled(t); sim.WakeOnce(t.id); }
        }
        var w = new RumourWorld(R, drive, place, sim);
        foreach (var t in Rumours.Wrecks(sim))
            if (t.shed != null) drive.AddChild(Sheds.Build(t.shed, sim.ground, (float)R.C.drawWithin + 150));
        GD.Print($"rumours: {place.Id} game {R.S.seed}: {string.Join(", ", Rumours.Wrecks(sim).Select(t => $"{t.id[12..]} {t.wreck} {t.spec} {t.wreckAt}{(t.quat[0] * t.quat[0] + t.quat[2] * t.quat[2] > 0.25 ? " rolled" : "")} at {t.pos[0]:0},{t.pos[2]:0}"))} ({clock.ElapsedMilliseconds} ms)");
        return w;
    }

    RumourWorld(Rumours r, Drive drive, Place place, Simulation sim)
    {
        R = r; _drive = drive; _place = place; _sim = sim;
        Book = new Notebook(drive, r.C.notes, r.C.general);
        if (DeadIron.Barn.I != null) Barn = new BarnRadio(DeadIron.Barn.I);
        _tone = new AudioStreamPlayer { Name = "RadioCall", Stream = Tone(), VolumeDb = -6 };
        drive.AddChild(_tone);
    }

    public void MarkOn(MapMarks m) { if (m != null) _marks.Add(m); }

    /// <summary>After each tick of the model. `eye` where you are; `seat` the truck you sit in, or null.</summary>
    public void Tick(Vector3 eye, TruckState seat)
    {
        R.Step(_sim, eye.X, eye.Z, seat);
        if (Jobs != null && Jobs.Tick(eye, R.Refusal(seat, eye.X + _place.Ox, eye.Z + _place.Oz) == null)) { Unread = true; _tone.Play(); Book.OpenAt(true); }
        if (R.Came == null) return;
        GD.Print($"rumours: heard at {_sim.time:0} s: {R.Came.text}");
        R.Came = null;
        Unread = true;
        _tone.Play();
        Book.OpenAt(false);
    }

    /// <summary>Each frame.</summary>
    public void Frame(Camera3D eye, bool xr, Vector3[] grips, CabRadio cab, TruckState t)
    {
        Book.Draw(eye, xr, grips, R.S.list, Jobs);
        if (Book.Out) Unread = false;
        cab?.Screen.Show(Rumours.Live(t), R.Channel(t), Unread);
        Barn?.Show(R.S.barnRadio, Unread);
        string key = Jobs?.Key() ?? "";
        foreach (var r in R.S.list) key += r.id + (r.found ? "+" : "-");
        if (key == _marked) return;
        _marked = key;
        Told.Clear();
        Told.AddRange(R.S.list);
        if (Jobs != null) Told.AddRange(Jobs.Marks());
        foreach (var m in _marks) m.Set(Told, id => _sim.trucks.TryGetValue(id, out var w) ? new Vector2((float)(w.pos[0] + R.Ox), (float)(w.pos[2] + R.Oz)) : null);
    }

    public void SwitchBarn()
    {
        R.S.barnRadio = !R.S.barnRadio;
        GD.Print($"rumours: the barn's radio {(R.S.barnRadio ? "on" : "off")}");
    }

    /// <summary>The wrecks somebody has come near, as they stand (a saved game keeps these; the rest are dealt again).</summary>
    public List<TruckState> Woken() => Rumours.Wrecks(_sim).Where(t => !_sim.Resting(t.id)).Concat(Jobs?.Woken() ?? Enumerable.Empty<TruckState>()).ToList();

    /// <summary>The radio's call: two short notes (the web's playRadioCall: triangle, 1150 then 860 Hz, 0.09 s each).</summary>
    static AudioStreamWav Tone()
    {
        const int rate = 24000;
        const double each = 0.09;
        double[] notes = { 1150, 860 };
        int n = (int)(rate * (each * 2.2 + 0.03));
        var pcm = new byte[n * 2];
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / rate, v = 0;
            for (int k = 0; k < 2; k++)
            {
                double at = t - k * each * 1.2;
                if (at < 0 || at > each) continue;
                double env = Math.Min(1, Math.Min(at / 0.006, (each - at) / 0.012));
                v += env * (2 / Math.PI) * Math.Asin(Math.Sin(2 * Math.PI * notes[k] * at));
            }
            BitConverter.GetBytes((short)(Math.Clamp(v * 0.18, -1, 1) * 32767)).CopyTo(pcm, i * 2);
        }
        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate, Data = pcm };
    }
}
