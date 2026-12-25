using System;
using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>A heavy part hung on a crane's hook by its lifting eye (the web's HungLoad): a weight on a wire. `on`: the truck whose load floor it stands on; `guide`: where a hand is steadying it to, for `guideT` s more.</summary>
public sealed class HungLoad
{
    public string part, on;
    public double mass, drop, guideT;
    public double[] pos, vel, guide;
    public bool rest;
}

/// <summary>
/// HEAVY PARTS ON A HOOK (the web game's sim/hoist.ts, names kept): an engine or a gearbox is too heavy for hands. The
/// hook goes on its lifting eye in her: bolted, it lifts her; its bolts out, it comes away and hangs as a weight on a
/// wire. Let down slowly with its eye where it was, into an empty bay it fits, it is in her again, to be bolted.
/// </summary>
public static class Hoist
{
    static HoistConfig H => Data.Config.hoist;
    const double G = 9.81;

    static (double x, double z) Turn(double x, double z, double yaw) { double c = Math.Cos(yaw), s = Math.Sin(yaw); return (x * c + z * s, -x * s + z * c); }

    /// <summary>How far its lifting eye is over its foot (m).</summary>
    public static double EyeDrop(LoosePart o)
    {
        var p = Loose.PlaceOf(o.kind, o.place);
        return p?.eye != null ? Math.Max(0.2, p.eye[1] - (p.foot ?? p.grip[1] - 0.3)) : 0.5;
    }

    /// <summary>A part's lifting eye in the world: lying, on a truck's load floor, or on a hook. Null: it has none, or it is elsewhere.</summary>
    public static double[] EyeOf(Simulation s, LoosePart o)
    {
        var p = Loose.PlaceOf(o.kind, o.place);
        if (p?.eye == null) return null;
        var (ox, oz) = Turn(p.eye[0] - p.grip[0], p.eye[2] - p.grip[2], o.yaw);
        if (o.where == "lying") { double x = o.at[0] + ox, z = o.at[1] + oz; return new[] { x, s.ground.Height(x, z) + EyeDrop(o), z }; }
        if (o.where == "carried" && o.on != null && s.trucks.TryGetValue(o.on, out var t) && Data.SpecOf(t).loadFloor is { } F)
            return Vehicle.DesignToWorld(t, new[] { o.at[0] + ox, F.y + o.lift + EyeDrop(o), o.at[1] + oz });
        return o.where == "hook" ? LoadOf(s, o)?.pos : null;
    }
    /// <summary>The load a part on a hook is.</summary>
    public static HungLoad LoadOf(Simulation s, LoosePart o)
    {
        if (s.gantry?.load?.part == o.id) return s.gantry.load;
        foreach (var t in s.trucks.Values) for (int k = 0; k < t.LineCount(); k++) if (t.Line(k).load?.part == o.id) return t.Line(k).load;
        return null;
    }

    public static HungLoad NewLoad(LoosePart o, double[] at, double[] vel, bool rest, string on) => new() { part = o.id, mass = Loose.MassOf(o), drop = EyeDrop(o), pos = (double[])at.Clone(), vel = (double[])vel.Clone(), rest = rest, on = on };

    /// <summary>A wrecker's hook in a hand onto the eye of a part lying or on a load floor (`part:id`).</summary>
    public static bool HookPart(Simulation s, TruckState crane, int line, string player, string id)
    {
        var w = crane.Line(line);
        if (!Winch.OnBoom(crane, line) || w.hook != "held" || w.holder != player || w.hookPos == null || w.load != null) return false;
        if (!s.parts.TryGetValue(id, out var o) || o.where is not ("lying" or "carried") || EyeOf(s, o) is not { } eye) return false;
        if (M.len3(eye[0] - w.hookPos[0], eye[1] - w.hookPos[1], eye[2] - w.hookPos[2]) > H.eyeReach) return false;
        w.load = NewLoad(o, eye, new double[3], true, o.where == "carried" ? o.on : null);
        o.where = "hook"; o.on = crane.id; o.holder = null;
        w.hook = "home"; w.holder = w.anchor = null; w.via = null;
        w.hookPos = eye;
        w.cable = Reach(s, crane, line, eye);
        return true;
    }
    static double Reach(Simulation s, TruckState crane, int line, double[] at)
    {
        var head = s.Fairlead(crane, line);
        return Math.Min(Winch.SpecOf(crane, line).maxCable, (M.len3(at[0] - head[0], at[1] - head[1], at[2] - head[2]) + 0.05) * Math.Max(1, crane.Line(line).falls));
    }

