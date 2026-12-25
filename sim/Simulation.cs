using System.Linq;
using System;
using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>A player's wish for a truck (the web game's core/intents.ts): a control and its value.</summary>
public sealed class Intent
{
    public string playerId, targetId, control, @ref;
    public double value;
    public double[] args;
    /// <summary>Which of a rotator's lines it is for (0 her first, as any truck's winch): hooks, hoist, tackle.</summary>
    public int line;
}

/// <summary>
/// The world stepped (the web game's sim/simulation.ts, the parts of it that drive a truck): players
/// send intents; this is the only thing that changes the state. A fixed tick (1/60 s), each truck
/// moved in `substeps` smaller steps inside it. A truck standing dead with nobody at her sleeps.
/// Not ported yet: the weather and some of the rest of the game's systems.
/// </summary>
public sealed class Simulation
{
    public readonly Ground ground;
    public readonly Dictionary<string, TruckState> trucks = new();
    /// <summary>The tools and supplies (the web game's WorldState.items): sim/Items.cs.</summary>
    public readonly Dictionary<string, ItemState> items = Items.NewItems();
    /// <summary>Parts off the trucks (the web game's WorldState.parts): sim/Loose.cs.</summary>
    public readonly Dictionary<string, LoosePart> parts = new();
    /// <summary>What the ground remembers of the wheels: the web game's dig map, or the soil map (give one).</summary>
    public readonly IDig dig;
    /// <summary>The barn's overhead crane (sim/Gantry.cs), if the place has a barn: give one.</summary>
    public Gantry gantry;
    /// <summary>The barn's workshop: its mains, stands, parts washer and pallets (sim/Workshop.cs), if the place has a barn: give one.</summary>
    public Workshop workshop;
    /// <summary>The money in hand (£), the last things it went on or came from (newest first), and what each tool has used but not yet been charged for.</summary>
    public double money = Data.Config.shop?.budget ?? 0;
    public readonly List<(string what, double pounds)> ledger = new();
    public readonly Dictionary<string, double> spend = new();
    /// <summary>The breaker's yard's deal of used parts (sim/Shop.cs), and how many of each have been sold.</summary>
    public int shopSeed = 1;
    public readonly Dictionary<string, int> sold = new();
    public void Charge(string what, double pounds)
    {
        money -= pounds;
        if (ledger.Count > 0 && ledger[0].what == what) ledger[0] = (what, ledger[0].pounds - pounds);
        else ledger.Insert(0, (what, -pounds));
        if (ledger.Count > 30) ledger.RemoveAt(30);
    }
    /// <summary>Paid for, if there is the money.</summary>
    public bool Pay(string what, double pounds) { if (pounds > money) return false; Charge(what, pounds); return true; }
    /// <summary>The recovery kit lying about or in hands (the web game's WorldState.kit): so far planks off the barn's shelves (sim/Planks.cs).</summary>
    public readonly Dictionary<string, KitPiece> kit = new();
    public double time;
    public long tick;
    /// <summary>What the model said happened (a stall, a gear, the winch slipping), for sound; cleared by whoever reads it.</summary>
    public readonly List<(string kind, string truck)> events = new();
    readonly Dictionary<string, double> still = new();
    string about;
    readonly List<Obstacle> others = new();
    const double CRANE_HANG = 0.8;

    public Simulation(Ground ground, IDig dig = null)
    {
        this.ground = ground;
        this.dig = dig ?? new DigMap();
    }

    /// <summary>Trucks added carry their recovery kit (the game's; the golden traces' trucks carry none, as the web game's tests).</summary>
    public bool CarryKit;

    public TruckState Add(string id, double x, double z, double yaw, string condition = "healthy", string kind = "ranger", double roll = 0, Decay decay = null)
    {
        var t = Vehicle.NewTruck(ground, id, x, z, yaw, condition, kind, roll, decay);
        trucks[id] = t;
        // (Her recovery kit stowed on her: a player's truck, `truck-<n>`, as the web game's `carriesKit`.)
        if (CarryKit && System.Text.RegularExpressions.Regex.IsMatch(id, @"^truck-\d+$")) Planks.NewKit(kit, t);
        return t;
    }

    readonly HashSet<string> resting = new();
    /// <summary>A truck put down far from anybody is left asleep, not stepped, until somebody comes near (WakeOnce) or something is done to her.</summary>
    public void Rest(string id) { still[id] = double.MaxValue; resting.Add(id); }
    /// <summary>One left resting wakes, settles onto the ground and sleeps again as any truck does.</summary>
    public bool Resting(string id) => resting.Contains(id);
    public void WakeOnce(string id) { if (resting.Remove(id)) still.Remove(id); }

    void Emit(string kind) => events.Add((kind, about));
    /// <summary>How far each truck's primer and stop lever have been worked since their last sound.</summary>
    readonly Dictionary<string, double> primeTravel = new(), stopTravel = new();

