using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace DeadIron.Sim;

/// <summary>What a job pays (pounds; data/jobs.json says of each).</summary>
public sealed class JobPay { public double @base, tonne, lorry, bank, drop, km, round, upShare; }

/// <summary>The numbers of the recovery jobs (data/jobs.json).</summary>
public sealed class JobConfig
{
    public int count, open, lorryOf;
    public double apart, dead, wake, reach, road, home, upright, still, settle;
    public double[] every, ages;
    public List<string> kinds, lorries;
    public JobPay pay;
    public static JobConfig FromJson(string json) => JsonSerializer.Deserialize<JobConfig>(json, new JsonSerializerOptions { IncludeFields = true });
}

/// <summary>A place a casualty can lie (data/places/&lt;id&gt;/jobs.json, worked out and proved by tests/Golden/JobSites.cs; the web game's frame).</summary>
public sealed class JobSite
{
    /// <summary>Down a bank below the road, else over on her side beside it.</summary>
    public bool bank;
    /// <summary>The road abreast of her; how far that is from the barn by road; how far below it she lies (m).</summary>
    public double[] at;
    public double road, drop;
    /// <summary>By kind: where she settled in the model, x, y, z and her turn (a quaternion).</summary>
    public Dictionary<string, double[]> poses;
}

/// <summary>One job: a truck to be stood up and brought in.</summary>
public sealed class Job
{
    public int n, site;
    public string truck, kind, title, text;
    /// <summary>Her batteries are flat.</summary>
    public bool dead;
    /// <summary>The whole pay, and what of it is paid when she stands on the road.</summary>
    public double pay, upPay;
    /// <summary>Word of it has come; she has stood on her wheels on the road; she has been brought to the barn (and all of it paid).</summary>
    public bool called, up, home;
    /// <summary>Seconds she has stood so, toward being paid.</summary>
    public double stood;
}

/// <summary>What the jobs keep from tick to tick, and in the saved game.</summary>
public sealed class JobState
{
    public double seed;
    /// <summary>Jobs dealt so far (the next one's number), and the money earned.</summary>
    public int dealt;
    public double money;
    public List<Job> list = new();
    /// <summary>Seconds spent listening, and at which of them the next call comes.</summary>
    public double heard, next;
}

/// <summary>
/// HEAVY RECOVERY JOBS (docs/JOBS.md): trucks over on their sides by the road or gone down its banks, which someone
/// pays to have back. Unlike a rumour, a call says exactly where she is. The first comes with the game, the rest over
/// channel 16 while you listen. She is a truck in the model like any other (TruckState.wreck = "job"), so she is
/// recovered by whatever pulls on her; "up", "on the road" and "home" are read from how she stands, and paid once each.
/// </summary>
public sealed class Jobs
{
    public readonly JobConfig C;
    public readonly List<JobSite> Sites;
    readonly double Ox, Oz, Bx, Bz;
    readonly double[][] route;
    public JobState S = new();
    /// <summary>The call that has just come, and what has just been paid and for what, for whoever tells it (cleared by them).</summary>
    public Job Came;
    public (double sum, string what)? Paid;

    public const string PREFIX = "truck-job-";
    sealed class SiteFile { public List<JobSite> sites = new(); }

    /// <param name="sitesJson">data/places/&lt;id&gt;/jobs.json.</param>
    /// <param name="route">The road's points (the web game's frame).</param>
    public Jobs(JobConfig c, string sitesJson, double[][] route, double bx, double bz, double ox = 0, double oz = 0)
    {
        C = c; this.route = route; Bx = bx; Bz = bz; Ox = ox; Oz = oz;
        var f = JsonSerializer.Deserialize<SiteFile>(sitesJson, new JsonSerializerOptions { IncludeFields = true });
        Sites = f.sites;
    }

    public Job Of(string truck) => S.list.Find(j => j.truck == truck);

    /// <summary>
    /// The jobs put into the world: a new game's (`saved` null), or a saved one's as they stood, those finished
    /// making room for new ones. Asleep where they lie (Simulation.Rest).
    /// </summary>
    public void Begin(Simulation sim, double seed, JobState saved = null)
    {
        S = saved ?? new JobState { seed = seed };
        // (The last few finished stay in the notebook.)
        var done = S.list.Where(j => j.home).ToList();
        foreach (var j in done.Take(Math.Max(0, done.Count - 3))) S.list.Remove(j);
        foreach (var j in S.list) if (!j.home) Put(sim, j);
        while (S.list.Count(j => !j.home) < C.count && Deal(sim) is Job j) Put(sim, j);
        if (saved != null) return;
        var first = S.list.OrderBy(j => Sites[j.site].road).FirstOrDefault();
        if (first != null) Call(first);
        S.next = Gap(1);
    }

