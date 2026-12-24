using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using DeadIron.Sim;

namespace DeadIron.Golden;

/// <summary>
/// WHERE A CASUALTY CAN LIE (docs/JOBS.md): each map's own ground gone along from the barn, a spot kept only where
/// the rotator can get to and stand, the truck put there stays over, and the rotator, worked by her own controls in
/// the model, stands her up and brings her to the road's edge. Written to data/places/&lt;id&gt;/jobs.json with each
/// kind's settled pose, so the game puts her down exactly as she lay here.
/// Run: dotnet run -c Release -- --jobsites [place ...]   (a process a place; they can run side by side)
/// and then the same with --lorries
/// </summary>
public static class JobSites
{
    const double DT = 1.0 / 60, DEG = Math.PI / 180;
    static bool LORRIES;
    static string[] KINDS = { "ranger", "laird", "scout", "brock" };
    // The furthest along the road from the barn, how many spots a map needs, how far apart, and the longest a truck may be wound (m).
    const double FURTHEST = 4500, APART = 180;
    const int MOST = 16, FEW = 7, LORRY = 4;

    internal sealed class Station { public double x, z, ux, uz, along; }
    internal sealed class Spot
    {
        public Station st; public int side; public bool bank;
        public double lat, x, z, drop, slope;
        public Dictionary<string, double[]> poses = new();
    }

    public static int Run(string root, HashSet<string> only, bool lorries, bool prove)
    {
        string folder = Path.Combine(root, "data/sim");
        Data.Load(folder, refits: new Dictionary<string, string> { ["drover"] = File.ReadAllText(folder + "/refits/drover.json") });
        var ids = only.Count > 0 ? only.ToList() : Directory.GetDirectories(Path.Combine(root, "data/places")).Select(Path.GetFileName).OrderBy(s => s).ToList();
        // (--lorries: spots for the lorries alone, added to those the file has. They want more road and more verge than the rest.)
        LORRIES = lorries;
        // (--prove: the spots the files have, each proved again; those that fail are struck out.)
        if (LORRIES) KINDS = new[] { "carrier" };
        foreach (var id in ids) if (prove) Prove(root, id); else One(root, id);
        return 0;
    }

    static void One(string root, string id)
    {
        var clock = Stopwatch.StartNew();
        var p = PlaceFiles.Load(root, id);
        if (!p.hasBarn || p.route.Length < 10) { Console.WriteLine($"{id}: no barn or road"); return; }
        var stations = Stations(p, id);
        var spots = LORRIES ? Read(root, id, KINDS) : new List<Spot>();
        int tried = 0, old = spots.Count;
        // Down the banks first (there are fewer), then by the road.
        // (On a map with few such places, nearer together and on rougher ground.)
        foreach (var (bank, rough) in new[] { (true, false), (false, false), (true, true), (false, true) })
        {
            int had = spots.Count;
            if (rough && had - old >= (LORRIES ? LORRY : FEW)) break;
            int want = LORRIES ? old + (bank && !rough ? LORRY / 2 : LORRY) : rough ? FEW + 1 : bank ? MOST / 2 + 1 : MOST;
            foreach (var s in Candidates(p, stations, bank, rough ? 1.5 : 1))
            {
                if (spots.Count >= want) break;
                if (spots.Any(o => M.len2(o.st.x - s.st.x, o.st.z - s.st.z) < (rough ? APART / 2 : APART))) continue;
                if (Environment.GetEnvironmentVariable("SPOT") is string at && at != $"{s.st.along:0}") continue;
                tried++;
                foreach (var kind in KINDS)
                {
                    var pose = Settle(p, s, kind);
                    if (pose == null || !Recover(p, s, kind, pose, out string how, out _)) continue;
                    s.poses[kind] = pose;
                    if (Environment.GetEnvironmentVariable("SAY") != null) Console.WriteLine($"  {(bank ? "bank" : "verge")} {s.st.along:0} m, {s.lat:0.0} out, {s.drop:0.0} down, {kind}: {how}");
                }
                if (s.poses.Count >= Math.Min(2, KINDS.Length)) spots.Add(s);
            }
            Console.WriteLine($"{id}: {(bank ? "banks" : "verges")}{(rough ? ", rougher" : "")} {spots.Count - had} kept, {tried} tried, {clock.Elapsed.TotalSeconds:0} s");
        }
        Write(root, id, p, spots);
    }