    public void Step(IReadOnlyList<Intent> intents, double dt)
    {
        // (The ground anchors lying on the ground are anchors as trees are: sim/Planks.cs UseKitAnchors.)
        if (kit.Count > 0) Planks.UseKitAnchors(kit, ground);
        foreach (var i in intents)
        {
            Apply(i);
            still.Remove(i.targetId);
            if (kit.Count > 0) Planks.UseKitAnchors(kit, ground);
        }
        // The barn's overhead crane (sim/Gantry.cs): its motors, and its wire on whatever truck is on its hook.
        gantry?.Step(this, dt);
        if (gantry?.hook != null) still[gantry.hook.truck] = 0;
        int n = Data.Config.tick.substeps;
        // The kinetic ropes' pulls for this tick (sim/Rope.cs).
        if (kit.Count > 0) Rope.Step(kit, trucks, dt, Emit);
        // A truck is pulled only while another's hook is on her (the pull itself is set by the puller's step, each tick).
        foreach (var t in trucks.Values)
        {
            if (t.pulls != null)
                foreach (var key in new List<string>(t.pulls.Keys))
                {
                    int cut = key.LastIndexOf('#');
                    var w = trucks.TryGetValue(key[..cut], out var o) ? o.Line(int.Parse(key[(cut + 1)..])) : null;
                    if (w == null || w.hook != "anchored" || w.anchor?.StartsWith(t.id + "/") != true) t.pulls.Remove(key);
                }
            if (t.pulled != null && !trucks.Values.Any(o => o.winch.hook == "anchored" && o.winch.anchor != null && o.winch.anchor.StartsWith(t.id + "/"))) t.pulled = null;
        }
        // The lifting bags: filled by an exhaust, pushing up on what is over them (sim/LiftBag.cs).
        if (kit.Count > 0) LiftBag.Step(kit, trucks, ground, dt);
        // The planks lying whole on the ground, for the wheels (sim/Planks.cs).
        var planks = kit.Count > 0 ? Planks.Lines(kit, ground, dig) : null;
        foreach (var t in trucks.Values)
        {
            about = t.id;
            bool idle = Idle(t);
            double stillFor = idle ? (still.TryGetValue(t.id, out var s0) ? s0 : 0) + dt : 0;
            still[t.id] = stillFor;
            if (stillFor > Data.Config.tick.sleepAfter)
            {
                t.vel[0] = t.vel[1] = t.vel[2] = 0;
                t.angVel[0] = t.angVel[1] = t.angVel[2] = 0;
                continue;
            }
            // The other trucks are solid to this one: three posts along each one's length.
            others.Clear();
            foreach (var o in trucks.Values) if (o != t) AsPosts(o, others);
            t.cargo = Loose.CargoOn(parts, t) is > 0 and var load ? load : null;
            Vehicle.StepJib(t, dt);
            var wasPos = (double[])t.pos.Clone();
            var wasQuat = (double[])t.quat.Clone();
            for (int k = 0; k < n; k++) Vehicle.Step(t, dt / n, ground, Emit, others.Count > 0 ? others : null, dig, planks, trucks);
            Mend(t, wasPos, wasQuat);
            Items.StepItems(items, t);
        }
        about = null;
        // Heavy parts on crane hooks: out of a truck once their bolts are out and they are lifted, into one let down into it.
        if (parts.Count > 0 || trucks.Values.Any(o => o.winch.hook == "anchored") || gantry?.hook?.place != null)
        {
            foreach (var id in (Hoist.FreeParts(this) ?? new()).Concat(Hoist.SeatLoads(this) ?? new()).Append(gantry?.Parts(this)))
                if (id != null) { about = id; Emit("clunk"); about = null; still.Clear(); }
        }
        if (kit.Count > 0) { Planks.StepAnchors(kit, trucks.Values, ground, dt); Planks.StepStraps(kit, trucks.Values, dt, Emit); Planks.Step(kit, ground, dt, Emit); }
        dig.Step(dt);
        OilChange.Step(items, trucks.Values, dt);
        if (tick % 60 == 0) Restore.Step(this);
        time += dt;
        tick++;
    }

    /// <summary>
    /// A truck with a number in her place or motion that is not a number is put back where she was
    /// before this tick, standing still (the web game's mendTruck, for her place, turn and motion
    /// only), and the log says so once.
    /// </summary>
    static void Mend(TruckState t, double[] wasPos, double[] wasQuat)
    {
        bool bad = false;
        foreach (var a in new[] { t.pos, t.quat, t.vel, t.angVel }) foreach (var v in a) if (!double.IsFinite(v)) bad = true;
        if (!bad) return;
        Array.Copy(wasPos, t.pos, 3);
        Array.Copy(wasQuat, t.quat, 4);
        Array.Clear(t.vel);
        Array.Clear(t.angVel);
        if (!told) Console.Error.WriteLine($"[sim] {t.id}: not a number in her motion; put back");
        told = true;
    }
    static bool told;

    static void AsPosts(TruckState t, List<Obstacle> into)
    {
        var B = Data.SpecOf(t).body;
        foreach (var z in B.posts)
        {
            var p = Vehicle.DesignToWorld(t, new[] { 0, 1, z });
            into.Add(new Obstacle { x = p[0], z = p[2], r = B.postRadius });
        }
    }

    bool Idle(TruckState t)
    {
        var e = t.engine;
        var y = t.systems;
        var T = Data.SpecOf(t);
        if (t.driver != null || t.passenger != null || t.pulled != null || t.snatch != null || t.pulls is { Count: > 0 }) return false;
        // (A rotator's other lines out, or being worked.)
        if (t.lines != null) foreach (var w in t.lines) if (w.hook != "home" || w.lever != 0) return false;
        // (On the barn's overhead crane's hook: sim/Gantry.cs.)
        if (t.slung != null) return false;
        // (A lifting bag pushing on her: sim/LiftBag.cs.)
        if (t.haul != null && t.haul.Count > 0) return false;
        if (t.jib != null && (t.jib.turn != 0 || t.jib.raise != 0 || t.jib.brace != 0 || t.jib.tele != 0 || t.winchLever != 0)) return false;
        // (Her spade anchor winding, or holding against a pull: sim/Spade.cs.)
        if (Spade.Busy(t)) return false;
        if (t.ctis != 0 && T.ctis != null) return false;
        if (t.winch.hook != "home" || e.running || e.cranking || e.through != null && e.through != 0 || Math.Abs(e.rpm) >= 1 || t.starter) return false;
        if (y.bleedOpen || y.boost || t.parts.drain || ((y.sumpOpen || y.filterOff) && y.oilLevel > 0) || (y.ether ?? 0) != 0) return false;
        if (y.coolant > 0 && Parts.FaultIn(t, "radiator", "leak") > 0) return false;
        if (y.oilLevel > 0 && Parts.FaultIn(t, "engine", "leak") > 0) return false;
        for (int k = 0; k < t.wheels.Count; k++)
            if (t.wheels[k].pressure > 0 && (Parts.FaultIn(t, "wheel" + k, "perished") > 0 || Parts.FaultIn(t, "wheel" + k, "punctured") > 0)) return false;
        return y.temp < T.cooling.ambient + 3 && M.len3(t.vel[0], t.vel[1], t.vel[2]) < 0.05 && M.len3(t.angVel[0], t.angVel[1], t.angVel[2]) < 0.05;
    }

