using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// One saved game per map (user://saves/&lt;map&gt;.json), as the web game keeps one per map (its sim/save.ts):
/// where you were (on foot, or in her seat) and her whole state (where she stands, her faults, what is off her,
/// fuel, switches). Written every `saveEvery` s, on going back to the menu or quitting, and when the headset
/// puts the game away. Taken back by the menu's Continue (or a map's Carry on); a new game starts in the barn.
/// On loading her engine is stopped and she is still, as the web game's load does.
/// The workshop is kept too (docs/RESTORE.md): the parts off the trucks and the work done on them, the tools and supplies, the money.
/// Not kept yet: the recovery kit laid out, the ground's ruts, the barn crane (a part on its hook is found on the floor).
/// </summary>
public static class GameSave
{
    public const int Version = 1;

    public sealed class Data
    {
        public int version = Version;
        public string map, kind;
        public long savedAt;
        public double time;
        public bool seated;
        public float[] at;
        public float yaw;
        public TruckState truck;
        /// <summary>The radio's tips and which wrecks this game has (scripts/RumourWorld.cs), and those you have come near, as they stand. None in an older save: new wrecks are dealt.</summary>
        public RumourState rumours;
        public System.Collections.Generic.List<TruckState> wrecks;
        /// <summary>The recovery jobs and what they have earned (scripts/JobWorld.cs); their casualties you have come near are among `wrecks`. None in an older save: new jobs are dealt.</summary>
        public JobState jobs;
        /// <summary>Your other trucks as they stand, and which truck you sit in (null: the first). None in an older save: the barn's second truck is as new.</summary>
        public System.Collections.Generic.List<TruckState> others;
        public string seat;
        /// <summary>The workshop as it stands: null in an older save, whose tools are at home and whose parts are gone.</summary>
        public Shed shed;
    }

    /// <summary>The loose parts, the tools and supplies, the money and what has been bought.</summary>
    public sealed class Shed
    {
        public double money;
        public int shopSeed;
        public System.Collections.Generic.Dictionary<string, int> sold = new();
        public System.Collections.Generic.Dictionary<string, double> spend = new();
        public System.Collections.Generic.Dictionary<string, LoosePart> parts = new();
        public System.Collections.Generic.Dictionary<string, ItemState> items = new();
    }

    public static Shed ShedOf(Simulation s) => new() { money = s.money, shopSeed = s.shopSeed, sold = new(s.sold), spend = new(s.spend), parts = new(s.parts), items = new(s.items) };

    /// <summary>The workshop put back into a game whose trucks are back already. What was in a hand is on the floor by you, a tool of yours with you.</summary>
    public static void Restock(Simulation s, Shed from, float[] at)
    {
        if (from == null) return;
        s.money = from.money;
        s.shopSeed = from.shopSeed;
        foreach (var (k, n) in from.sold) s.sold[k] = n;
        foreach (var (k, n) in from.spend) s.spend[k] = n;
        foreach (var (id, o) in from.parts)
        {
            if (o.where == "carried" && !s.trucks.ContainsKey(o.on ?? "")) o.where = "lost";
            if (o.where is "held" or "hook" or "lost") { o.where = "lying"; o.on = null; o.holder = null; o.lift = 0; o.at = new double[] { at[0] + 0.5 * s.parts.Count % 2, at[2] + 0.6 }; }
            s.parts[id] = o;
        }
        foreach (var (id, it) in from.items)
        {
            if (it.place == "held" || (it.place == "fitted" && !s.trucks.ContainsKey(it.on ?? ""))) { it.place = "home"; it.on = null; it.wheel = null; }
            it.holder = null;
            s.items[id] = it;
        }
    }

    static readonly JsonSerializerOptions Json = new()
    {
        IncludeFields = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Main sets this while a game that keeps a save is on: the menu's Start menu and Quit call it first.</summary>
    public static Action SaveNow;

    static string PathOf(string map) => $"user://saves/{map}.json";

    public static bool Has(string map) => map != null && FileAccess.FileExists(PathOf(map));

    /// <summary>When the map's save was written (unix seconds), or 0.</summary>
    public static long SavedAt(string map) => Load(map)?.savedAt ?? 0;

    public static void Write(Data d)
    {
        DirAccess.MakeDirRecursiveAbsolute("user://saves");
        d.savedAt = (long)Time.GetUnixTimeFromSystem();
        var text = JsonSerializer.Serialize(d, Json);
        // (Written beside and then moved over the old one: a game put away mid-write never leaves half a save.)
        var tmp = PathOf(d.map) + ".new";
        using (var f = FileAccess.Open(tmp, FileAccess.ModeFlags.Write))
        {
            if (f == null) { GD.PushWarning($"save: cannot write {tmp}"); return; }
            f.StoreString(text);
        }
        DirAccess.RenameAbsolute(tmp, PathOf(d.map));
    }

    public static Data Load(string map)
    {
        if (!Has(map)) return null;
        try
        {
            var d = JsonSerializer.Deserialize<Data>(FileAccess.GetFileAsString(PathOf(map)), Json);
            // (One from another version or map is set aside, never half-read: the web game's saveFits.)
            if (d == null || d.version != Version || d.map != map || d.truck == null || d.at == null) return null;
            return d;
        }
        catch (Exception e) { GD.PushWarning($"save for {map} not read: {e.Message}"); return null; }
    }

    /// <summary>Her state as loaded: stopped and still, nobody in her (the seat is taken again by the game).</summary>
    public static TruckState Settled(TruckState t)
    {
        Array.Clear(t.vel); Array.Clear(t.angVel);
        t.driver = t.passenger = null;
        t.throttle = t.handThrottle = t.brake = 0;
        t.starter = false;
        t.handbrake = true;
        t.speed = 0;
        Vehicle.Refit(t);   // (saved before she was a rotator: her other lines and legs)
        // (A hook left on another truck comes home: that truck may not be here.)
        for (int k = 0; k < t.LineCount(); k++)
            if (t.Line(k) is { hook: "anchored" } w0 && w0.anchor?.Contains('/') == true) { w0.hook = "home"; w0.anchor = null; w0.via = null; w0.cable = Winch.SpecOf(t, k).minCable; }
        t.pulled = null; t.pulls = null; t.haul = null; t.slung = null; t.scrape = null;
        if (t.engine != null) { t.engine.running = false; t.engine.cranking = false; t.engine.rpm = 0; t.engine.firing = 0; t.engine.torque = 0; t.engine.turbo = 0; }
        foreach (var w in t.wheels) w.omega = 0;
        return t;
    }
}