    /// <summary>The next job: a site clear of the others and of any truck, a kind that was proved there. Null: no site left.</summary>
    Job Deal(Simulation sim)
    {
        int n = ++S.dealt;
        var r = Decay.Stream(Math.Floor(S.seed * 31 + n * 7919));
        r();
        bool Free(JobSite s) => S.list.All(j => j.home ? Sites[j.site] != s : M.len2(Sites[j.site].at[0] - s.at[0], Sites[j.site].at[1] - s.at[1]) >= C.apart)
            && sim.trucks.Values.All(t => M.len2(t.pos[0] + Ox - s.at[0], t.pos[2] + Oz - s.at[1]) > 30);
        // (Turn about, on her side and down a bank, where the map has both.)
        var pool = Sites.Where(s => Free(s) && s.poses.Keys.Any(C.kinds.Contains)).ToList();
        // (Every so many, a lorry, if none is out: C.lorryOf. Her spots are her own.)
        bool Lorry(string kind) => C.lorries.Contains(kind);
        if (n % C.lorryOf == C.lorryOf - 1 && !S.list.Any(j => !j.home && Lorry(j.kind)))
        {
            var hers = Sites.Where(s => Free(s) && s.poses.Keys.Any(Lorry)).ToList();
            if (hers.Count > 0) pool = hers;
        }
        if (pool.Exists(s => s.bank == (n % 2 == 0))) pool.RemoveAll(s => s.bank != (n % 2 == 0));
        if (pool.Count == 0) { S.dealt--; return null; }
        var site = pool[(int)Math.Floor(r() * pool.Count) % pool.Count];
        // (The kinds not out already, first.)
        var kinds = C.kinds.Concat(C.lorries).Where(site.poses.ContainsKey).ToList();
        var other = kinds.Where(k => S.list.All(j => j.home || j.kind != k)).ToList();
        if (other.Count > 0) kinds = other;
        var j = new Job { n = n, site = Sites.IndexOf(site), truck = PREFIX + n, kind = kinds[(int)Math.Floor(r() * kinds.Count) % kinds.Count], dead = r() < C.dead };
        double Round(double v) => M.round(v / C.pay.round) * C.pay.round;
        j.pay = Round(C.pay.@base + C.pay.tonne * Data.Pack(j.kind).spec.mass / 1000 + (Lorry(j.kind) ? C.pay.lorry : 0) + (site.bank ? C.pay.bank + C.pay.drop * site.drop : 0) + C.pay.km * site.road / 1000);
        j.upPay = Round(j.pay * C.pay.upShare);
        Word(j, site, r);
        S.list.Add(j);
        return j;
    }

    static readonly string[] WHO = { "The council has", "A timber firm has", "A quarry has", "A hire firm has", "A farmer has", "A builder in the village has" };
    string Name(string kind) => Data.Pack(kind).spec.name.Split(' ')[^1] + (C.lorries.Contains(kind) ? " lorry" : "");
    static string Pounds(double v) => "£" + v.ToString("0", System.Globalization.CultureInfo.InvariantCulture);

    void Word(Job j, JobSite s, Func<double> r)
    {
        string Pick(params string[] l) => l[(int)Math.Floor(r() * l.Length) % l.Length];
        double dx = s.at[0] - Bx, dz = s.at[1] - Bz;
        string way = Rumours.Compass(Math.Atan2(dx, -dz) * 180 / Math.PI), far = Rumours.Roughly(s.road), kind = Name(j.kind);
        string how = s.bank
            ? Pick("that has gone off the edge of the road", "that slid off the road in the wet", "that put a wheel over the edge and went down the bank") + $", {M.round(s.drop):0} m below"
            : Pick("over on her side by the road", "lying on her side on the verge", "tipped over at the roadside");
        string state = j.dead
            ? Pick("She was stone dead when they tried her, so she will want towing in.", "Not a light on her since: reckon on towing her.")
            : Pick("She was running when she went over.", "She may well start again once she is on her wheels.");
        j.title = $"{kind} {(s.bank ? "down the bank" : "on her side")}: {way}, {far} by road";
        j.text = $"{WHO[(int)Math.Floor(r() * WHO.Length) % WHO.Length]} a {kind} {how}. {state} {Pounds(j.upPay)} when she stands on the road, {Pounds(j.pay - j.upPay)} more at the barn.";
    }

