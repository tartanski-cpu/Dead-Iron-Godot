using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace DeadIron.Sim;

/// <summary>The numbers of the rumours (data/rumours.json: the web's CONFIG.rumours, cb and notebook).</summary>
public sealed class RumourConfig
{
    public int projects, donors, open, channels, startChannel, general, notes;
    public double apart, barnReach, skew, spread, far, hold, depth, findWithin, donorRolled, shedChance, tipsFirst;
    /// <summary>How near you come before a wreck is woken in the model, and is drawn (m).</summary>
    public double wakeWithin, drawWithin;
    public double[] agesProject, agesDonor, tipsEvery;
    public List<string> shedKinds, kinds;
    public static RumourConfig FromJson(string json) => JsonSerializer.Deserialize<RumourConfig>(json, new JsonSerializerOptions { IncludeFields = true });
}

/// <summary>What the radio said of a wreck, and the wedge of the map it puts her in. Places are in the web game's frame (the paper map's), north -z.</summary>
public sealed class Rumour
{
    public string id, truck, text, title;
    /// <summary>"project" or "donor" (TruckState.wreck).</summary>
    public string what;
    public double heard, x, z, r;
    /// <summary>The wedge: from (x, z), a bearing range (degrees from north, clockwise) and a distance range (m); null for one come upon by chance.</summary>
    public double[] from, bearing, dist;
    /// <summary>Someone has come to her; come upon with no tip heard.</summary>
    public bool found, chance;
}

/// <summary>What the rumours keep from tick to tick, and in the saved game (the web's WorldState.rumours, cbHeard, cbNext, barnRadio).</summary>
public sealed class RumourState
{
    /// <summary>The game's number: which wrecks it has, and where.</summary>
    public double seed;
    public List<Rumour> list = new();
    /// <summary>Seconds spent listening, and at which of them the next tip comes.</summary>
    public double heard, next;
    /// <summary>The barn's own radio, switched on.</summary>
    public bool barnRadio;
}

public sealed class WreckSite { public double x, z, yaw; public string setting; public bool room; }

/// <summary>A wreck this game has: where she lies and what she is there for.</summary>
public sealed class DealtWreck
{
    public string id, what, kind;
    public WreckSite site;
    public bool shed, rolled;
    public Decay decay;
    /// <summary>Her own stream, for what is dealt of her after.</summary>
    public Func<double> r;
}

/// <summary>
/// RUMOURED WRECKS (the web game's sim/rumours.ts; docs/RUMOURS.md): the map marks no wreck. Each game deals a
/// few from a pool of sites on the place (data/places/&lt;id&gt;/wrecks.json, worked out from its ground by the web
/// game): PROJECTS nearly whole, sat a few years, and DONORS old and stripped, some on their side, the engine
/// solid. They are in the world from the start and may be come upon by chance, but the way to find one is the
/// RADIO: channel 16 on a cab's set, or the barn's set switched on. Each tip says, as a person would, which way
/// from the barn and roughly how far. The clock is time spent LISTENING, so no tip is missed for having the
/// radio off. A wreck is found when you come near her.
///
/// Checked against the web game's own deals and tips: tests/Golden --rumours.
/// </summary>
public sealed class Rumours
{
    public readonly RumourConfig C;
    public readonly List<WreckSite> Sites = new();
    /// <summary>The scene's frame plus (Ox, Oz) is the web game's (scripts/Place.cs).</summary>
    public readonly double Ox, Oz;
    /// <summary>The barn (web frame).</summary>
    public readonly double Bx, Bz;
    public RumourState S = new();
    /// <summary>The tip that has just come, for whoever writes it down (cleared by them).</summary>
    public Rumour Came;

    public const string PREFIX = "truck-wreck-";

    /// <param name="wrecksJson">data/places/&lt;id&gt;/wrecks.json.</param>
    public Rumours(RumourConfig c, string wrecksJson, double bx, double bz, double ox = 0, double oz = 0)
    {
        C = c; Bx = bx; Bz = bz; Ox = ox; Oz = oz;
        using var doc = JsonDocument.Parse(wrecksJson);
        foreach (var s in doc.RootElement.GetProperty("sites").EnumerateArray())
            Sites.Add(new WreckSite { x = s[0].GetDouble(), z = s[1].GetDouble(), yaw = s[2].GetDouble(), setting = new[] { "track", "trees", "open" }[s[3].GetInt32()], room = s[4].GetInt32() == 1 });
    }