    /// <summary>The road both ways from the barn, a point every 5 m, as far as the rotator, driven along it in the model, gets.</summary>
    static List<Station> Stations(PlaceFiles p, string id)
    {
        int near = Enumerable.Range(0, p.route.Length).OrderBy(i => M.len2(p.route[i][0] - p.bx, p.route[i][1] - p.bz)).First();
        var all = new List<Station>();
        foreach (int way in new[] { 1, -1 })
        {
            var road = new List<Station>();
            double gone = 0, next = 0;
            for (int i = near; i + way >= 0 && i + way < p.route.Length && gone < FURTHEST; i += way)
            {
                double[] a = p.route[i], b = p.route[i + way];
                double l = M.len2(b[0] - a[0], b[1] - a[1]);
                if (l < 0.01) continue;
                double ux = (b[0] - a[0]) / l, uz = (b[1] - a[1]) / l;
                for (; next <= gone + l; next += 5) road.Add(new Station { x = a[0] + ux * (next - gone), z = a[1] + uz * (next - gone), ux = ux, uz = uz, along = next });
                gone += l;
            }
            int got = road.Count > 6 ? DriveIt(p, road) : 0;
            Console.WriteLine($"{id}: {(way > 0 ? "out" : "back")} the rotator drives {got * 5} m of {road.Count * 5}");
            all.AddRange(road.Take(got));
        }
        return all;
    }

    /// <summary>The rotator driven along the road in low range at a walking pace and a bit: how many of its points she reaches.</summary>
    static int DriveIt(PlaceFiles p, List<Station> road)
    {
        var y = new RotatorCheck.Yard { sim = new Simulation(p.ground) };
        var t = y.t = y.sim.Add("truck-1", road[0].x, road[0].z, Math.Atan2(-road[0].ux, -road[0].uz), "healthy", "drover");
        t.driver = "p1"; t.master = true;
        y.Say("starter", 1); y.Run(3); y.Say("starter", 0);
        y.Say("range", 0); y.Say("fourWD", 1); y.Say("diffLock", 1); y.Say("handbrake", 0); y.Say("gear", 3);
        int at = 0, best = 0;
        double since = 0;
        while (at < road.Count - 3)
        {
            for (int i = at; i < Math.Min(road.Count, at + 6); i++) if (M.len2(road[i].x - t.pos[0], road[i].z - t.pos[2]) < M.len2(road[at].x - t.pos[0], road[at].z - t.pos[2])) at = i;
            if (at > best) { best = at; since = y.sim.time; }
            if (y.sim.time - since > 25 || RotatorCheck.Tilt(t) > 40) break;
            var to = Vehicle.WorldToDesign(t, new[] { road[Math.Min(road.Count - 1, at + 2)].x, t.pos[1], road[Math.Min(road.Count - 1, at + 2)].z });
            double v = Math.Abs(t.speed);
            y.Say("steer", Math.Clamp(Math.Atan2(to[0], -to[2]) * 1.8, -1, 1));
            // (Stuck: more boot.)
            y.Say("throttle", v < 1 ? 1 : v < 3.5 ? 0.6 : 0);
            y.Say("brake", Math.Clamp((v - 4) * 0.4, 0, 1));
            y.Run(0.1);
        }
        return best;
    }

