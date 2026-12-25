using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using DeadIron.Sim;

namespace DeadIron.Golden;

/// <summary>
/// The workshop (docs/RESTORE.md), all by the intents the hands send: each kind of truck dealt as an old wreck, stripped to
/// her frame, her engine and gearbox out on the barn's crane; what was missing or worn ordered; every panel ground, welded,
/// beaten, primed and painted on the bench; put together again, and started. And the tools and faults one by one.
/// Usage: dotnet run -- --workshop [kind ...]
/// </summary>
public static class WorkshopCheck
{
    const double DT = 1.0 / 60;
    static int failed;
    static void Check(string what, bool ok, string detail = "") { if (!ok) failed++; Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}{(detail != "" ? ": " + detail : "")}"); }

    /// <summary>A barn on the flat, its crane and its workshop, and one truck in it.</summary>
    sealed class Barn
    {
        public Simulation sim;
        public TruckState t;
        public void Say(string control, double value = 1, string @ref = null, params double[] args) => sim.Step(new List<Intent> { new() { playerId = "me", targetId = t?.id, control = control, value = value, @ref = @ref, args = args.Length > 0 ? args : null } }, DT);
        /// <summary>The same without a tick going by (tools held for a long time, many at once).</summary>
        public void Do(string control, double value = 1, string @ref = null, params double[] args) => sim.Apply(new Intent { playerId = "me", targetId = t?.id, control = control, value = value, @ref = @ref, args = args.Length > 0 ? args : null });
        public void Wait(double s) { for (int n = 0; n < (int)Math.Round(s / DT); n++) sim.Step(new List<Intent>(), DT); }
        public void Have(string item) { if (sim.items[item].place != "held") Do("itemTake", 1, item); }
        public Barn(Ground ground, string kind, Decay decay, string condition)
        {
            sim = new Simulation(ground) { money = 1e6 };
            double x = 0, z = 70;
            sim.gantry = new Gantry(x, z, 0, ground.Height(x, z));
            sim.workshop = new Workshop(x, z, 0, ground.Height(x, z), Data.Config.made.barn);
            t = sim.Add("truck-1", x, z, 0, condition, kind, 0, decay);
            Wait(1);
        }

        public void Open(bool open)
        {
            if (t.bonnet[0] == open && t.bonnet[1] == open) return;
            if (Data.SpecOf(t).cabTilt != null) { Do("cabTilt"); Wait(Data.SpecOf(t).cabTilt.deg / Data.SpecOf(t).cabTilt.rate + 0.1); }
            else { Do("bonnetLeft", open ? 1 : 0); Do("bonnetRight", open ? 1 : 0); if (Loose.PlaceOf(t.spec, "lid") != null) Do("bonnetLid", open ? 1 : 0); }
        }
        public double Tilt => Math.Acos(M.clamp(1 - 2 * (t.quat[0] * t.quat[0] + t.quat[2] * t.quat[2]), -1, 1)) * 180 / Math.PI;
        public void Bolts(Place p, bool @out)
        {
            if (Loose.ToolFor(p) is not { } tool) return;
            Have(tool);
            for (int i = 0; i < p.bolts.Count; i++) Do("bolt", i, p.id, @out ? 1 : 0);
        }
        /// <summary>A wheel's corner jacked clear, or let down and the jack taken away.</summary>
        public void Jack(int wheel, bool up)
        {
            void Pump() { for (int k = 0; k < 900 && !Loose.WheelFree(t, Loose.PlaceOf(t.spec, "wheel" + wheel)); k++) { Do("jack", DT, null, wheel); sim.Step(new List<Intent>(), DT); } }
            if (up)
            {
                if (t.jacks?.ContainsKey(wheel) == true) { Pump(); return; }
                // (One jack, as many corners as it takes: the check's trucks stand on several.)
                Have("jack");
                Do("jackOn", wheel, "jack");
                sim.items["jack"].place = "home";
                Pump();
            }
            else { for (int k = 0; k < 900 && t.jacks[wheel] > -0.02; k++) Say("jack", -DT, null, wheel); t.jacks.Remove(wheel); }
        }
        /// <summary>The crane's hook brought over a point (world), as low as `y`.</summary>
        public bool Bring(double[] to)
        {
            var g = sim.gantry;
            for (int k = 0; k < 60 * 90; k++)
            {
                var h = g.HookAt(sim);
                double dx = to[0] - h[0], dz = to[2] - h[2], dy = to[1] - h[1];
                if (Math.Abs(dx) < 0.03 && Math.Abs(dz) < 0.03 && Math.Abs(dy) < 0.03) { Hold(0, 0, 0); return true; }
                // (Across first, then up or down.)
                bool there = Math.Abs(dx) < 0.03 && Math.Abs(dz) < 0.03;
                Hold(P(dx), P(dz), there ? P(dy) : 0);
            }
            return false;
            static double P(double d) => Math.Abs(d) < 0.02 ? 0 : M.clamp(d * 2, -1, 1);
        }
        public void Hold(double bridge, double trolley, double hoist) => Say("gantry", 1, null, bridge, trolley, hoist);
        public void Lift(double s, double way) { for (int k = 0; k < s * 60; k++) Hold(0, 0, way); Hold(0, 0, 0); }