    /// <summary>A fixed number in 0..1 from a place (the same place, the same number).</summary>
    static double Hash(double x, double z, double k)
    {
        double v = Math.Sin(x * 12.9898 + z * 78.233 + k * 37.719) * 43758.5453;
        return v - Math.Floor(v);
    }

    /// <summary>Which wrecks a game has, and where: projects then donors, `apart` m or more from each other, a mix of places.</summary>
    public List<DealtWreck> Deal(double seed)
    {
        var r = Decay.Stream(seed);
        r();
        var pool = Sites.ToList();
        for (int i = pool.Count - 1; i > 0; i--)
        {
            int j = (int)Math.Floor(r() * (i + 1));
            (pool[i], pool[j]) = (pool[j], pool[i]);
        }
        var taken = new List<WreckSite>();
        bool Free(WreckSite s) => taken.All(t => M.len2(t.x - s.x, t.z - s.z) >= C.apart);
        var o = new List<DealtWreck>();
        for (int n = 0; n < C.projects + C.donors; n++)
        {
            string what = n < C.projects ? "project" : "donor";
            // (The first project by a track, the next in the trees, the next anywhere; a donor in the trees or the open, off the tracks where it can be.)
            string want = what == "project" ? (n % 3) switch { 0 => "track", 1 => "trees", _ => null } : n % 2 == 1 ? "open" : "trees";
            var site = pool.Find(s => want != null && s.setting == want && Free(s))
                ?? (what == "donor" ? pool.Find(s => s.setting != "track" && Free(s)) : null) ?? pool.Find(Free);
            if (site == null) continue;
            taken.Add(site);
            string kind = C.kinds[(int)Math.Floor(r() * C.kinds.Count) % C.kinds.Count];
            var d = new DealtWreck { id = PREFIX + (n + 1), site = site, what = what, kind = kind };
            d.shed = what == "project" && site.room && C.shedKinds.Contains(kind) && Hash(site.x + seed * 0.001, site.z, 4) < C.shedChance;
            d.r = Decay.Stream(Math.Floor(r() * 1e9));
            d.decay = Decay.Deal(Math.Floor(d.r() * 1e9), what == "project" ? C.agesProject : C.agesDonor);
            d.rolled = what == "donor" && d.r() < C.donorRolled;
            o.Add(d);
        }
        return o;
    }

    /// <summary>
    /// A new game: its wrecks dealt from `seed` and put into the world, asleep where they lie (Simulation.Rest).
    /// A project is a truck left standing for years (her stop lever seized, air in her fuel); a donor's engine has gone solid.
    /// </summary>
    public void NewGame(Simulation sim, double seed)
    {
        S = new RumourState { seed = seed, next = C.tipsFirst };
        foreach (var d in Deal(seed))
        {
            double x = d.site.x - Ox, z = d.site.z - Oz;
            var t = sim.Add(d.id, x, z, d.site.yaw, d.rolled ? "rolled" : "abandoned", d.kind, d.rolled ? Math.PI / 2 : 0, d.decay);
            t.wreck = d.what;
            t.wreckAt = d.shed ? "shed" : d.site.setting;
            if (d.shed) t.shed = new[] { x, z, d.site.yaw };
            if (d.what == "donor") Parts.SetFault(t, "engine", "seized", 1);
            sim.Rest(d.id);
        }
    }

    /// <summary>The rumoured wrecks in the world (a recovery job's casualty is not one: sim/Jobs.cs).</summary>
    public static IEnumerable<TruckState> Wrecks(Simulation sim) => sim.trucks.Values.Where(t => t.wreck is "project" or "donor");
    public Rumour Of(string truck) => S.list.Find(r => r.truck == truck);

    public int Channel(TruckState t) => t.cb ?? C.startChannel;
    /// <summary>Her cab radio is on: with her master switch, and she has a cab.</summary>
    public static bool Live(TruckState t) => t.master && Data.SpecOf(t).trailer == null;

    /// <summary>Whether you are listening on channel 16: in a seat (`seat`, else null) with her set on and on 16, or near the barn (`x`, `z` web frame) with its set on. Null: yes; else why not.</summary>
    public string Refusal(TruckState seat, double x, double z)
    {
        if (seat != null)
        {
            if (!Live(seat)) return "The cab radio is dead: her master switch is off";
            return Channel(seat) != C.general ? $"The cab radio is on channel {Channel(seat)}: word of old trucks comes over {C.general}" : null;
        }
        if (M.len2(x - Bx, z - Bz) < C.barnReach) return S.barnRadio ? null : "The barn's radio is switched off (on the back wall, by the board)";
        return $"Word of old trucks comes over channel {C.general}: the radio in any cab, or the barn's";
    }