    /// <summary>Her cab light lit (domeLight.ts `domeLit`): switched on at its lens, through the master switch. (The doors' switches come with the doors.)</summary>
    public static bool DomeLit(TruckState t) => t.master && Data.SpecOf(t).trailer == null && t.dome;

    /// <summary>A cab-over's cab tipped forward (seats.ts `cabTipped`): tipped IS her bonnet open, both sides.</summary>
    public static bool CabTipped(TruckState t) => Data.SpecOf(t).cabTilt != null && t.bonnet[0];

    /// <summary>May this player work her pedals or (`hands`) her wheel and hand throttle: her driver, or anyone with nobody at her wheel.</summary>
    static bool AtWheel(TruckState t, string id, bool hands) => t.driver == id || (hands && t.passenger == id) || t.driver == null;

    public void Apply(Intent i)
    {
        // ---- the barn's overhead crane (sim/Gantry.cs): no truck needed ----
        if (gantry != null)
            switch (i.control)
            {
                case "pendant": // value 1: its remote taken in hand args[0] (0 left, 1 right); 0: let go (it goes back on its hook)
                    about = null;
                    if (gantry.TakePendant(i.playerId, i.value > 0.5, (int)(i.args != null && i.args.Length > 0 ? i.args[0] : 1))) Emit("click");
                    return;
                case "gantry": // args: the pendant's buttons, bridge, trolley, hoist (each -1..1; hoist + winds in)
                    if (i.args != null && i.args.Length >= 3) gantry.Drive(this, i.playerId, i.args[0], i.args[1], i.args[2]);
                    return;
                case "gantryHook": // the pendant's latch: the hook on what is within reach of it, or off what it holds
                {
                    var did = gantry.Latch(this, i.playerId);
                    about = gantry.hook?.truck;
                    if (did != null) Emit("clunk");
                    return;
                }
            }
        if (Shopwork(i)) { about = null; return; }
        // ---- the recovery kit (sim/Planks.cs): no truck needed ----
        switch (i.control)
        {
            case "kitNew": // a piece off the barn's shelves into a hand: ref its kind, value the hand
                about = null;
                if (Planks.FromShelf(kit, i.@ref, i.playerId, (int)i.value) != null) Emit("click");
                return;
            case "kitShelf": // the piece in a hand (ref) back on the shelves
                about = null;
                Planks.ToShelf(kit, i.@ref, i.playerId);
                return;
            case "kitTake": // ref a piece on the ground into hand `value`; args where the feet are, for what that hand held, and 1 to take a lying bag by its hose
                about = null;
                Planks.Take(kit, i.@ref, i.playerId, (int)i.value, i.args != null && i.args.Length >= 2 ? new[] { i.args[0], i.args[1] } : null, trucks.ContainsKey, id => trucks.Values.Any(o => o.Through(id)), id => Planks.AnchorInUse(kit, trucks.Values, id), i.args != null && i.args.Length >= 3 && i.args[2] == 1);
                return;
            case "shovel": // ref the shovel; args x, z of the stroke (out of the ground if its blade is empty, onto it if full)
                about = null;
                if (i.args != null && i.args.Length >= 2 && Planks.ShovelStroke(kit, dig, i.@ref, i.playerId, i.args[0], i.args[1], time)) { Emit("dig"); still.Clear(); }
                return;
            case "bagLay": // ref the lifting bag in a hand; args x, z, yaw: laid flat there, its hose kept in hand
                about = null;
                if (i.args != null && i.args.Length >= 3 && LiftBag.Lay(kit, i.@ref, i.playerId, i.args[0], i.args[1], i.args[2])) Emit("click");
                return;
            case "bagHose": // ref `bag|truck`: its hose onto that truck's tailpipe
            {
                about = null;
                var bp = (i.@ref ?? "").Split('|');
                if (bp.Length == 2 && LiftBag.HoseOn(kit, trucks, ground, bp[0], i.playerId, bp[1])) { Emit("click"); still.Clear(); }
                return;
            }
            case "ropeEnd": // ref `piece|tow hook`: an end of the kinetic rope onto a truck's tow hook
            {
                about = null;
                var parts = (i.@ref ?? "").Split('|');
                if (parts.Length == 2 && Rope.HookRope(kit, trucks, parts[0], i.playerId, parts[1])) { Emit("hookOn"); still.Clear(); }
                return;
            }
            case "kitRig": // ref `piece|anchor`: the strap round a tree or a post
            {
                about = null;
                var parts = (i.@ref ?? "").Split('|');
                if (parts.Length == 2 && Planks.RigStrap(kit, ground, parts[0], i.playerId, parts[1])) Emit("lever");
                return;
            }
            case "kitStow": // ref the piece in a hand, onto truck targetId (her kit's place)
                about = null;
                if (i.targetId != null && trucks.ContainsKey(i.targetId)) { Planks.Stow(kit, i.@ref, i.playerId, i.targetId); Emit("click"); }
                return;
            case "kitLay": // ref laid: args x, z, yaw
                about = null;
                if (i.args != null && i.args.Length >= 3 && kit.TryGetValue(i.@ref ?? "", out var lk) && lk.place == "held")
                {
                    Planks.Lay(kit, i.@ref, i.playerId, i.args[0], i.args[1], i.args[2]);
                    // (A plank put under a sleeping truck's wheel: she must feel it.)
                    if (lk.place == "laid") still.Clear();
                }
                return;
        }
        if (i.targetId == null || !trucks.TryGetValue(i.targetId, out var t)) return;
        var T = Data.SpecOf(t);
        double v = i.value;
        bool on = v > 0.5;
        about = t.id;
        switch (i.control)
        {
            case "board": // (a free seat, and nobody already sitting somewhere: seats.ts `seatBoardable`, `seatedAnywhere`)
                if (t.driver == null && T.trailer == null && !CabTipped(t) && !trucks.Values.Any(o => o.driver == i.playerId || o.passenger == i.playerId)) { t.driver = i.playerId; t.manned = true; }
                break;
            case "leave":
                if (t.passenger == i.playerId) t.passenger = null;
                if (t.driver == i.playerId) { t.driver = null; t.throttle = 0; t.brake = 0; t.starter = false; }
                break;
            case "steer":
                if (!AtWheel(t, i.playerId, true)) break;
                t.steer = M.clamp(v, -1, 1);
                if (T.track != null) t.levers = new[] { Math.Max(0, -t.steer), Math.Max(0, t.steer) };
                break;
            case "leverL":
            case "leverR":
            {
                if (T.track == null || !AtWheel(t, i.playerId, true)) break;
                var l = t.levers != null ? (double[])t.levers.Clone() : new double[2];
                l[i.control == "leverL" ? 0 : 1] = M.clamp(v, 0, 1);
                t.levers = l;
                t.steer = l[1] - l[0];
                break;
            }
            case "throttle": if (AtWheel(t, i.playerId, false)) t.throttle = M.clamp(v, 0, 1); break;
            case "brake": if (AtWheel(t, i.playerId, false)) t.brake = M.clamp(v, 0, 1); break;
            case "handThrottle": if (AtWheel(t, i.playerId, true)) t.handThrottle = M.clamp(v, 0, 1); break;
            case "handbrake":
            {
                double pull = M.clamp(v, 0, 1);
                if (t.handbrake != pull > 0) Emit("lever");
                t.handbrake = pull > 0;
                t.handPull = pull > 0 && pull < 1 ? pull : null;
                break;
            }
            case "gear":
            {
                // (A jammed selector: the lever will not move; each try works it a little freer, more with oil on it.)
                double jammed = Parts.FaultIn(t, "gearbox", "jammed");
                if (jammed > 0)
                {
                    var J = T.running.jam;
                    double left = Math.Max(0, jammed - (Parts.FaultIn(t, "gearbox", "oiled") > 0 ? J.oiled : J.dry));
                    Parts.SetFault(t, "gearbox", "jammed", left < 0.02 ? 0 : left);
                    Emit("lever");
                    break;
                }
                int g = (int)M.clamp(M.round(v), -1, T.gearbox.gears.Length - 2);
                if (g != t.gear)
                {
                    t.gear = g;
                    if (t.engine.running) { t.engine.clutch = 0; t.engine.locked = false; }
                    Emit("gear");
                }
                break;
            }
            case "range":
            {
                int r = on ? 1 : 0;
                if (r != t.range && (t.gear == 0 || Math.Abs(t.speed) < 0.6))
                {
                    t.range = r;
                    if (t.engine.running && t.gear != 0) { t.engine.clutch = 0; t.engine.locked = false; }
                    Emit("lever");
                }
                break;
            }
            case "fourWD": if (t.fourWD != on) Emit("lever"); t.fourWD = on; break;
            case "diffLock": if (t.diffLock != on) Emit("lever"); t.diffLock = on; break;
            case "master": t.master = on; break;
            // Her cab radio's channel (the web's cb set: up, down, straight to 16), round and round.
            case "cbUp": if (on) { t.cb = (t.cb ?? 16) % 16 + 1; Emit("click"); } break;
            case "cbDown": if (on) { t.cb = ((t.cb ?? 16) + 14) % 16 + 1; Emit("click"); } break;
            case "cb16": if (on) { t.cb = 16; Emit("click"); } break;
            case "lights": t.lights = on; break;
            case "starter": t.starter = on; break;
            case "stop": t.stop = on; break;
            case "gate": // her tail opened or shut (the web's simulation.ts; not if her tailgate is off her)
                if (t.gone.Contains("tailgate")) break;
                if (t.gate != on) Emit("lever");
                t.gate = on;
                break;
            case "winch": t.winchLever = M.sign(M.round(v)); break;
            case "spade": // her spade anchor's button at her tail: wind it down, or up again (sim/Spade.cs)
                if (!on || T.spade == null) break;
                {
                    var sp = Spade.Of(t);
                    sp.want = sp.want > 0.5 ? 0 : 1;
                }
                Emit("lever");
                break;
            case "hookTake": TakeHook(t, i.playerId, i.args, i.line); break;
            case "hookAt":
                if (i.line < t.LineCount() && t.Line(i.line) is { hook: "held" } hw && hw.holder == i.playerId && i.args != null) CarryHook(t, new[] { i.args[0], i.args[1], i.args[2] }, i.line);
                break;
            case "hookAttach": AttachHook(t, i.playerId, i.@ref, i.line); break;
            case "hookDrop": DropHook(t, i.playerId, i.line); break;
            case "reeve": // ref: a rigged strap: the cable of the hook in your hand through its block (or out of it again)
            {
                if (i.line >= t.LineCount()) break;
                var w = t.Line(i.line);
                var at = Planks.BlockAt(kit.TryGetValue(i.@ref ?? "", out var sk) ? sk : null, ground);
                if (w.hook != "held" || w.holder != i.playerId || w.hookPos == null || at == null) break;
                if (w.via?.strap == i.@ref) w.via = null;
                else if (M.len3(at[0] - w.hookPos[0], at[1] - w.hookPos[1], at[2] - w.hookPos[2]) < Data.Config.kit.strap.reeveReach) w.via = new ViaState { strap = i.@ref, at = at };
                else break;
                Emit("hookOn");
                break;
            }

            // ---- FIND AND FIX (stage 5, step 1: the web game's simulation.ts) ----
            // her caps and the battery locker's lid
            case "locker":
            case "fuelCap":
            case "radCap":
            case "oilCap":
            {
                // (No cap to work on a radiator that has been taken out.)
                if (i.control == "radCap" && t.gone.Contains("radiator")) break;
                if (t.parts.Get(i.control) != on) Emit("lever");
                t.parts.Set(i.control, on);
                break;
            }
            case "cabTilt":
            {
                // A cab-over's cab tipped forward off her engine, or let back down: a press changes it. Not with anyone in it.
                // (A press while it is still moving is not taken: the pump has it until it has gone all the way.)
                var tilt = T.cabTilt;
                if (tilt == null || !on || t.driver != null || t.passenger != null) break;
                if (t.cabMoved != null && time - t.cabMoved.Value < tilt.deg / tilt.rate) break;
                t.cabMoved = time;
                bool up = !t.bonnet[0];
                t.bonnet[0] = up; t.bonnet[1] = up;
                Emit("lever");
                break;
            }
            // ---- a wrecker's crane: each is a button held (1) and let go (0) ----
            case "dome": // her cab light's lens, pressed: on, or off again (domeLight.ts)
                if (!on || T.trailer != null) break;
                t.dome = !t.dome;
                Emit("click");
                break;
            case "ctis": // the AIR lever: -1 let down, 0 hold, 1 pump up (only a truck with the system; it stays where it is put)
                if (T.ctis != null)
                {
                    if (t.ctis != Math.Sign(Math.Round(v))) Emit("lever");
                    t.ctis = Math.Sign(Math.Round(v));
                }
                break;
            case "jibLeft":
            case "jibRight": if (t.jib != null) t.jib.turn = on ? (i.control == "jibRight" ? 1 : -1) : 0; break;
            case "jibUp":
            case "jibDown": if (t.jib != null) t.jib.raise = on ? (i.control == "jibUp" ? 1 : -1) : 0; break;
            case "jibOut":
            case "jibIn": if (t.jib != null) t.jib.tele = on ? (i.control == "jibOut" ? 1 : -1) : 0; break;
            case "legsOut":
            case "legsIn": if (t.jib != null) t.jib.brace = on ? (i.control == "legsOut" ? 1 : -1) : 0; break;
            case "hoistIn":
            case "hoistOut": // (a rotator's: the line it is for)
                if (i.line >= t.LineCount()) break;
                double lever = on ? (i.control == "hoistIn" ? 1 : -1) : 0;
                if (i.line == 0) t.winchLever = lever; else t.lines[i.line - 1].lever = lever;
                break;
            case "falls": // a rotator's line rove in this many parts through a tackle block at its hook (not while it is pulling)
                if (t.lines == null || i.line >= t.LineCount() || t.Line(i.line).tension > 500) break;
                {
                    var w = t.Line(i.line);
                    int was = Math.Max(1, w.falls), now = (int)Math.Clamp(Math.Round(v), 1, 3);
                    if (was == now) break;
                    // (Hooked on, the cable out is as much more as there are parts more.)
                    if (w.hook == "anchored")
                    {
                        if (w.via != null || Run(t, w.hookPos, i.line) * now > Winch.SpecOf(t, i.line).maxCable) break;
                        w.cable = w.cable / was * now;
                    }
                    w.falls = now;
                }
                Emit("hookOn");
                break;
            case "bonnetLeft":
            case "bonnetRight":
            {
                int side = i.control == "bonnetLeft" ? 0 : 1;
                if (T.cabTilt != null) break; // (she has no bonnet: her cab tips)
                if (t.gone.Contains(side == 1 ? "bonnetR" : "bonnetL")) break; // (no panel to shut)
                if (t.bonnet[side] != on) Emit("lever");
                t.bonnet[side] = on;
                break;
            }
            case "doorLeft":
            case "doorRight":
            {
                int side = i.control == "doorLeft" ? 0 : 1;
                if (t.gone.Contains(side == 1 ? "doorR" : "doorL")) break; // (no door to shut)
                if (t.doors[side] != on) Emit("lever");
                t.doors[side] = on;
                break;
            }
            case "bonnetLid": // a one-piece bonnet (the Scout's, the Laird's clamshell): both sides open and shut together
                if (t.gone.Contains("lid")) break;
                if (t.bonnet[0] != on) Emit("lever");
                t.bonnet[0] = on; t.bonnet[1] = on;
                break;
            // work on the engine's systems
            case "boost": t.systems.boost = on; break; // a booster pack's leads on, or off
            case "fitBatteries": t.systems.health = 1; t.systems.charge = 1; break; // the charged pair from the workbench
            case "addFuel": t.systems.tank = M.clamp(t.systems.tank + Math.Max(0, v), 0, T.fuelSystem.capacity); break; // litres poured in
            case "drainTap": // the drain tap under the fuel filter's glass bowl, opened or shut by hand
                if (t.parts.drain != on) Emit("lever");
                t.parts.drain = on;
                break;
            case "bleed": // the filter's bleed screw opened, or shut
                if (t.systems.bleedOpen != on) Emit("lever");
                t.systems.bleedOpen = on;
                break;
            case "prime": // a stroke of the lift pump's hand primer (value: how much of a full stroke)
            {
                Systems.PrimerStroke(T, t.systems, v);
                // (Heard once a stroke's worth has gone down: the diaphragm's thunk; from an open bleed screw, what came out.)
                primeTravel.TryGetValue(t.id, out double went);
                went += Math.Max(0, v);
                bool stroke = went >= Data.Config.audio.layers.fuel.stroke;
                if (stroke)
                {
                    Emit("prime");
                    if (t.systems.bleedOpen) Emit("spit");
                }
                primeTravel[t.id] = stroke ? 0 : went;
                break;
            }
            case "crack": // a diesel's injector nuts undone with the spanner, or done up (args[0]: one cylinder's; none: all). Bonnet open.
                if (Ignition.IsPetrol(T) || !(t.bonnet[0] || t.bonnet[1])) break;
                {
                    int n = T.engine.cylinders, all = (1 << n) - 1, was = t.systems.crackedNuts != 0 ? t.systems.crackedNuts : t.systems.cracked ? all : 0;
                    int now = was;
                    if (i.args == null || i.args.Length == 0) now = on ? all : 0;
                    else if ((int)i.args[0] is >= 0 and var c && c < n) now = on ? was | 1 << c : was & ~(1 << c);
                    if (now != was) Emit("lever");
                    t.systems.crackedNuts = now;
                    t.systems.cracked = now != 0;
                }
                break;
            case "selectorOil": if (Parts.FaultIn(t, "gearbox", "jammed") > 0) Parts.SetFault(t, "gearbox", "oiled", 1); break; // penetrating oil on the gear selector
            case "handbrakeAdjust": // a turn of the spanner on the handbrake's adjuster, under her
            {
                double slack = Parts.FaultIn(t, "axleRear", "slack");
                if (slack > 0) Parts.SetFault(t, "axleRear", "slack", Math.Max(0, slack - T.brakes.adjust));
                Emit("lever");
                break;
            }
            case "cleanPoints": Items.CleanPoints(items, t, i.playerId, v); break; // value: seconds of work this tick
            case "gaugeOn": if (Items.FitGauge(items, t, i.@ref, i.playerId, (int)M.round(v))) Emit("lever"); break; // ref: the gauge or the tester; value: the cylinder
            case "ether": Items.SprayEther(items, t, i.@ref, i.playerId, v); break; // ref: the can; value: seconds
            case "jackOn": // ref: the jack; value: the wheel
                if (Items.PlaceJack(items, t, ground, i.@ref, i.playerId, (int)M.round(v))) Emit("clunk");
                break;
            case "jack": // value: seconds worked, up (+) or let down (-); args[0]: the wheel
                if (i.args is { Length: > 0 }) Items.WorkJack(t, (int)M.round(i.args[0]), Math.Abs(v), v > 0);
                break;
            case "inflate": // the foot pump (or, let down, the tyre gauge's bleed) at a tyre: value seconds, args[0] the wheel
            case "deflate":
                if (i.args is { Length: > 0 }) Items.Tyre(items, t, i.playerId, (int)M.round(i.args[0]), v, i.control == "inflate");
                break;
            case "sumpPlug": if (OilChange.Plug(t, on)) Emit("lever"); break; // out (1) or in (0)
            case "oilFilter": if (OilChange.Filter(items, t, on, i.playerId, i.@ref)) Emit("lever"); break; // off (1), or a new one on (0; ref)
            case "panPut": if (OilChange.PanPut(items, t, i.@ref, i.playerId)) Emit("clunk"); break;
            case "trackSlack": // a track's tensioner backed off (1) or done up (0); args[0]: her left 0, right 1
                if (T.track == null || i.args is not { Length: > 0 }) break;
                {
                    int side = i.args[0] > 0.5 ? 1 : 0;
                    var S = t.slack ??= new TrackSlack();
                    if (S.on[side] != on) Emit("clunk");
                    S.on[side] = on;
                }
                break;
            case "wheelOil": // penetrating oil on a seized road wheel's hub (args[0]: the side)
            {
                string slot = i.args is { Length: > 0 } && i.args[0] > 0.5 ? "trackR" : "trackL";
                double seized = Parts.FaultIn(t, slot, "seized");
                if (seized > 0) Parts.SetFault(t, slot, "seized", Math.Max(0, seized - (T.track?.oilFrees ?? 1)));
                break;
            }
            case "trackLink": // ref: the spare link in a hand; args[0]: the side whose parted track it joins
            {
                string slot = i.args is { Length: > 0 } && i.args[0] > 0.5 ? "trackR" : "trackL";
                if (!items.TryGetValue(i.@ref ?? "", out var link) || link.kind != "link" || link.place != "held" || link.holder != i.playerId || link.amount < 1 || Parts.FaultIn(t, slot, "broken") <= 0) break;
                link.amount -= 1;
                if (link.amount < 1) items.Remove(link.id);
                // (Joined, it still lies off her: a thrown track.)
                Parts.SetFault(t, slot, "broken", 0);
                Parts.SetFault(t, slot, "thrown", 1);
                Emit("clunk");
                break;
            }
            case "stopOil": t.systems.stopOiled = true; break; // penetrating oil on the pump's stop lever
            case "stopWork": // the stop lever worked by hand (value: how much of a full push or pull)
            {
                bool seized = t.systems.stopSeized;
                Systems.WorkStopLever(T, t.systems, v);
                // (Rusted, it squeals as it is worked, less as it frees; and gives with a clunk.)
                if (seized)
                {
                    stopTravel.TryGetValue(t.id, out double went);
                    went += Math.Abs(v);
                    bool creak = went >= Data.Config.audio.layers.fuel.creak;
                    if (creak) Emit("squeal");
                    stopTravel[t.id] = creak ? 0 : went;
                    if (!t.systems.stopSeized) Emit("lever");
                }
                break;
            }
            case "addCoolant": t.systems.coolant = M.clamp(t.systems.coolant + Math.Max(0, v), 0, 1); break; // water poured into the radiator (fraction of a full one)
            case "addOil": t.systems.oilLevel = M.clamp(t.systems.oilLevel + Math.Max(0, v), 0, 1.1); break;
            // ---- tools and supplies (sim/Items.cs) ----
            case "itemTake": // ref: the item; value: the hand (0 left, 1 right)
                if (i.@ref != null) Items.TakeItem(items, trucks, t, i.@ref, i.playerId, v > 0.5 ? 1 : 0);
                break;
            case "itemDrop": // ref: the item; value 1: let go at its place on the truck
                if (i.@ref != null)
                {
                    string before = items.TryGetValue(i.@ref, out var b0) ? b0.place : null;
                    Items.DropItem(items, t, i.@ref, i.playerId, on);
                    if (items.TryGetValue(i.@ref, out var b1) && b1.place == "fitted" && before != "fitted") Emit("lever");
                }
                break;
            // ---- parts off her, and their bolts (sim/Loose.cs) ----
            case "bolt": // ref: the place on her; value: which bolt; args[0]: 1 turned out, 0 turned in (by whoever holds the tool for it)
                if (i.@ref != null && Loose.TurnBolt(items, t, i.@ref, (int)Math.Round(v), (i.args != null && i.args.Length > 0 ? i.args[0] : 1) > 0.5, i.playerId)) Emit("lever");
                break;
            case "partOff": // ref: the place on her; value: the hand (0 left, 1 right)
                if (i.@ref != null && Loose.TakeOff(parts, t, i.@ref, i.playerId, (int)Math.Round(v)) != null) { Emit("lever"); still.Clear(); }
                break;
            case "partTake": // ref: a part lying on the ground; value: the hand
                if (i.@ref != null) Loose.TakePart(parts, i.@ref, i.playerId, (int)Math.Round(v));
                break;
            case "partLay": // ref: the part; args: x, z, yaw
                if (i.@ref != null && i.args != null && i.args.Length >= 2) Loose.LayPart(parts, i.@ref, i.playerId, i.args[0], i.args[1], i.args.Length > 2 ? i.args[2] : 0);
                break;
            case "partFit": // ref: the part; onto this truck, at its place (args[0]: which wheel it is offered to)
                if (i.@ref != null && Loose.FitPart(parts, i.@ref, i.playerId, t, i.args is { Length: > 0 } ? "wheel" + (int)M.round(i.args[0]) : null)) { Emit("lever"); still.Clear(); }
                break;
            case "partStow": // ref: the part; args: x, z, yaw on her load floor (her design frame), and how high it lies on what is there
                if (i.args is { Length: >= 3 } && Loose.StowPart(parts, i.@ref ?? "", i.playerId, t, i.args[0], i.args[1], i.args[2], i.args.Length > 3 ? i.args[3] : 0)) { Emit("clunk"); still.Clear(); }
                break;
            case "pour": // ref: the can; value: litres this tick
                if (i.@ref != null) Items.PourItem(items, t, i.@ref, i.playerId, v);
                break;
        }
        about = null;
    }