        /// <summary>A heavy part out of her on the barn's crane, and set down clear of her. Its id.</summary>
        public string CraneOut(string place)
        {
            var p = Loose.PlaceOf(t.spec, place);
            Do("pendant", 1, null, 1);
            Lift(6, 1);
            var eye = Vehicle.DesignToWorld(t, p.eye);
            if (!Bring(new[] { eye[0], eye[1] + 0.1, eye[2] })) return null;
            Do("gantryHook");
            if (sim.gantry.hook?.place != place) return null;
            Lift(20, 1);
            if (sim.gantry.load == null) return null;
            string id = sim.gantry.load.part;
            var g = sim.gantry;
            double side = eye[2] - 70 > 0 ? -5 : 5;
            for (int k = 0; k < 60 * 60 && Math.Abs(g.DrumAt()[0] - 7) > 0.05; k++) Hold(M.clamp((7 - g.DrumAt()[0]) * 2, -1, 1), 0, 0);
            Lift(3, 0);
            for (int k = 0; k < 60 * 60 && !g.load.rest; k++) Hold(0, 0, -1);
            Lift(1, -1);
            Do("gantryHook");
            return g.load == null && sim.parts[id].where == "lying" ? id : null;
        }
        /// <summary>One lifted from where it lies and let down into her.</summary>
        public bool CraneIn(string id, string place)
        {
            var o = sim.parts[id];
            var g = sim.gantry;
            Do("pendant", 1, null, 1);
            Lift(4, 1);
            var eye = Hoist.EyeOf(sim, o);
            if (!Bring(new[] { eye[0], eye[1] + 0.1, eye[2] })) return false;
            Do("gantryHook");
            if (g.load?.part != id) return false;
            Lift(24, 1);
            var to = Vehicle.DesignToWorld(t, Loose.PlaceOf(t.spec, place).eye);
            for (int k = 0; k < 60 * 60; k++)
            {
                double dx = to[0] - g.DrumAt()[0], dz = to[2] - g.DrumAt()[2];
                if (Math.Abs(dx) < 0.015 && Math.Abs(dz) < 0.015) break;
                Hold(M.clamp(dx * 1.5, -1, 1), M.clamp(dz * 1.5, -1, 1), 0);
            }
            Lift(4, 0);
            for (int k = 0; k < 60 * 60 && Loose.IsGone(t, place); k++) Hold(0, 0, -0.4);
            bool seated = !Loose.IsGone(t, place);
            Lift(1.5, -1);
            Do("gantryHook");
            Lift(8, 1);
            return seated && g.hook == null;
        }

        /// <summary>Everything done to a loose part that a restorer does: ground (or brushed), welded, beaten flat, primed, painted.</summary>
        public readonly Dictionary<string, double> Held = new();
        public bool RestorePart(string to, int colour, out double seconds)
        {
            seconds = 0;
            var w = sim.TargetOf(to).Value;
            var S = Restore.SurfaceOf(w.Kind, w.place);
            var P = new List<double[]>();
            foreach (int key in S.cells.Keys) { var (i, j, k) = Restore.Cell(key); P.Add(new[] { (i + 0.5) * 0.04, (j + 0.5) * 0.04, (k + 0.5) * 0.04 }); }
            sim.items["paint"].colour = colour;
            double spent = 0;
            // (Every tool goes over the whole of it: from cell to cell, held at each until nothing more happens there.)
            void Over(string tool)
            {
                Have(tool);
                if (Data.Config.generator.tools.ContainsKey(tool)) sim.items[tool].plug = "mains:0";
                foreach (var p in P)
                    for (int n = 0; n < 40; n++)
                    {
                        if (sim.TargetOf(to) is not { } now || Restore.WorkAt(sim, now, sim.items[tool], p, 0.1) == 0) break;
                        spent += 0.1;
                        Held[tool] = Held.GetValueOrDefault(tool) + 0.1;
                    }
            }
            Over("grinder"); Over("welder"); Over("hammer"); Over("grinder"); Over("primer"); Over("paint");
            seconds = spent;
            var (rust, holes) = Restore.ConditionOf(Restore.LookOf(sim.TargetOf(to).Value));
            return rust == 0 && holes == 0;
        }
    }