    /// <summary>Put down exactly as she settled there in the model, mended or not, with a working truck's wear.</summary>
    void Put(Simulation sim, Job j)
    {
        var p = Sites[j.site].poses[j.kind];
        var t = sim.Add(j.truck, p[0] - Ox, p[2] - Oz, 0, j.dead ? "batteries" : "healthy", j.kind, 0, Decay.Deal(Math.Floor(S.seed * 17 + j.n * 104729), C.ages));
        t.pos[1] = p[1];
        // (Written to five places in the file: made a whole turn again.)
        double l = Math.Sqrt(p[3] * p[3] + p[4] * p[4] + p[5] * p[5] + p[6] * p[6]);
        for (int k = 0; k < 4; k++) t.quat[k] = p[3 + k] / l;
        t.handbrake = true;
        t.wreck = "job";
        t.wreckAt = "open";
        sim.Rest(j.truck);
    }

    void Call(Job j) { j.called = true; Came = j; }

    /// <summary>The listening time before call number `n` (s).</summary>
    double Gap(int n)
    {
        double v = Math.Sin(n * 12.9898 + S.seed * 0.0137) * 43758.5453;
        return C.every[0] + (C.every[1] - C.every[0]) * (v - Math.Floor(v));
    }

    /// <summary>How far she stands from the road's middle line (m; `x`, `z` in the scene's frame).</summary>
    public double OffRoad(double x, double z)
    {
        double wx = x + Ox, wz = z + Oz, best = 1e9;
        for (int i = 0; i + 1 < route.Length; i++)
        {
            double ax = route[i][0], az = route[i][1], dx = route[i + 1][0] - ax, dz = route[i + 1][1] - az;
            if (Math.Abs(ax - wx) > 60 || Math.Abs(az - wz) > 60) continue;
            double l = dx * dx + dz * dz, k = l > 0 ? M.clamp(((wx - ax) * dx + (wz - az) * dz) / l, 0, 1) : 0;
            best = Math.Min(best, M.len2(ax + dx * k - wx, az + dz * k - wz));
        }
        return best;
    }

    public static double Tilt(TruckState t) => Math.Acos(M.clamp(1 - 2 * (t.quat[0] * t.quat[0] + t.quat[2] * t.quat[2]), -1, 1)) * 180 / Math.PI;

    /// <summary>She stands on her own wheels, still, hung from nothing.</summary>
    bool Stands(TruckState t)
    {
        if (Tilt(t) > C.upright || M.len3(t.vel[0], t.vel[1], t.vel[2]) > C.still) return false;
        double load = 0;
        int on = 0;
        foreach (var w in t.wheels) { load += w.load; if (w.load > 200) on++; }
        return on * 4 >= t.wheels.Count * 3 && load > Data.SpecOf(t).mass * 9.81 * 0.7;
    }

    /// <summary>
    /// After each tick of the world: the listening clock and its calls, a casualty near you woken, and what has been
    /// done for each, looked at twice a second. `at`: you (scene frame); `listening`: on channel 16 (Rumours.Refusal).
    /// </summary>
    public void Step(Simulation sim, double ax, double az, bool listening)
    {
        long k = sim.tick % 30;
        if (k == 13 && listening)
        {
            S.heard += 0.5;
            if (S.heard >= S.next && S.list.Count(j => j.called && !j.home) < C.open && S.list.Find(j => !j.called) is Job next)
            {
                Call(next);
                S.next = S.heard + Gap(next.n + 1);
            }
        }
        if (k != 21) return;
        foreach (var j in S.list)
        {
            if (j.home || !sim.trucks.TryGetValue(j.truck, out var t)) continue;
            double d = M.len2(ax - t.pos[0], az - t.pos[2]);
            if (d < C.wake) sim.WakeOnce(t.id);
            // (Come upon before the call: her driver is glad of you.)
            if (!j.called && d < C.reach) Call(j);
            if (sim.Resting(t.id)) continue;
            bool home = M.len2(t.pos[0] + Ox - Bx, t.pos[2] + Oz - Bz) < C.home;
            if (!Stands(t) || !home && (j.up || OffRoad(t.pos[0], t.pos[2]) > C.road)) { j.stood = 0; continue; }
            if ((j.stood += 0.5) < C.settle) continue;
            j.stood = 0;
            double sum = j.up ? 0 : j.upPay;
            j.up = true;
            if (home) { sum += j.pay - j.upPay; j.home = true; }
            S.money += sum;
            Paid = (sum, home ? $"The {Name(j.kind)} is home" : $"The {Name(j.kind)} is back on the road");
        }
    }
}
