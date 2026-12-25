using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// The heavy recovery jobs in the game (docs/JOBS.md): the model's side is sim/Jobs.cs; here the casualties are put
/// into the world (or taken back from a saved game), their places marked on the maps and the dash GPS, and a call
/// or a payment heard and told. They come over the same radio, into the same notebook, as the rumours do
/// (scripts/RumourWorld.cs, which holds this). None on a place without data/places/&lt;id&gt;/jobs.json.
/// </summary>
public sealed class JobWorld
{
    public readonly Jobs J;
    readonly Simulation _sim;
    readonly Drive _drive;
    readonly AudioStreamPlayer _till;
    /// <summary>--jobseed=N: the same jobs each time (checks, pictures).</summary>
    public static double? Seed;
    /// <summary>Told on the desktop's line when something is paid.</summary>
    public Action<string> Tell;

    static string PathOf(string place) => $"res://data/places/{place}/jobs.json";
    public static bool Has(string place) => place != null && FileAccess.FileExists(PathOf(place));

    public static JobWorld Make(Drive drive, Place place, Simulation sim, Rumours R, JobState saved, List<TruckState> trucks)
    {
        if (!Has(place.Id)) return null;
        var route = place.Meta.GetProperty("route").EnumerateArray().Select(q => new[] { q[0].GetDouble(), q[1].GetDouble() }).ToArray();
        var J = new Jobs(JobConfig.FromJson(FileAccess.GetFileAsString("res://data/jobs.json")), FileAccess.GetFileAsString(PathOf(place.Id)), route, R.Bx, R.Bz, place.Ox, place.Oz);
        J.Begin(sim, saved?.seed ?? Seed ?? 1 + GD.Randi() % 1000000, saved);
        foreach (var t in trucks ?? new())
            if (sim.trucks.TryGetValue(t.id, out var put) && J.Of(t.id) != null && put.spec == t.spec) { sim.trucks[t.id] = GameSave.Settled(t); sim.WakeOnce(t.id); }
        GD.Print($"jobs: {place.Id} game {J.S.seed}, £{J.S.money} earned: {string.Join("; ", J.S.list.Where(j => !j.home).Select(j => $"{j.truck} £{j.pay} {j.title}{(j.called ? "" : " (not called)")}"))}");
        return new JobWorld(J, drive, sim);
    }

    JobWorld(Jobs j, Drive drive, Simulation sim)
    {
        J = j; _drive = drive; _sim = sim;
        _till = new AudioStreamPlayer { Name = "Paid", Stream = Chime(), VolumeDb = -8 };
        drive.AddChild(_till);
    }

    /// <summary>The money in hand: what the barn's order board and shelves take from, and the jobs put into.</summary>
    public double Purse => _sim.money;

    /// <summary>After each tick of the model. True: a call has come.</summary>
    public bool Tick(Vector3 eye, bool listening)
    {
        J.Step(_sim, eye.X, eye.Z, listening);
        if (J.Paid is var (sum, what))
        {
            J.Paid = null;
            _sim.money += sum;
            GD.Print($"jobs: £{sum} at {_sim.time:0} s: {what}; £{J.S.money} earned");
            Tell?.Invoke($"{what}: £{sum} paid, £{_sim.money:0} in hand");
            _till.Play();
        }
        if (J.Came == null) return false;
        GD.Print($"jobs: call at {_sim.time:0} s: {J.Came.title}. {J.Came.text}");
        J.Came = null;
        return true;
    }

    /// <summary>The jobs called and not finished, as marks for the maps and the GPS: a ring on the very place.</summary>
    public IEnumerable<Rumour> Marks()
    {
        foreach (var j in J.S.list)
            if (j.called && !j.home && _sim.trucks.TryGetValue(j.truck, out var t))
            {
                double x = t.pos[0] + _drive.PlaceOx, z = t.pos[2] + _drive.PlaceOz;
                yield return new Rumour { id = j.truck, truck = j.truck, what = "job", title = $"{j.title[..j.title.IndexOf(':')]}, £{j.pay - (j.up ? j.upPay : 0):0}", x = x, z = z, from = new[] { x, z }, bearing = new double[] { 0, 0 }, dist = new double[] { 0, 0 } };
            }
    }

    /// <summary>What the marks and the notebook's page say, to know when it has changed (a casualty moved is marked anew every 25 m).</summary>
    public string Key()
    {
        string k = $"£{J.S.money}|{_sim.money:0}";
        foreach (var j in J.S.list)
            if (j.called) k += $"|{j.n}{(j.up ? "u" : "")}{(j.home ? "h" : "")}" + (!j.home && _sim.trucks.TryGetValue(j.truck, out var t) ? $"{t.pos[0] / 25:0},{t.pos[2] / 25:0}" : "");
        return k;
    }

    /// <summary>The casualties somebody has come near, as they stand (a saved game keeps these; the rest are put back where they lay).</summary>
    public IEnumerable<TruckState> Woken() => J.S.list.Where(j => !j.home && _sim.trucks.ContainsKey(j.truck) && !_sim.Resting(j.truck)).Select(j => _sim.trucks[j.truck]);

    /// <summary>Money paid: three rising notes, a bell's (each a few partials dying away).</summary>
    static AudioStreamWav Chime()
    {
        const int rate = 24000;
        double[] notes = { 784, 988, 1319 };
        var pcm = new byte[(int)(rate * 1.1) * 2];
        for (int i = 0; i < pcm.Length / 2; i++)
        {
            double v = 0;
            for (int k = 0; k < 3; k++)
            {
                double t = (double)i / rate - k * 0.11;
                if (t < 0) continue;
                double a = Math.Min(1, t / 0.004);
                v += a * (Math.Exp(-t * 6) * Math.Sin(2 * Math.PI * notes[k] * t) + 0.35 * Math.Exp(-t * 11) * Math.Sin(2 * Math.PI * notes[k] * 2.76 * t));
            }
            BitConverter.GetBytes((short)(Math.Clamp(v * 0.22, -1, 1) * 32767)).CopyTo(pcm, i * 2);
        }
        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate, Data = pcm };
    }
}