    public static int Run(Ground ground, HashSet<string> only)
    {
        failed = 0;
        foreach (var kind in new[] { "ranger", "scout", "laird", "drover", "brock", "carrier" }) if (only.Count == 0 || only.Contains(kind)) Whole(ground, kind);
        if (only.Count == 0 || only.Contains("tools")) Tools(ground);
        Console.WriteLine(failed == 0 ? "WORKSHOP: ALL PASS" : $"WORKSHOP: {failed} FAILED");
        return failed == 0 ? 0 : 1;
    }

    static void Whole(Ground ground, string kind)
    {
        var watch = Stopwatch.StartNew();
        var b = new Barn(ground, kind, Decay.Deal(12345, new[] { 0.8, 0.9 }), "abandoned");
        var (sim, t) = (b.sim, b.t);
        var places = Data.Pack(kind).places.Where(p => !Loose.Extra(p)).ToList();
        var missing = places.Where(p => t.gone.Contains(p.id)).Select(p => p.id).ToList();
        Check($"{kind}: a wreck {t.decay.age:0.00} old", true, missing.Count == 0 ? "nothing missing" : "missing " + string.Join(", ", missing));

        // ---- stripped ----
        var off = new Dictionary<string, string>();
        bool craned = true;
        for (int pass = 0; pass < 12 && places.Any(p => !t.gone.Contains(p.id)); pass++)
            foreach (var p in places)
            {
                if (t.gone.Contains(p.id)) continue;
                if (Environment.GetEnvironmentVariable("TILT") != null && b.Tilt > 3) Console.WriteLine($"     before {p.id}: tilt {b.Tilt:0} jacks {string.Join(" ", t.jacks?.Select(j => $"{j.Key}:{j.Value:0.00}") ?? new string[0])} at {t.pos[0]:0.0} {t.pos[1]:0.0} {t.pos[2]:0.0}");
                if (p.open) b.Open(true); else if (p.cab) b.Open(false);
                if (!Loose.Reachable(t, p)) continue;
                if ((p.wheel ?? p.corner) is int wheel) b.Jack(wheel, true);
                b.Bolts(p, true);
                if (Loose.MassAt(t, p.id) > Data.Config.parts.handMost) { var id = b.CraneOut(p.id); if (id == null) { craned = false; continue; } off[p.id] = id; continue; }
                b.Do("partOff", 1, p.id);
                if (sim.parts.Values.FirstOrDefault(o => o.where == "held") is { } held) { off[p.id] = held.id; b.Do("partLay", 1, held.id, 20 + off.Count % 8, 60 + off.Count / 8, 0); }
            }
        var left = places.Where(p => !t.gone.Contains(p.id)).Select(p => p.id).ToList();
        b.Wait(2);
        Check($"{kind}: stripped to her frame", left.Count == 0 && craned && !t.wheels.Any(w => !double.IsFinite(w.length)), left.Count == 0 ? $"{off.Count} parts off, {(Data.Pack(kind).places.Any(p => p.eye != null) ? "engine and gearbox by the crane" : "")}; she stands at {t.pos[1] - ground.Height(t.pos[0], t.pos[2]):0.00} m" : "left on: " + string.Join(", ", left));

        var known = new HashSet<string>(sim.parts.Keys);
        string Newest() { var id = sim.parts.Keys.First(k => !known.Contains(k)); known.Add(id); return id; }

        // ---- what was missing ordered, used where there is a kit for it; every panel restored ----
        double before = sim.money;
        foreach (var id in missing)
        {
            int n = sim.parts.Count;
            b.Do("partOrder", 2, $"{kind}|{Shop.Stock(kind).First(p => p.id == id || (p.wheel != null && id.StartsWith("wheel"))).id}");
            if (sim.parts.Count > n) off[id] = Newest();
        }
        Check($"{kind}: what was missing ordered, used", missing.All(off.ContainsKey), $"£{before - sim.money:0}");
        int done = 0, todo = 0;
        double secs = 0;
        var bad = new List<string>();
        foreach (var (place, id) in off.ToList())
        {
            var o = sim.parts[id];
            var p = Loose.PlaceOf(o.kind, o.place);
            if (!Restore.Restorable(p) || Restore.SurfaceOf(o.kind, o.place) == null) continue;
            todo++;
            if (Restore.HolesOf(WorkTarget.Of(o)) > Data.Config.restore.saveable)
            {
                // (Too far gone to save: another, reconditioned.)
                b.Do("partOrder", 1, $"{kind}|{o.place}");
                sim.parts.Remove(id);
                off[place] = Newest();
            }
            if (b.RestorePart("part:" + off[place], 3, out var s)) done++; else bad.Add(place);
            secs += s;
        }
        bool shell = b.RestorePart(t.id + "/shell", 3, out var ss);
        Check($"{kind}: every panel ground, welded, beaten, primed and painted", done == todo && shell, $"{done} of {todo} and her shell, {(secs + ss) / 60:0} minutes of tools held ({string.Join(", ", b.Held.Select(h => $"{h.Key} {h.Value / 60:0}"))}); £{before - sim.money:0} in all{(bad.Count > 0 ? "; not " + string.Join(", ", bad) : "")}");

        // ---- machines washed and rebuilt ----
        int rebuilt = 0;
        foreach (var o in sim.parts.Values.Where(o => o.fit != null).ToList())
        {
            string family = Catalogue.PartOf(o.fit.part).family, kit = Data.Config.restore.kits.FirstOrDefault(k => k.Value.family == family).Key;
            if (kit == null) continue;
            if (Loose.MassOf(o) <= Data.Config.parts.handMost)
            {
                b.Do("partTake", 1, o.id);
                var w = sim.workshop.WasherAt();
                for (int k = 0; k < 60 && Workshop.GrimeOf(o.fit) > 0; k++) b.Do("wash", 0.2, o.id, w);
            }
            b.Do("itemNew", 0, kit);
            b.Do("partLay", 1, o.id, 3, 74, 0);
            if (o.where == "lying") o.at = new[] { 3.0, 74 };
            for (int k = 0; k < 200 && sim.items.Values.Any(it => it.kind == kit); k++) b.Do("rebuild", 0.2, o.id);
            if (o.fit.wear <= 0.1 && o.fit.faults.Count == 0) rebuilt++; else Console.WriteLine($"     {o.id}: wear {o.fit.wear:0.00}, faults {string.Join(",", o.fit.faults.Keys)}, {sim.workshop.RebuildRefusal(sim, new ItemState { kind = kit }, o)}");
        }
        Check($"{kind}: machines washed and rebuilt", rebuilt == sim.parts.Values.Count(o => o.fit != null && Data.Config.restore.kits.Values.Any(k => k.family == Catalogue.PartOf(o.fit.part).family)), $"{rebuilt}");
        // (The machinery lies clear of where the crane sets down: engines were put out to the side.)

        // ---- put together ----
        for (int pass = 0; pass < 12 && places.Any(p => t.gone.Contains(p.id)); pass++)
            foreach (var p in places)
            {
                if (!t.gone.Contains(p.id) || !off.TryGetValue(p.id, out var id) || !sim.parts.TryGetValue(id, out var o)) continue;
                // (What goes in under it first.)
                if (places.Any(q => t.gone.Contains(q.id) && (q.under?.Contains(p.id) ?? false))) continue;
                if (Environment.GetEnvironmentVariable("TILT") != null && b.Tilt > 3) Console.WriteLine($"     before {p.id}: tilt {b.Tilt:0} jacks {string.Join(" ", t.jacks?.Select(j => $"{j.Key}:{j.Value:0.00}") ?? new string[0])} at {t.pos[0]:0.0} {t.pos[1]:0.0} {t.pos[2]:0.0}");
                if (p.open) b.Open(true); else if (p.cab) b.Open(false);
                if ((p.wheel ?? p.corner) is int wheel) b.Jack(wheel, true);
                if (Loose.MountsMissing(o, t, p.id) is not { Count: 0 }) continue;
                if (Loose.MassOf(o) > Data.Config.parts.handMost) { if (!b.CraneIn(id, p.id)) Console.WriteLine($"     the crane did not seat {p.id}"); }
                else { b.Do("partTake", 1, id); b.Do("partFit", 1, id, p.wheel is int w ? new double[] { w } : Array.Empty<double>()); if (o.where == "held") b.Do("partLay", 1, id, 22, 70, 0); }
                if (!t.gone.Contains(p.id)) b.Bolts(p, false);
            }
        foreach (int wheel in (t.jacks?.Keys ?? Enumerable.Empty<int>()).ToList()) b.Jack(wheel, false);
        b.Open(false);
        b.Wait(2);
        var still = places.Where(p => t.gone.Contains(p.id)).Select(p => p.id).ToList();
        Check($"{kind}: put together again", still.Count == 0 && t.unbolted.Count == 0, still.Count == 0 ? $"{t.unbolted.Count} parts with bolts out, {sim.parts.Count} left over" : "not on: " + string.Join(", ", still));
        Check($"{kind}: restored", Restore.RestoredShare(t) > 0.99, $"{Restore.RestoredShare(t) * 100:0} %");

        // ---- and started ----
        t.systems.stopSeized = false; t.systems.stopLever = 0;
        b.Do("fitBatteries"); b.Do("addFuel", 60); b.Do("addCoolant", 1); b.Do("addOil", 1);
        b.Do("bleed", 1); for (int k = 0; k < 80; k++) b.Do("prime", 1); b.Do("bleed", 0);
        foreach (var w in t.wheels) { w.pressure = 1; w.seized = 0; }
        for (int k = 0; k < 30; k++) b.Do("cleanPoints", 0.5);
        b.Do("board"); b.Do("master"); b.Do("stop", Ignition.IsPetrol(Data.SpecOf(t)) ? 1 : 0); b.Say("starter"); b.Wait(8); b.Say("starter", 0); b.Wait(3);
        var hint = Hints.Mechanic(t, sim.items);
        Check($"{kind}: and she runs", t.engine.running, $"{t.engine.rpm:0} rpm; the mechanic: {hint.notice} ({watch.Elapsed.TotalSeconds:0} s)");
    }