    static IEnumerable<Spot> Candidates(PlaceFiles p, List<Station> stations, bool bank, double ease)
    {
        var g = p.ground;
        var near = new List<Obstacle>();
        // (Taken in a shuffled but fixed order, so the spots are spread along the road.)
        var order = stations.Select((s, i) => (s, k: Math.Abs(Math.Sin(i * 12.9898 + 4.1) * 43758.5453) % 1)).OrderBy(q => q.k).Select(q => q.s);
        foreach (var st in order)
        {
            if (st.along < 90 || M.len2(st.x - p.bx, st.z - p.bz) < 80) continue;
            double h0 = g.Height(st.x, st.z), ux = st.ux, uz = st.uz, rx = -uz, rz = ux;
            double H(double a, double o) => g.Height(st.x + ux * a + rx * o, st.z + uz * a + rz * o);
            if (Math.Abs(H(6, 0) - H(-6, 0)) / 12 > 0.08 * ease || Math.Abs(H(0, 1.2) - H(0, -1.2)) / 2.4 > 0.07 * ease) continue;
            if (Enumerable.Range(-3, 7).Any(k => Math.Abs(H(k * 2, 0) - h0 - (H(6, 0) - H(-6, 0)) * k / 6) > 0.35 * ease)) continue;
            foreach (int side in new[] { 1, -1 })
            {
                foreach (double lat in bank ? new[] { 16.0, 13, 11, 9 } : new[] { 5.5, 6.5 })
                {
                    double x = st.x + rx * side * lat, z = st.z + rz * side * lat, h = g.Height(x, z), drop = h0 - h;
                    if (bank ? drop < 2.2 || drop > 11 : Math.Abs(drop) > 1.1 * ease) continue;
                    double across = (H(0, side * (lat - 1.5)) - H(0, side * (lat + 1.5))) / 3, along = (H(2.5, side * lat) - H(-2.5, side * lat)) / 5;
                    double slope = Math.Atan(M.len2(across, along)) / DEG;
                    if (slope > (bank ? 27 : 10 * ease) || Math.Abs(along) > 0.25) continue;
                    if (g.Softness(x, z) > 0.5 || g.WaterAt(x, z, out _, out double w, out _, out _) && w > 0.05) continue;
                    if (p.buildings.Any(b => M.len2(b[0] - x, b[1] - z) < 20)) continue;
                    // Nothing steeper than a truck can be wound up, and nothing standing in the way.
                    bool clear = true;
                    for (double o = 1; o <= lat + 3 && clear; o += 0.5)
                    {
                        if (Math.Abs(H(0, side * o) - H(0, side * (o + 1))) > 0.9 * ease) clear = false;
                        double cx = st.x + rx * side * o, cz = st.z + rz * side * o;
                        foreach (var t in g.ObstaclesNear(cx, cz, 5, near)) if (M.len2(t.x - cx, t.z - cz) < 4 + t.r) { clear = false; break; }
                        if (clear && g.Rocks != null)
                            for (int i = 0; i < g.Rocks.BX.Length && clear; i++) if (M.len2(g.Rocks.BX[i] - cx, g.Rocks.BZ[i] - cz) < g.Rocks.BR[i] + 4) clear = false;
                    }
                    if (!clear) continue;
                    yield return new Spot { st = st, side = side, bank = bank, lat = lat, x = x, z = z, drop = drop, slope = slope };
                    break;
                }
            }
        }
    }

    /// <summary>A truck of the kind put over on her side there, let settle: her pose, or null if she does not stay over, or slides away.</summary>
    static double[] Settle(PlaceFiles p, Spot s, string kind)
    {
        var sim = new Simulation(p.ground);
        // Her roof away from the road, as one goes that has dropped a wheel off the edge; not quite along it.
        double jitter = (Math.Abs(Math.Sin(s.st.along * 3.7)) - 0.5) * 0.7;
        double yaw = Math.Atan2(-s.st.ux, -s.st.uz) + jitter;
        var t = sim.Add("a", s.x, s.z, yaw, "healthy", kind, s.side * 100 * DEG);
        t.pos[1] += 0.5;
        t.handbrake = true;
        var none = new List<Intent>();
        int calm = 0;
        for (int n = 0; n < 60 * 14 && calm < 90; n++)
        {
            sim.Step(none, DT);
            calm = M.len3(t.vel[0], t.vel[1], t.vel[2]) < 0.03 && M.len3(t.angVel[0], t.angVel[1], t.angVel[2]) < 0.03 ? calm + 1 : 0;
        }
        if (calm < 90 || RotatorCheck.Tilt(t) < 55 || M.len2(t.pos[0] - s.x, t.pos[2] - s.z) > 2.5) return null;
        return new[] { t.pos[0], t.pos[1], t.pos[2], t.quat[0], t.quat[1], t.quat[2], t.quat[3] };
    }

    static double Lateral(Spot s, double x, double z) => Math.Abs((x - s.st.x) * -s.st.uz + (z - s.st.z) * s.st.ux);