    /// <summary>A wrecker pulling up on an engine or gearbox with its bolts out: it comes out of her. The trucks it came out of.</summary>
    public static List<string> FreeParts(Simulation s)
    {
        List<string> freed = null;
        foreach (var c in s.trucks.Values)
            for (int k = 0; k < c.LineCount(); k++)
            {
                var w = c.Line(k);
                if (w.hook != "anchored" || w.anchor == null || w.tension <= 0 || !Winch.OnBoom(c, k)) continue;
                int cut = w.anchor.IndexOf('/');
                if (cut < 0 || !s.trucks.TryGetValue(w.anchor[..cut], out var b)) continue;
                var p = Loose.PlaceOf(b.spec, w.anchor[(cut + 1)..]);
                if (p?.eye == null || Loose.IsGone(b, p.id) || !Loose.IsLoose(b, p) || !Loose.Reachable(b, p)) continue;
                var eye = Vehicle.DesignToWorld(b, p.eye);
                var id = Loose.DetachPart(s.parts, b, p.id, "hook", null, 0, c.id);
                w.load = NewLoad(s.parts[id], eye, b.vel, false, null);
                w.hook = "home"; w.anchor = null; w.hookPos = eye;
                (freed ??= new()).Add(b.id);
            }
        return freed;
    }

    static readonly V3 P = new(), V = new(), D = new(), n = new();
    /// <summary>One step of the load on a wrecker's line: the hoist worked, the weight falling, held by its wire, steadied by a hand, standing on what is under it. `out`: the wire's pull on her jib's head (N).</summary>
    public static double StepLoad(TruckState t, int line, double lever, double dt, V3 head, V3 headVel, Func<double, double, (double y, string on)> floorAt, double speed, V3 @out)
    {
        var W = Winch.SpecOf(t, line);
        var w = t.Line(line);
        var L = w.load;
        int falls = Math.Max(1, w.falls);
        @out.set(0, 0, 0);
        w.slipping = false;
        if (lever > 0) w.cable = Math.Max(Data.SpecOf(t).crane.hookDrop * falls, w.cable - speed * dt);
        else if (lever < 0) w.cable = Math.Min(W.maxCable, w.cable + speed * dt);
        P.set(L.pos[0], L.pos[1], L.pos[2]);
        V.set(L.vel[0], L.vel[1], L.vel[2]);
        double m = Math.Max(1, L.mass);
        Free(L, m, dt, floorAt);
        D.subVectors(P, head);
        double d = D.length(), cable = w.cable / falls, tension = 0;
        if (d > cable && d > 1e-6)
        {
            n.copy(D).multiplyScalar(1 / d);
            P.copy(head).addScaledVector(n, cable);
            double radial = (V.x - headVel.x) * n.x + (V.y - headVel.y) * n.y + (V.z - headVel.z) * n.z;
            double vx = V.x - headVel.x - radial * n.x, vy = V.y - headVel.y - radial * n.y, vz = V.z - headVel.z - radial * n.z;
            if (radial > 0) V.addScaledVector(n, -radial);
            tension = Math.Max(0, m * (radial / dt + (vx * vx + vy * vy + vz * vz) / Math.Max(0.3, cable)));
            if (tension > W.pull * falls) { tension = W.pull * falls; w.cable = Math.Min(W.maxCable, w.cable + 0.02); w.slipping = true; }
            @out.copy(n).multiplyScalar(tension);
            if (L.rest && L.pos != null && P.y - L.drop > floorAt(P.x, P.z).y + 0.01) L.rest = false;
        }
        L.pos = new[] { P.x, P.y, P.z };
        L.vel = new[] { V.x, V.y, V.z };
        w.hookPos = (double[])L.pos.Clone();
        w.tension = tension / falls;
        return tension;
    }

    /// <summary>The weight itself (P, V): it falls, a hand steadies it, the air and the wire's own friction slow it, and the floor under it holds it up.</summary>
    static void Free(HungLoad L, double m, double dt, Func<double, double, (double y, string on)> floorAt)
    {
        V.y -= G * dt;
        if (L.guide != null && L.guideT > 0)
        {
            D.set(L.guide[0] - P.x, L.guide[1] - P.y, L.guide[2] - P.z).multiplyScalar(H.guideStiff).addScaledVector(V, -H.guideDamp);
            double f = D.length();
            if (f > H.guideMost) D.multiplyScalar(H.guideMost / f);
            V.addScaledVector(D, dt / m);
            L.guideT -= dt;
        }
        V.multiplyScalar(Math.Exp(-H.swingDamp * dt));
        P.addScaledVector(V, dt);
        var under = floorAt(P.x, P.z);
        L.rest = false;
        L.on = null;
        if (P.y - L.drop > under.y) return;
        P.y = under.y + L.drop;
        if (V.y < 0) V.y = 0;
        double k = Math.Exp(-H.groundGrip * dt);
        V.x *= k; V.z *= k;
        L.rest = true;
        L.on = under.on;
    }