    /// <summary>How many cells the restoration tool last held on her was changing (0: it does nothing there): for its sparks and its sound.</summary>
    public int worked;

    /// <summary>What the barn's workshop and the hands do to parts, and what is bought: no truck needed (sim/Workshop.cs, Restore.cs, Shop.cs, Hoist.cs). True: it was one of these.</summary>
    bool Shopwork(Intent i)
    {
        about = null;
        double v = i.value;
        var a = i.args ?? Array.Empty<double>();
        ItemState Mine(string id) => items.TryGetValue(id ?? "", out var it) && it.place == "held" && it.holder == i.playerId ? it : null;
        switch (i.control)
        {
            case "partStand": // ref `part|stand-n`: the part in a hand clamped in a work stand
            {
                var p = (i.@ref ?? "").Split('|');
                if (p.Length == 2 && workshop?.Mount(parts, p[0], i.playerId, p[1]) == true) Emit("clunk");
                return true;
            }
            case "standTurn": if (a.Length >= 2) Workshop.TurnPart(parts, i.@ref, a[0], a[1]); return true; // ref: the part; args: turned, rolled over (radians, by so much)
            case "wash": if (a.Length >= 3) workshop?.Wash(parts, i.@ref, i.playerId, a, v); return true; // ref: the part in a hand; args: where that hand is; value: seconds
            case "rebuild": // ref: the part lying; value: seconds a kit is worked at it
                if (workshop?.Rebuild(this, i.playerId, i.@ref, v) == "done") Emit("clunk");
                return true;
            case "restore": // ref `tool|truck/place` or `tool|part:id`; args: where on it (design frame); value: seconds
            {
                var p = (i.@ref ?? "").Split('|');
                if (p.Length != 2 || a.Length < 3 || Mine(p[0]) is not { } tool) return true;
                worked = TargetOf(p[1]) is { } w ? Restore.WorkAt(this, w, tool, a, v) : 0;
                return true;
            }
            case "paintColour": if (Mine(i.@ref) is { kind: "paint" } can) can.colour = (int)M.clamp(M.round(v), 0, Data.Config.restore.colours.Count - 1); return true;
            case "plug": // ref: a power tool in a hand; value: the socket (less than 0: pulled out)
                if (Mine(i.@ref) is { } pt) { if (v < 0) pt.plug = null; else if (workshop?.Plug(pt, i.playerId, (int)v) == true) Emit("click"); }
                return true;
            case "guide": // ref: the part on a hook; args: where the hands on it push it to
                if (a.Length >= 3 && parts.TryGetValue(i.@ref ?? "", out var hung)) Hoist.Guide(Hoist.LoadOf(this, hung), a);
                return true;
            case "partOrder": // ref `kind|place`; value: 0 new, 1 reconditioned, 2 used
            {
                var p = (i.@ref ?? "").Split('|');
                if (p.Length == 2 && Shop.Order(this, p[0], p[1], Shop.GRADES[(int)M.clamp(v, 0, 2)]) != null) Emit("click");
                return true;
            }
            case "itemNew": if (Shop.Buy(this, i.@ref, i.playerId, (int)v) != null) Emit("click"); return true; // ref: the supply's kind; value: the hand
        }
        return false;
    }
    /// <summary>What a restoration tool is at: `truck/place` on her, or `part:id`, off her.</summary>
    public WorkTarget? TargetOf(string to)
    {
        if (to.StartsWith("part:")) return parts.TryGetValue(to[5..], out var o) ? WorkTarget.Of(o) : null;
        int cut = to.IndexOf('/');
        return cut > 0 && trucks.TryGetValue(to[..cut], out var t) && !t.gone.Contains(to[(cut + 1)..]) ? WorkTarget.On(t, to[(cut + 1)..]) : null;
    }