    /// <summary>The rotator on the road abreast of her: legs out, stood up on her wheels, wound to the road's edge.</summary>
    internal static bool Recover(PlaceFiles p, Spot s, string kind, double[] pose, out string how, out TruckState her)
    {
        var y = new RotatorCheck.Yard { sim = new Simulation(p.ground), other = "a" };
        double yaw = Math.Atan2(-s.st.ux, -s.st.uz), back = Data.Pack("drover").spec.crane.pivot[2];
        // (Her boom's foot abreast of the spot.)
        y.t = y.sim.Add("truck-1", s.st.x + s.st.ux * back, s.st.z + s.st.uz * back, yaw, "healthy", "drover");
        y.t.driver = "p1"; y.t.master = true;
        var o = her = y.o = y.sim.Add("a", pose[0], pose[2], 0, "healthy", kind);
        for (int k = 0; k < 3; k++) o.pos[k] = pose[k];
        for (int k = 0; k < 4; k++) o.quat[k] = pose[3 + k];
        o.handbrake = true; o.wreck = "job";   // (her brake from here is the game's own rule: Rumours.Tow)
        double Tilt() => RotatorCheck.Tilt(o);
        double Speed() => M.len3(o.vel[0], o.vel[1], o.vel[2]);
        y.Say("starter", 1); y.Run(3); y.Say("starter", 0); y.Say("handThrottle", 0.5); y.Run(1);
        if (!y.Hold("legsOut", () => y.t.jib.legLoad.All(l => l > 25000), 14) || RotatorCheck.Tilt(y.t) > 7) { how = $"the rotator will not stand ({RotatorCheck.Tilt(y.t):0} deg)"; return No(how, s, kind); }
        var P = Data.SpecOf(y.t).crane.pivot;
        (double r, double deg) To() { var d = Vehicle.WorldToDesign(y.t, o.pos); return (M.len2(d[0] - P[0], d[2] - P[2]), Math.Atan2(d[0] - P[0], -(d[2] - P[2])) / DEG); }
        void Aim(double over)
        {
            var (r, deg) = To();
            y.Slew(deg);
            double ext = Math.Clamp(r * over / Math.Cos(48 * DEG) - 4.6, 0.5, 5.4);
            y.Luff(Math.Clamp(Math.Acos(Math.Clamp(r * over / (4.6 + ext), -1, 1)) / DEG, 12, 66));
            y.Boom(ext);
        }
        bool Hook(string name) => y.Hook(0, name);
        void Off() => y.Unhook(0);
        void Look(string w) { if (Environment.GetEnvironmentVariable("SPOT") != null) Console.WriteLine($"    {w}: t {y.sim.time:0} lateral {Lateral(s, o.pos[0], o.pos[2]):0.0} r {To().r:0.0} tilt {Tilt():0} y {o.pos[1] - y.t.pos[1]:0.0} cable {y.t.winch.cable:0.0} moment {y.t.jib.moment:0.00} tension {y.t.winch.tension / 1000:0} rpm {y.t.engine.rpm:0} luff {y.t.jib.luff / DEG:0} ext {y.t.jib.ext:0.0} hook {y.t.winch.hook} {y.t.winch.anchor}"); }
        Aim(0.75);
        int goes = 0;
        for (; goes < 4 && Tilt() > 30; goes++)
        {
            var pts = Tilt() > 135 ? new[] { "left", "right" } : new[] { "roofLeft", "roofRight" };
            double High(string n) => Vehicle.TowPointWorld(y.sim.trucks, "a/" + n).at[1];
            string on = Tilt() > 135 ? pts.OrderByDescending(n => Lateral(s, Vehicle.TowPointWorld(y.sim.trucks, "a/" + n).at[0], Vehicle.TowPointWorld(y.sim.trucks, "a/" + n).at[2])).First() : pts.OrderByDescending(High).First();
            if (!Hook(on)) { how = "no hook on"; return No(how, s, kind); }
            double start = Tilt();
            y.Hold("hoistIn", () => Tilt() < Math.Min(28, start - 60) || y.t.jib.moment > 1, 50);
            y.Hold("hoistOut", () => y.t.winch.tension < 200 && Speed() < 0.05, 30);
            Off();
            y.Run(1);
        }
        if (Tilt() > 35) { how = $"not stood up ({Tilt():0} deg)"; return No(how, s, kind); }
        double from = Lateral(s, o.pos[0], o.pos[2]);
        // Slung round her middle and wound up toward the boom's head, which stands no further out than her weight can be held:
        // she drags up the bank under it, then hangs clear, and is boomed in to the road's edge.
        double holds = Math.Min(8.5, 0.8 * Data.SpecOf(y.t).crane.moment / (Data.SpecOf(o).mass * 9.81));
        for (int go = 0; go < 4 && Lateral(s, o.pos[0], o.pos[2]) > 4.2; go++)
        {
            Aim(Math.Min(1, holds / To().r));
            if (!Hook("slingMid")) { how = "no slings on"; return No(how, s, kind); }
            y.Hold("hoistIn", () => o.pos[1] > y.t.pos[1] + 0.5 || y.t.jib.moment > 1 || y.t.winch.cable < 0.8, 60);
            Look("lifted");
            y.Hold("jibUp", () => To().r < 4.2 || y.t.jib.luff > 67 * DEG, 40);
            y.Hold("jibIn", () => To().r < 4.2 || y.t.jib.ext < 0.1, 30);
            y.Run(1);
            Look("wound");
            y.Hold("hoistOut", () => y.t.winch.tension < 200 && Speed() < 0.05, 30);
            Off();
            y.Run(1.5);
            Look("let go");
        }
        y.Run(2);
        double lat = Lateral(s, o.pos[0], o.pos[2]);
        how = $"over in {goes}, from {from:0.0} m to {lat:0.0} m, {Tilt():0} deg; the rotator leaned {y.peakTilt:0} deg; {y.sim.time:0} s";
        return Tilt() < 20 && lat < 4.4 && y.peakTilt < 14 || No(how, s, kind);
    }
    static bool No(string how, Spot s, string kind) { if (Environment.GetEnvironmentVariable("SAY") != null) Console.WriteLine($"  NO {(s.bank ? "bank" : "verge")} {s.st.along:0} m, {s.lat:0.0} out, {s.drop:0.0} down, {s.slope:0} deg, {kind}: {how}"); return false; }