    /// <summary>The next wreck the radio could tell of (null: none left, or `open` tips already out unfound).</summary>
    public TruckState NextTip(Simulation sim)
    {
        if (S.list.Count(r => !r.found) >= C.open) return null;
        return Wrecks(sim).FirstOrDefault(t => Of(t.id) == null);
    }

    static readonly string[] POINTS = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
    /// <summary>A bearing (degrees from north) as a person says it.</summary>
    public static string Compass(double deg) => POINTS[(int)M.round((deg % 360 + 360) % 360 / 45) % 8];
    /// <summary>A distance as a person says it: "about 600 m", "about 1.5 km".</summary>
    public static string Roughly(double m)
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        if (m < 950) return $"about {(M.round(m / 100) * 100).ToString("0", ci)} m";
        double q = M.round(m / 250);
        return $"about {(q / 4).ToString(q % 4 == 0 ? "0" : q % 2 == 0 ? "0.0" : "0.00", ci)} km";
    }

    static readonly string[] WHO = { "A forester on the radio says", "Word from the hotel bar:", "The postie reckons", "A shepherd on the farm channel:", "Somebody at the fuel stop says", "The gamekeeper mentions" };
    static readonly Dictionary<string, string[]> WHERE = new()
    {
        ["track"] = new[] { "just off a track", "pulled off beside a track", "by the side of a track" },
        ["trees"] = new[] { "in among the trees", "grown in with the trees in the forest", "hidden in the woods" },
        ["open"] = new[] { "out in a field", "out on the hill on her own", "sat out in the open" },
        ["shed"] = new[] { "shut away in an old shed", "in a tumbledown byre", "under the roof of an old shed nobody uses" },
    };

    static string Name(string kind) => Data.Pack(kind).spec.name.Split(' ')[^1];

    /// <summary>What the radio says of a wreck at (x, z) (web frame), and the wedge it puts her in. `rise`: how much higher than the barn she lies (m); `r`: the tip's own luck.</summary>
    public Rumour TipFor(TruckState t, double x, double z, double rise, Func<double> r)
    {
        double dx = x - Bx, dz = z - Bz;
        double trueDeg = Math.Atan2(dx, -dz) * 180 / Math.PI, trueDist = M.len2(dx, dz);
        // The tip is a little off, both ways, as people's words are.
        double deg = trueDeg + (r() * 2 - 1) * C.skew;
        double dist = trueDist * (1 + (r() * 2 - 1) * C.far);
        double rad = deg * Math.PI / 180;
        string kind = Name(t.spec);
        bool rolled = 1 - 2 * (t.quat[0] * t.quat[0] + t.quat[2] * t.quat[2]) < 0.5;
        string Pick(string[] l) => l[(int)Math.Floor(r() * l.Length) % l.Length];
        string up = rise > 60 ? ", well up the hill" : rise < -30 ? ", down below the barn" : "";
        string state = t.wreck != "donor"
            ? Pick(new[] { "Near enough all there, by the sound of it: just sat a few years.", "Not been driven in years, but nobody has taken anything off her.", "Parked up and forgotten, they say. Could be a good one." })
            : rolled
                ? Pick(new[] { "Over on her side, years back, and left there. More rust than truck, but there will be good bits on her.", "Went over and was never righted. Not worth saving, but her parts might be." })
                : Pick(new[] { "Stripped half bare and rotting where she stands. Nothing to save but what is still bolted on.", "An old shell with the engine gone solid. Worth a look for parts." });
        string text = $"{Pick(WHO)} there is an old {kind} {Pick(WHERE[t.wreckAt ?? "open"])}, {Compass(deg)} of the barn, {Roughly(dist)} off{up}. {state}";
        var o = new Rumour
        {
            truck = t.id, text = text, what = t.wreck,
            title = $"{(t.wreck != "donor" ? "A" : "A wrecked")} {kind}: {Compass(deg)}, {Roughly(dist)}",
            x = M.round(Bx + Math.Sin(rad) * dist), z = M.round(Bz - Math.Cos(rad) * dist),
            from = new[] { Bx, Bz },
            bearing = new[] { M.round(deg - C.spread), M.round(deg + C.spread) },
            // (Always holding her, by `hold` m at least.)
            dist = new[] { Math.Floor(Math.Max(60, Math.Min(dist * (1 - C.depth / 2), trueDist - C.hold))), Math.Ceiling(Math.Max(dist * (1 + C.depth / 2), trueDist + C.hold)) },
        };
        o.r = M.round((o.dist[1] - o.dist[0]) / 2);
        return o;
    }

    /// <summary>The next tip, if there is one, written down as heard now.</summary>
    public Rumour Hear(Simulation sim)
    {
        var t = NextTip(sim);
        if (t == null) return null;
        int n = S.list.Count + 1;
        double x = t.pos[0] + Ox, z = t.pos[2] + Oz;
        double rise = sim.ground.Height(t.pos[0], t.pos[2]) - sim.ground.Height(Bx - Ox, Bz - Oz);
        var o = TipFor(t, x, z, rise, Decay.Stream(M.round(x * 31 + z * 17 + n * 7919)));
        o.id = $"rumour-{n}";
        o.heard = M.round(sim.time * 10) / 10;
        S.list.Add(o);
        return Came = o;
    }

    /// <summary>The listening time before the tip after tip number `n` (s): between `tipsEvery`'s two, the same for the same tip.</summary>
    public double Gap(int n) => C.tipsEvery[0] + (C.tipsEvery[1] - C.tipsEvery[0]) * Hash(n * 7.13, 3.7, 5);

    /// <summary>
    /// After each tick of the world: the listening clock and its tips, a wreck you have come to found, a wreck near
    /// you woken (she settles onto the ground as you come up), all twice a second. `at`: you (scene frame); `seat`:
    /// the truck you sit in, or null.
    /// </summary>
    public void Step(Simulation sim, double ax, double az, TruckState seat)
    {
        Tow(sim);
        long k = sim.tick % 30;
        double wx = ax + Ox, wz = az + Oz;
        if (k == 13 && Refusal(seat, wx, wz) == null)
        {
            S.heard += 0.5;
            // (No tip to tell: the clock waits at the gap's end for one.)
            if (S.heard >= S.next && NextTip(sim) != null)
            {
                S.next = S.heard + Gap(S.list.Count);
                Hear(sim);
            }
        }
        if (k != 7) return;
        foreach (var t in sim.trucks.Values)
        {
            if (t.wreck == null) continue;
            double d = M.len2(ax - t.pos[0], az - t.pos[2]);
            if (d < C.wakeWithin) sim.WakeOnce(t.id);
            if (d >= C.findWithin || t.wreck == "job") continue;
            var had = Of(t.id);
            if (had != null) { had.found = true; continue; }
            // (Come upon with no tip: put down as a rumour already found, so the maps have her.)
            int n = S.list.Count + 1;
            string kind = Name(t.spec);
            S.list.Add(new Rumour
            {
                id = $"rumour-{n}", truck = t.id, what = t.wreck, found = true, chance = true, r = 20,
                text = $"Come upon by chance: an old {kind}.", title = $"Found by chance: {kind}",
                heard = M.round(sim.time * 10) / 10, x = M.round(t.pos[0] + Ox), z = M.round(t.pos[2] + Oz),
            });
        }
    }

    /// <summary>
    /// A wreck nobody has sat in yet: her handbrake is off while a hook or a rope is made
    /// fast to her (someone has leant in and let it off), and on again when she is let go, so she can be towed and
    /// does not run away. Lifted clear in the slings it goes on as well, and stays on while she is slung: she is dragged
    /// up a bank on free wheels, but set down on a slope she stands where she is put.
    /// </summary>
    public static void Tow(Simulation sim)
    {
        foreach (var t in sim.trucks.Values)
        {
            if (t.wreck == null || t.manned) continue;
            bool fast = false, slung = false;
            foreach (var o in sim.trucks.Values)
                if (o != t && o.Holds(t.id)) { fast = true; slung |= o.Slings(t.id); }
            if (!fast)
                foreach (var p in sim.kit.Values)
                    if (p.kind == "rope" && p.place == "rigged" && (On(p.ends[0], t.id) || On(p.ends[1], t.id))) { fast = true; break; }
            if (!slung) t.hung = 0;
            else if (t.hung < CLEAR)
            {
                bool up = t.quat[0] * t.quat[0] + t.quat[2] * t.quat[2] < 0.15;
                foreach (var w in t.wheels) if (w.load > 0) up = false;
                t.hung = up ? t.hung + 1.0 / 60 : 0;
            }
            t.handbrake = !fast || t.hung >= CLEAR;
        }
    }
    /// <summary>How long clear of the ground before the brake is on (s): not for a bounce on the way up a bank.</summary>
    const double CLEAR = 1;
    static bool On(string end, string truck) => end != null && end.Length > truck.Length && end[truck.Length] == '/' && end.StartsWith(truck, StringComparison.Ordinal);
}