    /// <summary>Where her winch cable leaves her (world): a wrecker's jib head, else her fairlead.</summary>
    public double[] Fairlead(TruckState t, int line = 0) => Vehicle.DesignToWorld(t, Vehicle.Leaves(t, line));

    /// <summary>Where her hook is when wound home (world): under a jib's head, or on her.</summary>
    public double[] HookHome(TruckState t, int line = 0)
    {
        var T = Data.SpecOf(t);
        if (!Winch.OnBoom(t, line)) return Vehicle.DesignToWorld(t, Winch.SpecOf(t, line).hookRest);
        var h = Vehicle.Leaves(t, line);
        return Vehicle.DesignToWorld(t, new[] { h[0], h[1] - Math.Max(T.crane.hookDrop, t.Line(line).cable), h[2] });
    }

    double Run(TruckState t, double[] p, int line = 0)
    {
        var f = Fairlead(t, line);
        var v = t.Line(line).via?.at;
        return v != null ? M.len3(v[0] - f[0], v[1] - f[1], v[2] - f[2]) + M.len3(p[0] - v[0], p[1] - v[1], p[2] - v[2]) : M.len3(p[0] - f[0], p[1] - f[1], p[2] - f[2]);
    }

    void TakeHook(TruckState t, string playerId, double[] at, int line)
    {
        if (line >= t.LineCount()) return;
        var w = t.Line(line);
        if (w.hook == "held" || Data.SpecOf(t).noWinch) return;
        // (Off a heavy part hung on it: only once that stands on something.)
        if (w.load != null)
        {
            if (!Hoist.Unhook(this, w.load)) return;
            w.hookPos = (double[])w.load.pos.Clone();
            w.load = null;
        }
        if (w.hook == "anchored") Emit("hookOff");
        w.hook = "held";
        w.holder = playerId;
        w.anchor = null;
        w.tension = 0;
        if (at != null) w.hookPos = new[] { at[0], at[1], at[2] };
        else if (w.hookPos == null) w.hookPos = HookHome(t, line);
    }

