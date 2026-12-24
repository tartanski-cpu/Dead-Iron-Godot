using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DeadIron.Sim;

namespace DeadIron.Golden;

/// <summary>
/// The rotator (docs/ROTATOR.md) at work on the proving ground, through her intents alone: a truck on her
/// side stood up on her wheels, let down gently; trucks lifted clear on two lines and set down; tackle's
/// pull; her load moment cut-out; and that with her legs in she tips where with them out she stands.
/// Run: dotnet run -- --rotator
/// </summary>
public static class RotatorCheck
{
    const double DT = 1.0 / 60, DEG = Math.PI / 180;
    static int failed;

    internal sealed class Yard
    {
        public Simulation sim;
        public TruckState t, o;
        /// <summary>The other truck's id.</summary>
        public string other = "truck-2";
        readonly List<Intent> due = new();
        public double peakV, peakTilt;
        public void Say(string control, double value = 1, string @ref = null, double[] args = null, int line = 0, string to = "truck-1") => due.Add(new Intent { playerId = "p1", targetId = to, control = control, value = value, @ref = @ref, args = args, line = line });
        public void Run(double seconds)
        {
            for (int n = 0; n < seconds / DT; n++)
            {
                sim.Step(due, DT);
                due.Clear();
                // (A wreck's handbrake, as the game works it.)
                if (o?.wreck != null) Rumours.Tow(sim);
                if (o != null) peakV = Math.Max(peakV, M.len3(o.vel[0], o.vel[1], o.vel[2]));
                peakTilt = Math.Max(peakTilt, Tilt(t));
            }
        }
        /// <summary>A button held until `done`, or `most` seconds.</summary>
        public bool Hold(string control, Func<bool> done, double most, int line = 0)
        {
            Say(control, 1, line: line);
            bool ok = false;
            for (int n = 0; n < most / DT && !(ok = done()); n++) Run(DT);
            Say(control, 0, line: line);
            Run(DT);
            return ok;
        }
        public void Slew(double deg)
        {
            double Off() => Math.IEEERemainder(deg * DEG - t.jib.slew, 2 * Math.PI);
            Hold(Off() > 0 ? "jibRight" : "jibLeft", () => Math.Abs(Off()) < 0.5 * DEG, 40);
        }
        public void Luff(double deg) => Hold(t.jib.luff < deg * DEG ? "jibUp" : "jibDown", () => Math.Abs(t.jib.luff - deg * DEG) < 0.4 * DEG, 40);
        public void Boom(double ext) => Hold(t.jib.ext < ext ? "jibOut" : "jibIn", () => Math.Abs(t.jib.ext - ext) < 0.02, 40);
        /// <summary>One of her hooks walked to a point of the other truck and put on.</summary>
        public bool Hook(int line, string name)
        {
            var at = Vehicle.TowPointWorld(sim.trucks, other + "/" + name).at;
            Say("hookTake", 1, line: line);
            Say("hookAt", 1, null, at, line);
            Say("hookAttach", 1, other + "/" + name, null, line);
            Run(DT);
            return t.Line(line).hook == "anchored";
        }
        public void Unhook(int line)
        {
            Say("hookTake", 1, line: line);
            Say("hookAt", 1, null, sim.HookHome(t, line), line);
            Say("hookDrop", 1, line: line);
            Run(DT);
        }
    }

