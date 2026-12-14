using System;
using System.Collections.Generic;
using DeadIron.Sim;

namespace DeadIron.Golden;

/// <summary>
/// Find and fix (stage 5): each starting fault the engine bay deals, shown to stop her starting,
/// and then put right by the intents the hands send (the web game's tests/faults.test.ts, the part
/// ported). The tools that send some of these (the booster, the cans, the spanner on the bleed
/// screw) come in the next step; the model's side is here.
/// Usage: dotnet run -- --fixes
/// </summary>
public static class FixCheck
{
    const double DT = 1.0 / 60;

    sealed class Bench
    {
        public Simulation sim;
        public TruckState t;
        public void Say(string control, double value = 1, string @ref = null, double[] args = null) => sim.Step(new List<Intent> { new() { playerId = "p1", targetId = "truck-1", control = control, value = value, @ref = @ref, args = args } }, DT);
        /// <summary>Every bolt of a place turned out (1) or in (0), with the spanner in hand.</summary>
        public void Bolts(string place, bool @out)
        {
            var p = Loose.PlaceOf(t.spec, place);
            for (int i = 0; i < p.bolts.Count; i++) Say("bolt", i, place, new[] { @out ? 1.0 : 0 });
        }
        public string Held() { foreach (var o in sim.parts.Values) if (o.where == "held") return o.id; return null; }
        public void Wait(double s) { for (int n = 0; n < (int)Math.Round(s / DT); n++) sim.Step(new List<Intent>(), DT); }
        /// <summary>Master on, stop knob in, starter held for `s` seconds and let go; then a few seconds to see if she keeps running.</summary>
        public bool Crank(double s = 6)
        {
            Say("master"); Say("stop", 0); Say("starter");
            Wait(s);
            Say("starter", 0);
            Wait(3);
            return t.engine.running;
        }
    }

    static Bench New(Ground ground, string condition)
    {
        var sim = new Simulation(ground);
        var t = sim.Add("truck-1", 0, 70, 0, condition, "ranger");
        return new Bench { sim = sim, t = t };
    }