    void CarryHook(TruckState t, double[] at, int line)
    {
        var W = Winch.SpecOf(t, line);
        var w = t.Line(line);
        var f = Fairlead(t, line);
        double d = Run(t, at, line) * Math.Max(1, w.falls);
        if (d > W.maxCable + 0.5)
        {
            // Out of cable: it is pulled from your hand and drops at the cable's end.
            double k = W.maxCable / Math.Max(1, w.falls) / M.len3(at[0] - f[0], at[1] - f[1], at[2] - f[2]);
            double x = f[0] + (at[0] - f[0]) * k, z = f[2] + (at[2] - f[2]) * k;
            w.hook = "ground";
            w.holder = null;
            w.hookPos = new[] { x, ground.Height(x, z) + 0.06, z };
            w.cable = W.maxCable;
            Emit("hookOff");
            return;
        }
        w.hookPos = at;
    }

    void AttachHook(TruckState t, string playerId, string anchorId, int line)
    {
        if (line >= t.LineCount()) return;
        var w = t.Line(line);
        var W = Winch.SpecOf(t, line);
        if (w.hook != "held" || w.holder != playerId || w.hookPos == null) return;
        if (anchorId != null && anchorId.StartsWith("part:")) { if (Hoist.HookPart(this, t, line, playerId, anchorId[5..])) Emit("hookOn"); return; }
        // A post or a tree, or a tow point on another truck (through a snatch block, back on her own too).
        var anchor = ground.AnchorById(anchorId);
        var tow = anchor == null ? Vehicle.TowPointWorld(trucks, anchorId, w.via != null ? null : t.id)?.at : null;
        // (Lifting slings go round a truck that stands up, not one over on her side.)
        if (tow != null && !Slingable(anchorId)) return;
        if (anchor == null && tow == null) return;
        // (Never onto the tree the block is on.)
        if (w.via != null && anchor != null && kit.TryGetValue(w.via.strap, out var vs) && vs.anchor == anchor.id) return;
        var p = anchor != null ? ground.AnchorPoint(anchor) : tow;
        // (Slings: taken by either side of them, their eye being over her roof.)
        var hand = tow != null ? Kit.HandPlace(trucks, anchorId, p, w.hookPos) : p;
        if (M.len3(hand[0] - w.hookPos[0], hand[1] - w.hookPos[1], hand[2] - w.hookPos[2]) > W.hookReach + 0.6) return;
        double d = Run(t, p, line) * Math.Max(1, w.falls);
        if (d > W.maxCable) return;
        w.hook = "anchored";
        w.anchor = anchorId;
        w.holder = null;
        w.hookPos = p;
        // The cable lies as it was carried: just long enough, with a little slack.
        w.cable = Math.Min(W.maxCable, d + 0.15);
        Emit("hookOn");
    }