    static void Tools(Ground ground)
    {
        // The jack, and a wheel changed.
        {
            var b = new Barn(ground, "ranger", null, "healthy");
            var w0 = Loose.PlaceOf("ranger", "wheel1");
            b.Bolts(w0, true);
            b.Do("partOff", 1, "wheel1");
            Check("a wheel she stands on does not come off", !b.t.gone.Contains("wheel1"));
            b.Jack(1, true);
            b.Do("partOff", 1, "wheel1");
            b.Wait(1);
            Check("jacked clear, it does", b.t.gone.Contains("wheel1"), $"jack up {b.t.jacks[1] * 100:0} cm");
        }
        // Every fault dealt, present, and named by the mechanic in some words; and gone once its part is a sound one.
        foreach (var (c, kind) in new[] { ("starter", "ranger"), ("weakStarter", "ranger"), ("worn", "ranger"), ("seized", "ranger"), ("drowned", "ranger"), ("selector", "ranger"), ("stripped", "ranger"), ("brakes", "ranger"), ("handbrake", "ranger"), ("tyre", "ranger"),
            ("perished", "ranger"), ("noTyre", "ranger"), ("broken", "ranger"), ("punctured", "ranger"), ("oilLeak", "ranger"), ("leak", "ranger"), ("water", "ranger"), ("coil", "laird"), ("points", "laird"), ("cap", "laird"), ("plugs", "laird"), ("gummed", "laird"), ("sagged", "laird"), ("snapped", "laird"), ("damper", "laird"),
            ("thrown", "brock"), ("link", "brock"), ("roadWheel", "brock") })
        {
            var b = new Barn(ground, kind, null, c);
            var f = Faults.CONDITION_FAULTS[c].Select(Faults.ById).ToList();
            bool there = f.All(d => d.present(b.t) > 0);
            b.Do("master"); b.Do("stop", kind == "ranger" ? 0 : 1); b.Say("starter"); b.Wait(5); b.Say("starter", 0); b.Wait(1);
            if (c is "stripped" or "brakes") { b.Do("board"); b.Do("gear", 1); b.Do("handbrake", 0); b.Do("throttle", 0.6); b.Wait(1); }
            var h = Hints.Mechanic(b.t, b.sim.items).notice;
            Check($"fault {c}", there && !h.StartsWith("Nothing wrong") && !h.StartsWith("She should go"), h);
        }
        // Worn: starting spray gets her going, and the compression gauge shows it.
        {
            var b = new Barn(ground, "ranger", null, "worn");
            b.Open(true); b.Do("itemTake", 1, "gauge"); b.Do("gaugeOn", 0, "gauge");
            b.Do("master"); b.Do("stop", 0); b.Say("starter"); b.Wait(5);
            bool cold = b.t.engine.running;
            double peak = b.sim.items["gauge"].peak;
            b.Say("starter", 0); b.Do("itemTake", 1, "spray");
            for (int k = 0; k < 4; k++) b.Do("ether", 0.5, "spray");
            b.Say("starter"); b.Wait(5); b.Say("starter", 0); b.Wait(1);
            Check("worn: only starting spray fires her", !cold && b.t.engine.running, $"the gauge read {peak:0.0} bar of {Data.SpecOf(b.t).engine.compressionBar.sound:0}");
        }
        // Jammed selector: oiled and worked, it frees.
        {
            var b = new Barn(ground, "ranger", null, "selector");
            b.Do("gear", 1); bool shut = b.t.gear == 0;
            b.Do("selectorOil"); int n = 0; while (b.t.gear == 0 && n < 50) { b.Do("gear", 1); n++; }
            Check("jammed selector: oil, and work the lever", shut && b.t.gear == 1, $"{n} tries");
        }
        // Drowned: injectors cracked, turned over, done up.
        {
            var b = new Barn(ground, "ranger", null, "drowned");
            b.Open(true); b.Do("master"); b.Do("stop", 0); b.Say("starter"); b.Wait(2); bool locked = Math.Abs(b.t.engine.rpm) < 5;
            b.Do("crack", 1); b.Wait(8); b.Say("starter", 0); b.Do("crack", 0);
            b.Do("bleed", 1); for (int k = 0; k < 60; k++) b.Do("prime", 1); b.Do("bleed", 0);
            b.Do("fitBatteries"); b.Say("starter"); b.Wait(6); b.Say("starter", 0); b.Wait(1);
            Check("drowned: injectors cracked and turned over", locked && b.t.engine.running, $"water left {Parts.FaultIn(b.t, "engine", "water"):0.00}");
        }
        // The oil changed.
        {
            var b = new Barn(ground, "ranger", null, "oilLeak");
            b.t.systems.oilAge = 0.9; b.t.systems.filterAge = 0.9;
            b.Do("itemTake", 1, "drainPan"); b.Do("panPut", 1, "drainPan"); b.Do("sumpPlug", 1); b.Wait(40);
            double left = b.t.systems.oilLevel, pan = b.sim.items["drainPan"].amount;
            b.Do("sumpPlug", 0); b.Do("oilFilter", 1); b.Do("itemNew", 1, "oilFilter"); b.Do("oilFilter", 0, "oilFilter#1");
            b.Do("addOil", 1); b.Wait(1);
            Check("an oil change", left < 0.02 && pan > 5 && !b.t.systems.filterOff && !b.t.systems.sumpOpen && (b.t.systems.filterAge ?? 0) < 0.01 && Parts.FaultIn(b.t, "engine", "leak") == 0, $"{pan:0.0} l in the pan, leak {Parts.FaultIn(b.t, "engine", "leak")}");
        }
        // A thrown track walked back on.
        {
            var b = new Barn(ground, "brock", null, "thrown");
            int side = Parts.FaultIn(b.t, "trackL", "thrown") > 0 ? 0 : 1;
            b.Do("trackSlack", 1, null, side); b.Do("board"); b.Do("master"); b.Do("stop", 1); b.Say("starter"); b.Wait(5); b.Say("starter", 0);
            b.Do("handbrake", 0); b.Do("gear", 1); b.Do("throttle", 0.15);
            double s = 0; while (Parts.FaultIn(b.t, side == 0 ? "trackL" : "trackR", "thrown") > 0 && s < 40) { b.Wait(0.5); s += 0.5; }
            Check("a thrown track walked back on", s < 40, $"{s:0} s in first gear, {b.t.speed:0.0} m/s, engine {b.t.engine.rpm:0}, gear {b.t.gear}, clutch {b.t.engine.clutch:0.0}, sprockets {string.Join(" ", b.t.sprockets ?? new double[0])}");
        }
        // Money: what cannot be paid for is not had.
        {
            var b = new Barn(ground, "ranger", null, "healthy");
            b.sim.money = 100;
            b.Do("partOrder", 0, "ranger|engine");
            Check("no engine for £100", b.sim.parts.Count == 0 && b.sim.money == 100, $"a new one is £{Shop.PartPrice("ranger", "engine", "new")}, used £{Shop.PartPrice("ranger", "engine", "used")}: {Shop.Offer(b.sim, "ranger", "engine").note}");
        }
    }
}