    /// <summary>The same on the barn crane's wire (the web's gantry.ts `swing`): the crane's frame is rigid. Returns the tension (N).</summary>
    public static double Swing(Simulation s, HungLoad L, double[] top, double[] topVel, double cable, double dt)
    {
        P.set(L.pos[0], L.pos[1], L.pos[2]);
        V.set(L.vel[0], L.vel[1], L.vel[2]);
        double m = Math.Max(1, L.mass), tension = 0;
        Free(L, m, dt, (x, z) => FloorUnder(s.trucks, s.ground, x, z, null));
        n.set(P.x - top[0], P.y - top[1], P.z - top[2]);
        double d = n.length();
        if (d > cable && d > 1e-6)
        {
            n.multiplyScalar(1 / d);
            P.set(top[0] + n.x * cable, top[1] + n.y * cable, top[2] + n.z * cable);
            double rx = V.x - topVel[0], ry = V.y - topVel[1], rz = V.z - topVel[2], radial = rx * n.x + ry * n.y + rz * n.z;
            if (radial > 0) V.addScaledVector(n, -radial);
            double across = M.len3(rx - radial * n.x, ry - radial * n.y, rz - radial * n.z);
            tension = m * (Math.Max(0, radial) / dt + across * across / Math.Max(0.3, cable));
            if (L.rest && P.y - L.drop > FloorUnder(s.trucks, s.ground, P.x, P.z, null).y + 0.01) L.rest = false;
        }
        L.pos = new[] { P.x, P.y, P.z };
        L.vel = new[] { V.x, V.y, V.z };
        return tension;
    }

    /// <summary>A hand on a hung load moves it toward `at` (world) for a moment: a push of a person's strength, no more.</summary>
    public static bool Guide(HungLoad L, double[] at)
    {
        if (L == null || !double.IsFinite(at[0] + at[1] + at[2]) || M.len3(at[0] - L.pos[0], at[1] - L.pos[1] + L.drop / 2, at[2] - L.pos[2]) > 2) return false;
        L.guide = (double[])at.Clone();
        L.guideT = H.guideFor;
        return true;
    }

    /// <summary>The truck a load let down goes into now: an empty bay it fits, its eye within reach of where it belongs. Or null.</summary>
    public static TruckState SeatFor(Simulation s, HungLoad L, TruckState not)
    {
        if (!s.parts.TryGetValue(L.part, out var o) || M.len3(L.vel[0], L.vel[1], L.vel[2]) > H.seatSpeed) return null;
        foreach (var b in s.trucks.Values)
        {
            if (b == not || Loose.PlaceOf(b.spec, o.place)?.eye is not { } e || !Loose.FitsAt(o, b, o.place)) continue;
            var eye = Vehicle.DesignToWorld(b, e);
            if (M.len3(eye[0] - L.pos[0], eye[1] - L.pos[1], eye[2] - L.pos[2]) <= H.seatReach) return b;
        }
        return null;
    }

    /// <summary>Loads let down on wreckers' lines into bays they fit: in, the hook still on the eye. The trucks they went into.</summary>
    public static List<string> SeatLoads(Simulation s)
    {
        List<string> seated = null;
        foreach (var c in s.trucks.Values)
            for (int k = 0; k < c.LineCount(); k++)
            {
                var w = c.Line(k);
                if (w.load == null || Winch.Lever(c, k) >= 0 || SeatFor(s, w.load, c) is not { } b) continue;
                var o = s.parts[w.load.part];
                Loose.SeatPart(s.parts, o, b, o.place);
                w.load = null;
                w.hook = "anchored";
                w.anchor = $"{b.id}/{o.place}";
                w.hookPos = Vehicle.DesignToWorld(b, Loose.PlaceOf(b.spec, o.place).eye);
                w.cable = Reach(s, c, k, w.hookPos);
                (seated ??= new()).Add(b.id);
            }
        return seated;
    }

    /// <summary>The hook taken off a load: only once it stands on something. It lies there, or on the load floor it was let down on.</summary>
    public static bool Unhook(Simulation s, HungLoad L)
    {
        if (!L.rest) return false;
        if (!s.parts.TryGetValue(L.part, out var o)) return true;
        var p = Loose.PlaceOf(o.kind, o.place);
        var (ox, oz) = p?.eye != null ? Turn(p.eye[0] - p.grip[0], p.eye[2] - p.grip[2], o.yaw) : (0, 0);
        double gx = L.pos[0] - ox, gz = L.pos[2] - oz;
        o.holder = null;
        o.lift = 0;
        if (L.on != null && s.trucks.TryGetValue(L.on, out var t))
        {
            var at = Vehicle.WorldToDesign(t, new[] { gx, L.pos[1], gz });
            o.where = "carried"; o.on = t.id; o.at = new[] { at[0], at[2] }; o.yaw -= Loose.YawOf(t);
        }
        else { o.where = "lying"; o.on = null; o.at = new[] { gx, gz }; }
        return true;
    }

    /// <summary>What is under a hung load: the ground, or a truck's load floor.</summary>
    public static (double y, string on) FloorUnder(IReadOnlyDictionary<string, TruckState> trucks, Ground ground, double x, double z, string self)
    {
        double y = ground.Height(x, z);
        string on = null;
        if (trucks != null)
            foreach (var t in trucks.Values)
            {
                if (t.id == self || Data.SpecOf(t).loadFloor is not { } F || M.len2(t.pos[0] - x, t.pos[2] - z) > 8) continue;
                var d = Vehicle.WorldToDesign(t, new[] { x, t.pos[1], z });
                if (Math.Abs(d[0]) > F.x || d[2] < F.z[0] || d[2] > F.z[1]) continue;
                double f = Vehicle.DesignToWorld(t, new[] { d[0], F.y, d[2] })[1];
                if (f > y) { y = f; on = t.id; }
            }
        return (y, on);
    }
}