    internal static double Tilt(TruckState t) => Math.Acos(Math.Clamp(1 - 2 * (t.quat[0] * t.quat[0] + t.quat[2] * t.quat[2]), -1, 1)) / DEG;
    static void Say(bool ok, string what) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}"); if (!ok) failed++; }

    /// <summary>The rotator standing on level firm ground, her engine running, and a truck `out_` m to her right abreast of her boom's foot, rolled over by `roll` (degrees, + onto her right side).</summary>
    static Yard Set(Ground ground, string kind, double roll, double out_ = 6, bool legs = true)
    {
        var y = new Yard { sim = new Simulation(ground) };
        double X = -30, Z = 60;
        y.t = y.sim.Add("truck-1", X, Z, 0, "healthy", "drover");
        y.t.driver = "p1"; y.t.master = true;
        if (kind != null)
        {
            var foot = Vehicle.DesignToWorld(y.t, Data.SpecOf(y.t).crane.pivot);
            y.o = y.sim.Add("truck-2", foot[0] + out_, foot[2], 0, "healthy", kind, roll * DEG);
        }
        y.Say("starter", 1); y.Run(3); y.Say("starter", 0);
        y.Say("handThrottle", 0.5);
        y.Run(2);
        if (legs) y.Hold("legsOut", () => y.t.jib.legLoad.All(l => l > 25000), 14);
        y.Run(1);
        y.peakV = 0; y.peakTilt = 0;
        return y;
    }

    public static int Run(string root, Ground ground)
    {
        string folder = Path.Combine(root, "data/sim");
        Data.Load(folder, refits: new Dictionary<string, string> { ["drover"] = File.ReadAllText(folder + "/refits/drover.json") });
        {
            var y = Set(ground, null, 0);
            Say(y.t.engine.running && y.t.jib.legs.Length == 4 && y.t.jib.legLoad.All(l => l > 25000), $"four legs down, each carrying {string.Join(" / ", y.t.jib.legLoad.Select(l => $"{l / 9810:0.0}"))} t; engine {y.t.engine.rpm:0} rpm, tilt {Tilt(y.t):0.0} deg");
        }
        foreach (var kind in new[] { "scout", "laird", "ranger", "brock" }) foreach (var roll in new[] { 90.0, -90, 180 }) Right(ground, kind, roll);
        foreach (var kind in new[] { "scout", "ranger", "brock" }) Lift(ground, kind);
        Limits(ground);
        Console.WriteLine(failed == 0 ? "ROTATOR: ALL PASS" : $"ROTATOR: {failed} FAILED");
        return failed == 0 ? 0 : 1;
    }

    static void Right(Ground ground, string kind, double roll)
    {
        var y = Set(ground, kind, roll);
        double was = Tilt(y.o);
        y.Slew(90); y.Luff(55); y.Boom(3);
        // The uppermost of her sills, rolled toward the wheels' side; the hand's choice, worked out from how she lies.
        string Upper(params string[] names) => names.OrderByDescending(n => Vehicle.TowPointWorld(y.sim.trucks, "truck-2/" + n).at[1]).First();
        for (int go = 0; go < 3 && Tilt(y.o) > 25; go++)
        {
            string on = Tilt(y.o) > 130 ? Upper("left", "right") : Upper("roofLeft", "roofRight");
            // (On her roof: the sill further from the crane, drawn over toward it.)
            if (Tilt(y.o) > 130) on = new[] { "left", "right" }.OrderByDescending(n => Vehicle.TowPointWorld(y.sim.trucks, "truck-2/" + n).at[0]).First();
            y.Hook(0, on);
            double start = Tilt(y.o);
            y.Hold("hoistIn", () => Tilt(y.o) < Math.Min(25, start - 60) || y.t.jib.moment > 1, 60);
            y.Hold("hoistOut", () => y.t.winch.tension < 200 && M.len3(y.o.vel[0], y.o.vel[1], y.o.vel[2]) < 0.05, 40);
            y.Unhook(0);
            y.Run(1);
        }
        y.Run(2);
        Say(Tilt(y.o) < 8 && y.peakTilt < 6, $"{kind,-6} from {was,3:0} deg over to {Tilt(y.o):0} deg; fastest she moved {y.peakV:0.0} m/s; the rotator leaned {y.peakTilt:0.0} deg");
    }

    static void Lift(Ground ground, string kind)
    {
        var y = Set(ground, kind, 0, 5.5);
        y.Slew(90); y.Luff(60); y.Boom(3.5);
        double h0 = y.o.pos[1];
        bool on = y.Hook(0, "slingRear") & y.Hook(1, "slingFront");
        if (y.t.Line(0).cable < 1) Console.WriteLine($"  (only {y.t.Line(0).cable:0.0} m of cable)");
        y.Say("hoistIn", 1, line: 0); y.Say("hoistIn", 1, line: 1);
        for (int n = 0; n < 60 * 20 && y.o.pos[1] < h0 + 1; n++) y.Run(DT);
        y.Say("hoistIn", 0, line: 0); y.Say("hoistIn", 0, line: 1);
        y.Run(3);
        double up = y.o.pos[1] - h0, tilt = Tilt(y.o), ten = y.t.Line(0).tension + y.t.Line(1).tension, mom = y.t.jib.moment, lean = y.peakTilt;
        y.Slew(150);
        y.Run(3);
        double swing = M.len3(y.o.vel[0], y.o.vel[1], y.o.vel[2]);
        y.Say("hoistOut", 1, line: 0); y.Say("hoistOut", 1, line: 1);
        for (int n = 0; n < 60 * 30 && y.t.Line(0).tension + y.t.Line(1).tension > 200; n++) y.Run(DT);
        y.Say("hoistOut", 0, line: 0); y.Say("hoistOut", 0, line: 1);
        y.Run(3);
        Say(on && up > 0.7 && tilt < 15 && Tilt(y.o) < 8, $"{kind,-6} lifted {up:0.0} m on two lines, level within {tilt:0} deg, lines {ten / 9810:0.0} t for her {Data.SpecOf(y.o).mass / 1000:0.0} t, moment {mom:P0}, rotator leaned {lean:0.0} deg; slewed 60 deg (swinging {swing:0.0} m/s), set down standing at {Tilt(y.o):0} deg");
    }

    static void Limits(Ground ground)
    {
        // Tackle: the tail winch on a held truck, one part and three.
        {
            var y = Set(ground, "ranger", 0);
            y.Slew(90); y.Boom(2); y.Luff(50);
            y.Hook(0, "slingMid");
            double Pull(int falls)
            {
                y.Say("falls", falls); y.Run(DT);
                y.Hold("hoistIn", () => y.o.pulls != null && y.o.pulls.Values.Sum(p => p.f[1]) > 40000, 30);
                double got = y.o.pulls.Values.Sum(p => p.f[1]) / y.t.winch.tension;
                y.Say("hoistOut", 1); y.Run(4); y.Say("hoistOut", 0); y.Run(1);
                return got;
            }
            double one = Pull(1), three = Pull(3);
            Say(three / one > 2.8 && three / one < 3.2, $"tackle: at the hook {one:0.00} times the winch's pull in one part, {three:0.00} in three");
        }
        // The same weight far out: her cut-out stops her; the hook let down again frees it.
        {
            var y = Set(ground, "drover", 0, 9);
            y.Slew(90); y.Luff(30); y.Boom(5.4);
            y.Hook(0, "slingMid");
            y.Hold("hoistIn", () => y.t.jib.moment > 1.02, 40);
            y.Say("hoistIn", 1); y.Run(4); y.Say("hoistIn", 0); y.Run(1);
            double m = y.t.jib.moment, lean = Tilt(y.t);
            y.Say("hoistOut", 1); y.Run(6); y.Say("hoistOut", 0); y.Run(1);
            Say(m > 0.9 && m < 1.2 && lean < 6 && y.t.jib.moment < 0.1, $"another Drover at 9 m: the cut-out holds her at {m:P0} of her moment, leaning {lean:0.0} deg; let down, {y.t.jib.moment:P0}");
        }
        // Legs in or out: a Brock at 7 m.
        foreach (var legs in new[] { true, false })
        {
            var y = Set(ground, "brock", 0, 7.5, legs);
            y.Slew(90); y.Luff(45); y.Boom(5);
            y.Hook(0, "slingMid");
            double h = y.o.pos[1];
            y.Hold("hoistIn", () => y.o.pos[1] > h + 0.6 || Tilt(y.t) > 25, 40);
            y.Run(1);
            Say(legs ? Tilt(y.t) < 5 : Tilt(y.t) > 7, $"a Brock (8.7 t) lifted at 7.5 m with her legs {(legs ? "out" : "in")}: she leans {y.peakTilt:0.0} deg");
        }
    }
}