    /// <summary>Whether a hook could go on this point of a truck as she lies: any but a sling's eye, and that only while she stands within 40 degrees of upright.</summary>
    public bool Slingable(string @ref)
    {
        int cut = @ref.IndexOf('/');
        if (cut < 0 || !@ref.AsSpan(cut + 1).StartsWith("sling")) return true;
        return trucks.TryGetValue(@ref[..cut], out var o) && 1 - 2 * (o.quat[0] * o.quat[0] + o.quat[2] * o.quat[2]) > 0.77;
    }

    /// <summary>A tow point named `truck-1/rear` on this truck (world), or null.</summary>
    public double[] TowPoint(TruckState t, string @ref)
    {
        if (@ref == null || !@ref.StartsWith(t.id + "/")) return null;
        var pts = Data.SpecOf(t).towPoints;
        return pts != null && pts.TryGetValue(@ref.Substring(t.id.Length + 1), out var p) ? Vehicle.DesignToWorld(t, p) : null;
    }

    void DropHook(TruckState t, string playerId, int line)
    {
        if (line >= t.LineCount()) return;
        var w = t.Line(line);
        var W = Winch.SpecOf(t, line);
        bool boom = Winch.OnBoom(t, line);
        if (w.hook != "held" || w.holder != playerId || w.hookPos == null) return;
        w.via = null;
        w.holder = null;
        // A wrecker's, let go in the air under her jib's head: it hangs there on its cable.
        if (boom)
        {
            var head = Fairlead(t, line);
            double below = head[1] - w.hookPos[1];
            if (M.len2(head[0] - w.hookPos[0], head[2] - w.hookPos[2]) < CRANE_HANG && below > 0 && w.hookPos[1] > ground.Height(w.hookPos[0], w.hookPos[2]) + 0.3)
            {
                w.hook = "home";
                w.hookPos = null;
                w.cable = Math.Max(Data.SpecOf(t).crane.hookDrop, below);
                Emit("hookOn");
                return;
            }
        }
        var home = HookHome(t, line);
        if (!boom && M.len3(home[0] - w.hookPos[0], home[1] - w.hookPos[1], home[2] - w.hookPos[2]) < W.hookReach)
        {
            // Back on its rest on the bumper.
            w.hook = "home";
            w.hookPos = null;
            w.cable = W.minCable;
            Emit("hookOn");
            return;
        }
        w.hook = "ground";
        w.hookPos = new[] { w.hookPos[0], ground.Height(w.hookPos[0], w.hookPos[2]) + 0.06, w.hookPos[2] };
    }
}
