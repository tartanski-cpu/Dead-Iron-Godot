using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using DeadIron.Sim;

namespace DeadIron.Golden;

/// <summary>
/// Plays each golden scenario (tests/golden/*.json, recorded from the web game by `npm run golden`)
/// through the C# model and compares every field written down. A field is "out" when it differs
/// from the web's by more than its tolerance; the report gives, per scenario, how long the two
/// agree for and the largest differences. Exit code 1 if any scenario fails its check.
/// Usage: dotnet run [-- scenario-id ...] [--dump id]; dotnet run -- --soil plays the mud scenarios on the soil map (SoilCheck); dotnet run -- --fixes finds and fixes the engine bay's faults (FixCheck). dotnet run -- --rumours checks the rumoured wrecks (RumourCheck); dotnet run -- --rotator rights and lifts trucks with the rotator (RotatorCheck); dotnet run -- --jobs plays the recovery jobs' rules (JobCheck), dotnet run -- --jobsites [place ...] works out where casualties can lie on the maps (JobSites).
/// </summary>
public static class Program
{
    const double DT = 1.0 / 60;

    public static int Main(string[] args)
    {
        string root = FindRoot();
        Data.Load(Path.Combine(root, "data/sim"));
        var ground = Proving.Load(Path.Combine(root, "data/proving"));
        string dir = Path.Combine(root, "tests/golden");
        var only = args.Where(a => !a.StartsWith("--")).ToHashSet();
        bool verbose = args.Contains("--verbose");
        if (args.Contains("--soil")) return SoilCheck.Run(root, ground, dir, only);
        if (args.Contains("--fixes")) return FixCheck.Run(ground);
        if (args.Contains("--rumours")) return RumourCheck.Run(root, ground);
        if (args.Contains("--rotator")) return RotatorCheck.Run(root, ground);
        if (args.Contains("--jobs")) return JobCheck.Run(root);
        if (args.Contains("--workshop")) return WorkshopCheck.Run(ground, only);
        if (args.Contains("--jobsites")) return JobSites.Run(root, only, args.Contains("--lorries"), args.Contains("--prove"));
        int failed = 0;
        var index = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "index.json"))).RootElement;
        foreach (var entry in index.EnumerateArray())
        {
            string id = entry.GetProperty("id").GetString();
            if (only.Count > 0 && !only.Contains(id)) continue;
            var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, id + ".json"))).RootElement;
            if (!Check(ground, doc.GetProperty("scenario"), doc.GetProperty("trace"), verbose)) failed++;
        }
        Console.WriteLine(failed == 0 ? "ALL AGREE" : $"{failed} scenario(s) out");
        return failed == 0 ? 0 : 1;
    }

    static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "project.godot"))) d = d.Parent;
        return d?.FullName ?? throw new Exception("project.godot not found above " + AppContext.BaseDirectory);
    }

    /// <summary>How far a field may stray, absolute, and as a share of the web's value.</summary>
    static (double abs, double rel) Tolerance(string f)
    {
        if (f.StartsWith("pos.")) return (0.02, 0);
        if (f.StartsWith("quat.")) return (0.005, 0);
        if (f.StartsWith("vel.") || f == "speed") return (0.05, 0.01);
        if (f.StartsWith("angVel.")) return (0.05, 0.02);
        if (f == "engine.rpm") return (15, 0.01);
        if (f.EndsWith(".omega")) return (0.3, 0.01);
        if (f.EndsWith(".load") || f == "engine.torque" || f == "winch.tension") return (200, 0.02);
        if (f == "slung.tension") return (500, 0.03);
        if (f.EndsWith(".length") || f.EndsWith(".sink") || f.EndsWith(".dug") || f.StartsWith("dig")) return (0.005, 0.02);
        if (f.EndsWith(".slip")) return (0.05, 0.05);
        return (0.01, 0.01);
    }

    static bool Check(Ground ground, JsonElement sc, JsonElement trace, bool verbose)
    {
        string id = sc.GetProperty("id").GetString();
        string kind = sc.GetProperty("kind").GetString();
        string condition = sc.TryGetProperty("condition", out var c) ? c.GetString() : "healthy";
        var at = sc.GetProperty("at").EnumerateArray().Select(e => e.GetDouble()).ToArray();
        double seconds = sc.GetProperty("seconds").GetDouble();
        double rate = sc.GetProperty("rate").GetDouble();
        var steps = sc.GetProperty("steps").EnumerateArray().Select(e => new
        {
            at = e.GetProperty("at").GetDouble(),
            intent = new Intent
            {
                playerId = "p1",
                targetId = "truck-1",
                control = e.GetProperty("control").GetString(),
                value = e.TryGetProperty("value", out var v) ? v.GetDouble() : 0,
                args = e.TryGetProperty("args", out var a) ? a.EnumerateArray().Select(x => x.GetDouble()).ToArray() : null,
                @ref = e.TryGetProperty("ref", out var r) ? r.GetString() : null,
            },
        }).OrderBy(s => s.at).ToList();
        var digPts = sc.TryGetProperty("dig", out var dg) ? dg.EnumerateArray().Select(p => p.EnumerateArray().Select(x => x.GetDouble()).ToArray()).ToList() : new List<double[]>();

        var sim = new Simulation(ground);
        var t = sim.Add("truck-1", at[0], at[1], at[2], condition, kind);
        // (A barn stood for the overhead crane's scenarios, its floor at 0: sim/Gantry.cs.)
        if (sc.TryGetProperty("barn", out var bn))
        {
            var b = bn.EnumerateArray().Select(e => e.GetDouble()).ToArray();
            sim.gantry = new Gantry(b[0], b[1], b[2], 0);
        }
        // (Planks lying at the start, as if laid by hand: sim/Planks.cs.)
        if (sc.TryGetProperty("planks", out var pl))
        {
            int pn = 0;
            foreach (var e in pl.EnumerateArray())
            {
                var pid = $"plank-{++pn}@shelf";
                sim.kit[pid] = new KitPiece { id = pid, kind = "plank", place = "laid", holder = null, at = new[] { e[0].GetDouble(), e[1].GetDouble() }, yaw = e[2].GetDouble() };
            }
        }
        if (sc.TryGetProperty("pressure", out var pr)) foreach (var w in t.wheels) w.pressure = pr.GetDouble();

        var fields = trace.GetProperty("fields").EnumerateArray().Select(e => e.GetString()).ToList();
        var rows = trace.GetProperty("rows").EnumerateArray().Select(r => r.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : double.NaN).ToArray()).ToList();
        int ticks = (int)Math.Round(seconds / DT);
        int every = (int)Math.Round(1 / (rate * DT));
        int next = 0, row = 0;
        var worst = new double[fields.Count];
        var worstAt = new double[fields.Count];
        double firstOut = double.NaN;
        string firstField = null;
        for (int n = 0; n <= ticks; n++)
        {
            if (n % every == 0 && row < rows.Count)
            {
                var web = rows[row++];
                for (int k = 0; k < fields.Count; k++)
                {
                    double mine = Value(sim, t, fields[k]);
                    double want = web[k + 1];
                    double d = Math.Abs(mine - want);
                    var (ab, rel) = Tolerance(fields[k]);
                    double tol = ab + rel * Math.Abs(want);
                    if (d / tol > worst[k]) { worst[k] = d / tol; worstAt[k] = web[0]; }
                    if (d > tol && double.IsNaN(firstOut)) { firstOut = web[0]; firstField = $"{fields[k]} web {want:G6} mine {mine:G6}"; }
                }
            }
            if (n < ticks)
            {
                var due = new List<Intent>();
                while (next < steps.Count && steps[next].at <= n * DT + 1e-9) due.Add(steps[next++].intent);
                sim.Step(due, DT);
            }
        }
        bool ok = double.IsNaN(firstOut);
        Console.WriteLine($"{(ok ? "AGREE" : "OUT  ")} {id,-22} {(ok ? $"all {seconds} s" : $"from {firstOut} s: {firstField}")}");
        if (verbose || !ok)
        {
            var top = Enumerable.Range(0, fields.Count).OrderByDescending(k => worst[k]).Take(verbose ? 12 : 5);
            foreach (var k in top) Console.WriteLine($"        {fields[k],-22} worst {worst[k]:F2} x tolerance at {worstAt[k]} s");
        }
        return ok;
    }

    static double Value(Simulation sim, TruckState t, string path)
    {
        if (path.StartsWith("dig"))
        {
            var p = path.Substring(path.IndexOf('(') + 1).TrimEnd(')').Split(',').Select(double.Parse).ToArray();
            return path.StartsWith("digDepth") ? sim.dig.DepthAt(p[0], p[1]) : sim.dig.HeightAt(p[0], p[1]);
        }
        object o = t;
        foreach (var part in path.Split('.'))
        {
            if (o == null) return 0;
            if (int.TryParse(part, out int i)) { o = o is IList l ? (i < l.Count ? l[i] : null) : null; continue; }
            var f = o.GetType().GetField(part, BindingFlags.Public | BindingFlags.Instance);
            if (f == null) return double.NaN;
            o = f.GetValue(o);
        }
        return o switch
        {
            null => 0,
            bool b => b ? 1 : 0,
            double d => d,
            int i => i,
            long l => l,
            _ => double.NaN,
        };
    }
}