    public static int Run(Ground ground)
    {
        int failed = 0;
        void Check(string what, bool ok, string detail)
        {
            if (!ok) failed++;
            Console.WriteLine($"{(ok ? "OK " : "BAD")} {what,-44} {detail}");
        }

        // The stop lever rusted at stop: worked dry it hardly gives; oiled, it frees in a few strokes.
        {
            var r = New(ground, "stop");
            bool before = r.Crank();
            for (int k = 0; k < 20; k++) r.Say("stopWork", 1);
            bool dry = r.t.systems.stopSeized;
            r.Say("stopOil");
            int strokes = 0;
            while (r.t.systems.stopSeized && strokes < 50) { r.Say("stopWork", 1); strokes++; }
            bool after = r.Crank();
            Check("seized stop lever: oil and work it", !before && dry && after, $"ran before {before}, still seized after 20 dry strokes {dry}, freed in {strokes} oiled strokes, ran after {after}; faults now [{string.Join(",", Faults.FaultsOf(r.t))}]");
        }
        // A dry tank and air in the line: fuel alone won't do; the bleed screw open and the primer worked will.
        {
            var r = New(ground, "fuel");
            r.Say("addFuel", 20);
            bool fuelOnly = r.Crank();
            r.Say("bleed", 1);
            int strokes = 0;
            while (r.t.systems.primed < 0.99 && strokes < 200) { r.Say("prime", 1); strokes++; }
            r.Say("bleed", 0);
            bool after = r.Crank();
            Check("dry tank, air in the line: fill, bleed, prime", !fuelOnly && after, $"ran on fuel alone {fuelOnly}, primed in {strokes} strokes, ran after {after}; faults now [{string.Join(",", Faults.FaultsOf(r.t))}]");
        }
        // Water in the filter's bowl: drained at the tap (air comes in behind it), bled and primed.
        {
            var r = New(ground, "water");
            bool before = r.Crank();
            r.Say("drainTap", 1);
            r.Wait(12);
            r.Say("drainTap", 0);
            double water = Parts.FaultIn(r.t, "fuelFilter", "water");
            r.Say("bleed", 1);
            int strokes = 0;
            while (r.t.systems.primed < 0.99 && strokes < 200) { r.Say("prime", 1); strokes++; }
            r.Say("bleed", 0);
            bool after = r.Crank();
            Check("water in the filter: drain, bleed, prime", !before && water <= 0 && after, $"ran before {before}, water left {water:F2}, primed in {strokes} strokes, ran after {after}");
        }
        // Flat batteries: the booster pack's leads on.
        {
            var r = New(ground, "batteries");
            bool before = r.Crank();
            r.Say("boost", 1);
            bool after = r.Crank();
            Check("flat batteries: the booster", !before && after, $"ran before {before}, ran on the booster {after}");
        }
        // The caps and the bonnet panels are only state: open, shut.
        {
            var r = New(ground, "healthy");
            r.Say("bonnetLeft", 1); r.Say("fuelCap", 1); r.Say("locker", 1);
            bool open = r.t.bonnet[0] && r.t.parts.fuelCap && r.t.parts.locker && !r.t.bonnet[1];
            r.Say("bonnetLeft", 0);
            Check("bonnet panel, cap and locker open and shut", open && !r.t.bonnet[0], "");
        }
        // Step 3: the starter off and back on. Without the spanner its bolts stay; with them out it does not
        // turn her (loose, it slips); off, she has none; laid down, picked up, put back, bolted, she starts.
        {
            var r = New(ground, "healthy");
            r.Say("bonnetRight", 1);
            r.Bolts("starter", true);
            bool noTool = Parts.BoltsOut(r.t, "starter") == 0;
            r.Say("itemTake", 1, "spanner");
            r.Bolts("starter", true);
            bool looseRan = r.Crank(3);
            r.Say("partOff", 1, "starter");
            string id = r.Held();
            bool off = r.t.gone.Contains("starter") && id != null;
            r.Say("partLay", 0, id, new[] { 1.0, 70.0, 0 });
            bool lying = r.sim.parts[id].where == "lying";
            r.Say("partTake", 1, id);
            r.Say("partFit", 0, id);
            bool back = !r.t.gone.Contains("starter") && !r.sim.parts.ContainsKey(id) && Parts.BoltsOut(r.t, "starter") == 3;
            r.Bolts("starter", false);
            bool ran = r.Crank();
            Check("starter: unbolt, off, down, up, on, bolt", noTool && !looseRan && off && lying && back && ran, $"bolts held without the spanner {noTool}, ran with it loose {looseRan}, off {off}, lying {lying}, back on loose {back}, ran bolted {ran}");
        }
        // The radiator: under the bonnet's top, which comes off first; off, her water goes with it.
        {
            var r = New(ground, "healthy");
            r.Say("itemTake", 1, "spanner");
            r.Bolts("radiator", true);
            bool blocked = Parts.BoltsOut(r.t, "radiator") == 0;
            r.Bolts("bonnetTop", true);
            r.Say("partOff", 1, "bonnetTop");
            string top = r.Held();
            r.Say("partLay", 0, top, new[] { 2.0, 70.0, 0 });
            r.Bolts("radiator", true);
            r.Say("partOff", 0, "radiator");
            string rad = r.Held();
            bool dry = r.t.systems.coolant == 0 && r.t.gone.Contains("radiator");
            r.Say("partFit", 0, rad);
            r.Bolts("radiator", false);
            r.Say("partTake", 1, top);
            r.Say("partFit", 0, top);
            r.Bolts("bonnetTop", false);
            bool whole = r.t.gone.Count == Parts.GoneAtStart("ranger").Count && r.t.unbolted.Count == 0 && r.sim.parts.Count == 0;
            Check("radiator: bonnet top off first, then out", blocked && dry && whole, $"bolts held under the top {blocked}, out and dry {dry}, all back on and bolted {whole}");
        }
        Console.WriteLine(failed == 0 ? "ALL FIXED" : $"{failed} check(s) bad");
        return failed == 0 ? 0 : 1;
    }
}
