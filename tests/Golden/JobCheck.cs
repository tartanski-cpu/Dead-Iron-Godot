using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DeadIron.Sim;

namespace DeadIron.Golden;

/// <summary>
/// The recovery jobs' rules (sim/Jobs.cs, docs/JOBS.md) on the real maps: dealt sensibly whatever the game's number,
/// calls by listening, a casualty that lies still when come near, paid once on the road and once at the barn, and
/// kept by a save. Run: dotnet run -- --jobs
/// </summary>
public static class JobCheck
{
    const double DT = 1.0 / 60;
    static int failed;
    static void Ok(string what, bool ok) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}"); if (!ok) failed++; }

    public static int Run(string root)
    {
        string folder = Path.Combine(root, "data/sim");
        Data.Load(folder, refits: new Dictionary<string, string> { ["drover"] = File.ReadAllText(folder + "/refits/drover.json") });
        var C = JobConfig.FromJson(File.ReadAllText(Path.Combine(root, "data/jobs.json")));
        string Sites(string id) => File.ReadAllText(Path.Combine(root, "data/places", id, "jobs.json"));
        foreach (var dir in Directory.GetDirectories(Path.Combine(root, "data/places")).OrderBy(d => d))
        {
            string id = Path.GetFileName(dir);
            if (!File.Exists(Path.Combine(dir, "jobs.json"))) continue;
            // (Dealing asks nothing of the ground but its height: any will do.)
            var m = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "place.json"))).RootElement;
            double bx = m.GetProperty("barn").GetProperty("x").GetDouble(), bz = m.GetProperty("barn").GetProperty("z").GetDouble();
            var flat = new GridGround(new float[4], 2, 2, 20000, new byte[4], new byte[4], 2, 2, 20000);
            int least = 99;
            double low = 1e9, high = 0;
            string bad = null, say = null;
            int lorries = 0;
            for (int seed = 1; seed <= 200; seed++)
            {
                var J = new Jobs(C, Sites(id), new double[0][], bx, bz);
                var sim = new Simulation(flat);
                J.Begin(sim, seed);
                least = Math.Min(least, J.S.list.Count);
                int out_ = J.S.list.Count(j => C.lorries.Contains(j.kind));
                if (Environment.GetEnvironmentVariable("DEALT") == id) Console.WriteLine($"{seed}: {string.Join("; ", J.S.list.Select(j => $"{j.kind} {j.title} {j.pay} {(j.called ? "called" : "")}"))}");
                if (out_ > 0) lorries++;
                if (out_ > 1) bad = $"game {seed}: {out_} lorries";
                foreach (var j in J.S.list)
                {
                    low = Math.Min(low, j.pay); high = Math.Max(high, j.pay);
                    if (Jobs.Tilt(sim.trucks[j.truck]) < 50) bad = $"game {seed}: {j.truck} stands";
                    if (j.upPay <= 0 || j.upPay >= j.pay) bad = $"game {seed}: pays {j.upPay} of {j.pay}";
                }
                if (J.S.list.Count(j => j.called) != 1 || J.Came == null) bad = $"game {seed}: first call";
                if (seed == 1) say = J.Came?.title + " | " + J.Came?.text;
            }
            Ok($"{id}: {least} jobs or more in every game, a lorry in {lorries} of 200, £{low:0} to £{high:0}{(bad != null ? "; " + bad : "")}", bad == null && least >= 2);
            Console.WriteLine($"     {say}");
        }
        Play(root, C, Sites("savalleys"));
        Console.WriteLine(failed == 0 ? "JOBS: ALL PASS" : $"JOBS: {failed} FAILED");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>One game's jobs worked through on a real map.</summary>
    static void Play(string root, JobConfig C, string sites)
    {
        var p = PlaceFiles.Load(root, "savalleys");
        var sim = new Simulation(p.ground);
        Jobs New() => new(C, sites, p.route, p.bx, p.bz);
        var J = New();
        J.Begin(sim, 7);
        J.Came = null;
        var none = new List<Intent>();
        void Go(double seconds, double x, double z, bool listen) { for (int n = 0; n < seconds / DT; n++) { sim.Step(none, DT); J.Step(sim, x, z, listen); } }
        Go(400, p.bx, p.bz, false);
        Ok("no call while you are not listening", J.S.list.Count(j => j.called) == 1);
        Go(C.every[1] + 1, p.bx, p.bz, true);
        Ok("the second call after listening", J.S.list.Count(j => j.called) == 2 && J.Came != null);
        Go(C.every[1] * 2, p.bx, p.bz, true);
        Ok("no third while two are out", J.S.list.Count(j => j.called) == 2);
        // Come near each: she lies where she was put.
        double most = 0;
        foreach (var j in J.S.list)
        {
            var t = sim.trucks[j.truck];
            double x = t.pos[0], y = t.pos[1], z = t.pos[2];
            Go(12, x + 60, z, false);
            most = Math.Max(most, M.len3(t.pos[0] - x, t.pos[1] - y, t.pos[2] - z));
        }
        Ok($"a casualty come near lies still (moved {most * 100:0} cm at most)", most < 0.15);
        Ok("nothing paid for looking", J.S.money == 0);
        // The first stood up and brought to the road by the rotator, in the model.
        var first = J.S.list.First(j => j.called);
        var s = J.Sites[first.site];
        int k = Enumerable.Range(0, p.route.Length).OrderBy(i => M.len2(p.route[i][0] - s.at[0], p.route[i][1] - s.at[1])).First();
        k = Math.Clamp(k, 1, p.route.Length - 2);
        double ux = p.route[k + 1][0] - p.route[k - 1][0], uz = p.route[k + 1][1] - p.route[k - 1][1], l = M.len2(ux, uz);
        var her = sim.trucks[first.truck];
        var spot = new JobSites.Spot { bank = s.bank, st = new JobSites.Station { x = s.at[0], z = s.at[1], ux = ux / l, uz = uz / l, along = s.road } };
        bool got = JobSites.Recover(p, spot, first.kind, s.poses[first.kind], out string how, out var done);
        Ok($"the rotator brings the first to the road: {how}", got);
        her.pos = (double[])done.pos.Clone(); her.quat = (double[])done.quat.Clone();
        her.vel[1] = -0.2;   // (put there: she wakes and settles)
        Go(6, her.pos[0] + 20, her.pos[2], false);
        Ok($"paid for standing her on the road: £{J.S.money} ({J.Paid?.what})", first.up && !first.home && J.S.money == first.upPay);
        Go(6, her.pos[0] + 20, her.pos[2], false);
        Ok("and paid once", J.S.money == first.upPay);
        // Saved and taken back.
        var json = new JsonSerializerOptions { IncludeFields = true };
        var back = JsonSerializer.Deserialize<JobState>(JsonSerializer.Serialize(J.S, json), json);
        var sim2 = new Simulation(p.ground);
        var J2 = New();
        J2.Begin(sim2, 7, back);
        Ok("a save brings back the same jobs", J2.S.money == J.S.money && J2.S.list.Select(j => j.truck + j.kind + j.site + j.up).SequenceEqual(J.S.list.Select(j => j.truck + j.kind + j.site + j.up)) && J2.S.list.All(j => sim2.trucks.ContainsKey(j.truck)));
        // At the barn (put there: the way home is only driving).
        her.pos[0] = p.bx + 15; her.pos[2] = p.bz + 15; her.pos[1] = p.ground.Height(her.pos[0], her.pos[2]) + 1.2;
        her.quat = new double[] { 0, 0, 0, 1 };
        her.vel[1] = -0.2;
        Go(9, p.bx, p.bz, false);
        Ok($"paid the rest at the barn: £{J.S.money} of £{first.pay} ({J.Paid?.what})", first.home && J.S.money == first.pay);
        Go(1, p.bx, p.bz, true);
        Ok("room now for the third call", J.S.list.Count(j => j.called) == 3);
        var J3 = New();
        var sim3 = new Simulation(p.ground);
        J3.Begin(sim3, 7, JsonSerializer.Deserialize<JobState>(JsonSerializer.Serialize(J.S, json), json));
        Ok("a finished job gives way to a new one when the game is next loaded", !sim3.trucks.ContainsKey(first.truck) && J3.S.list.Count(j => !j.home) == C.count && J3.S.money == J.S.money && J3.S.list.Count(j => j.home) == 1);
    }
}