    /// <summary>The spots the file has, but for the kinds left out.</summary>
    static List<Spot> Read(string root, string id, string[] without)
    {
        var l = new List<Spot>();
        foreach (var e in JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "data/places", id, "jobs.json"))).RootElement.GetProperty("sites").EnumerateArray())
        {
            var s = new Spot { bank = e.GetProperty("bank").GetBoolean(), drop = e.GetProperty("drop").GetDouble(), st = new Station { x = e.GetProperty("at")[0].GetDouble(), z = e.GetProperty("at")[1].GetDouble(), along = e.GetProperty("road").GetDouble() } };
            foreach (var q in e.GetProperty("poses").EnumerateObject()) if (!without.Contains(q.Name)) s.poses[q.Name] = q.Value.EnumerateArray().Select(v => v.GetDouble()).ToArray();
            if (s.poses.Count > 0) l.Add(s);
        }
        return l;
    }

    static void Prove(string root, string id)
    {
        var p = PlaceFiles.Load(root, id);
        if (!File.Exists(Path.Combine(root, "data/places", id, "jobs.json"))) return;
        var spots = Read(root, id, Array.Empty<string>());
        int good = 0, bad = 0;
        foreach (var s in spots)
        {
            Bearing(p, s.st);
            foreach (var kind in s.poses.Keys.ToList())
            {
                if (Recover(p, s, kind, s.poses[kind], out string how, out _)) { good++; continue; }
                bad++;
                s.poses.Remove(kind);
                Console.WriteLine($"{id}: struck out, {(s.bank ? "bank" : "verge")} {s.st.along:0} m, {kind}: {how}");
            }
        }
        spots.RemoveAll(s => s.poses.Count == 0);
        Console.WriteLine($"{id}: {good} proved, {bad} struck out, {spots.Count} spots");
        if (bad > 0) Write(root, id, p, spots);
    }

    /// <summary>Which way the road runs at a spot taken from the file.</summary>
    internal static void Bearing(PlaceFiles p, Station st)
    {
        int k = Enumerable.Range(0, p.route.Length).OrderBy(i => M.len2(p.route[i][0] - st.x, p.route[i][1] - st.z)).First();
        k = Math.Clamp(k, 1, p.route.Length - 2);
        double ux = p.route[k + 1][0] - p.route[k - 1][0], uz = p.route[k + 1][1] - p.route[k - 1][1], l = M.len2(ux, uz);
        st.ux = ux / l; st.uz = uz / l;
    }

    static void Write(string root, string id, PlaceFiles p, List<Spot> spots)
    {
        var ci = CultureInfo.InvariantCulture;
        string F(double v, string f = "0.###") => v.ToString(f, ci);
        var b = new StringBuilder();
        b.Append($"{{\n  \"note\": \"Where a casualty can lie, each proved in the model (tests/Golden -- --jobsites; docs/JOBS.md). The web game's frame. at: the road abreast of her; road: metres by road from the barn; drop: metres below the road; poses: each kind's settled place (x, y, z) and turn (quaternion).\",\n  \"sites\": [");
        for (int i = 0; i < spots.Count; i++)
        {
            var s = spots[i];
            b.Append(i == 0 ? "\n" : ",\n").Append($"    {{ \"bank\": {(s.bank ? "true" : "false")}, \"at\": [{F(s.st.x, "0.#")}, {F(s.st.z, "0.#")}], \"road\": {F(s.st.along, "0")}, \"drop\": {F(Math.Max(0, s.drop), "0.#")}, \"poses\": {{ ")
                .Append(string.Join(", ", s.poses.Select(q => $"\"{q.Key}\": [{string.Join(", ", q.Value.Select((v, k) => F(v, k < 3 ? "0.##" : "0.#####")))}]"))).Append(" } }");
        }
        b.Append("\n  ]\n}\n");
        File.WriteAllText(Path.Combine(root, "data/places", id, "jobs.json"), b.ToString());
    }
}
