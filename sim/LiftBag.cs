using System;
using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>
/// THE LIFTING BAG (the web game's sim/liftBag.ts, line for line; CONFIG.kit.bag). An exhaust jack: a
/// rubberised bag laid flat under a truck, blown up by a running engine's exhaust through its hose.
///
/// What is modelled:
///   - The gas in it (`gas`, m3 of air at the air's pressure). Its pressure is what that gas makes in the
///     bag's volume now; over `relief` the valve lets the extra out.
///   - The bag's shape: a tube `diameter` across, squashed to a height `lift` by what is on it. Its section
///     is then a flat of width w = (pi D - pi y) / 2 between two half-circles of diameter y: the volume is
///     L (w y + pi y^2 / 4), and the flat, L w, is the area that presses on her.
///   - Her body over it, as the box round her body's points: the bag rises until it meets that box (or is
///     full round), and pushes up on her there with pressure x flat area, damped, and holds her sideways by
///     its rubber's grip. Low and squashed it pushes very hard; nearly round it pushes little.
///   - The exhaust (the hose on a running engine's tailpipe): its cylinders' swept volume, half of it each
///     turn, falling off as the bag's pressure nears what the engine can push. With the hose off, the bag
///     lets its gas go and she comes down.
/// Nothing here decides that she rights: the push goes into her model (`TruckState.haul`).
/// </summary>
public static class LiftBag
{
    const double P0 = 101325;
    /// <summary>Where along the bag the push is sampled (shares of its length from the middle).</summary>
    static readonly double[] ALONG = { -0.4, 0, 0.4 };

    static BagConfig _large;
    /// <summary>A bag's numbers: the small one's, or the large one's laid over them.</summary>
    public static BagConfig Of(KitPiece k)
    {
        var B = Data.Config.kit.bag;
        if (k?.size != "large" || B.large == null) return B;
        if (_large == null)
        {
            var L = B.large;
            _large = new BagConfig
            {
                mass = L.mass > 0 ? L.mass : B.mass, length = L.length > 0 ? L.length : B.length, diameter = L.diameter > 0 ? L.diameter : B.diameter,
                flat = L.flat > 0 ? L.flat : B.flat, hose = L.hose > 0 ? L.hose : B.hose, cylinder = L.cylinder > 0 ? L.cylinder : B.cylinder,
                engineMost = L.engineMost > 0 ? L.engineMost : B.engineMost, relief = L.relief > 0 ? L.relief : B.relief, damping = L.damping > 0 ? L.damping : B.damping,
                grip = L.grip > 0 ? L.grip : B.grip, vent = L.vent > 0 ? L.vent : B.vent, look = L.look > 0 ? L.look : B.look, reach = L.reach > 0 ? L.reach : B.reach,
                stackFrom = L.stackFrom > 0 ? L.stackFrom : B.stackFrom, steady = L.steady > 0 ? L.steady : B.steady, roll = L.roll ?? B.roll,
            };
        }
        return _large;
    }

    /// <summary>The flat's width and the section's area for a bag squashed to height y (per metre of its length).</summary>
    public static (double flat, double area) Section(double y, BagConfig b)
    {
        double D = b.diameter;
        double h = Math.Max(b.flat, Math.Min(D, y));
        double flat = Math.Max(0, (Math.PI * D - Math.PI * h) / 2);
        return (flat, flat * h + (Math.PI * h * h) / 4);
    }

    /// <summary>Its pressure over the air's (Pa) with `gas` in it, squashed to height y.</summary>
    public static double Pressure(double gas, double y, BagConfig b)
    {
        double V = b.length * Section(y, b).area;
        return Math.Max(0, (P0 * gas) / V - P0);
    }

    static readonly Dictionary<string, (double[] lo, double[] hi)> boxes = new();
    static (double[] lo, double[] hi) BoxOf(string spec, VehicleSpec T)
    {
        if (!boxes.TryGetValue(spec, out var b))
        {
            var lo = new[] { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity };
            var hi = new[] { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };
            foreach (var p in T.body.points) for (int i = 0; i < 3; i++) { lo[i] = Math.Min(lo[i], p[i]); hi[i] = Math.Max(hi[i], p[i]); }
            boxes[spec] = b = (lo, hi);
        }
        return b;
    }

    /// <summary>How far up from the ground at (x, z) her body's box is (m; below the ground, negative), or null if the upright through there misses her.</summary>
    public static double? BodyAbove(TruckState t, double x, double z, double ground)
    {
        var T = Data.SpecOf(t);
        var (lo, hi) = BoxOf(t.spec, T);
        var COM = Kit.Of(T).COM;
        var qi = new Q().set(t.quat[0], t.quat[1], t.quat[2], t.quat[3]).invert();
        double from = ground - 1;
        var ov = new V3(x - t.pos[0], from - t.pos[1], z - t.pos[2]).applyQuaternion(qi).add(COM);
        var dv = new V3(0, 1, 0).applyQuaternion(qi);
        double[] o = { ov.x, ov.y, ov.z }, d = { dv.x, dv.y, dv.z };
        double tin = double.NegativeInfinity, tout = double.PositiveInfinity;
        for (int i = 0; i < 3; i++)
        {
            if (Math.Abs(d[i]) < 1e-9)
            {
                if (o[i] < lo[i] || o[i] > hi[i]) return null;
                continue;
            }
            double a = (lo[i] - o[i]) / d[i], bb = (hi[i] - o[i]) / d[i];
            tin = Math.Max(tin, Math.Min(a, bb));
            tout = Math.Min(tout, Math.Max(a, bb));
        }
        if (tin > tout || tout < 0) return null;
        return tin - 1;
    }

    /// <summary>Let go with the bag in its hand: laid flat at (x, z) along `yaw`, the player keeping its hose's end.</summary>
    public static bool Lay(Dictionary<string, KitPiece> kit, string id, string player, double x, double z, double yaw)
    {
        if (!kit.TryGetValue(id ?? "", out var k) || k.kind != "bag" || k.place != "held" || k.holder != player || k.down || !double.IsFinite(x + z + yaw)) return false;
        k.down = true; k.at = new[] { x, z }; k.yaw = yaw; k.gas = 0; k.lift = Of(k).flat; k.load = 0;
        return true;
    }

    /// <summary>Where a truck's tailpipe is (world).</summary>
    public static double[] Tailpipe(TruckState t) => Vehicle.DesignToWorld(t, Data.SpecOf(t).exhaust);

    /// <summary>
    /// Where a hand puts the hose on her exhaust (world), nearest `p`: a low tailpipe's mouth, or anywhere up a
    /// tall stack's upright from `stackFrom` m (its cone is pushed up onto the mouth from there, as with a pole).
    /// </summary>
    public static double[] PipeReach(TruckState t, double[] p)
    {
        var e = Data.SpecOf(t).exhaust;
        var top = Vehicle.DesignToWorld(t, e);
        double from = Data.Config.kit.bag.stackFrom;
        if (e[1] <= from) return top;
        var foot = Vehicle.DesignToWorld(t, new[] { e[0], from, e[2] });
        double dx = top[0] - foot[0], dy = top[1] - foot[1], dz = top[2] - foot[2];
        double s = Math.Max(0, Math.Min(1, ((p[0] - foot[0]) * dx + (p[1] - foot[1]) * dy + (p[2] - foot[2]) * dz) / (dx * dx + dy * dy + dz * dz)));
        return new[] { foot[0] + dx * s, foot[1] + dy * s, foot[2] + dz * s };
    }

    /// <summary>Where a laid bag's hose leaves it (world): its end along +yaw, on the ground.</summary>
    public static double[] Mouth(KitPiece k, Ground g)
    {
        double h = Of(k).length / 2 + 0.05;
        double x = k.at[0] + Math.Sin(k.yaw) * h, z = k.at[1] + Math.Cos(k.yaw) * h;
        return new[] { x, g.Height(x, z) + 0.05, z };
    }

    static double Len3(double[] a, double[] b) => Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]) + (a[2] - b[2]) * (a[2] - b[2]));

    /// <summary>The hose's end in the hand goes on a truck's tailpipe, within the hose's length of the bag.</summary>
    public static bool HoseOn(Dictionary<string, KitPiece> kit, Dictionary<string, TruckState> trucks, Ground g, string id, string player, string truck)
    {
        if (!kit.TryGetValue(id ?? "", out var k) || !trucks.TryGetValue(truck ?? "", out var t)) return false;
        if (k.kind != "bag" || k.place != "held" || k.holder != player || !k.down) return false;
        if (Len3(Tailpipe(t), Mouth(k, g)) > Of(k).hose) return false;
        k.place = "rigged"; k.holder = null; k.ends = new[] { $"{truck}/exhaust", null };
        return true;
    }

    /// <summary>Each tick, before the trucks are stepped: every bag lying on the ground, filled, letting down, and pushing on what is over it.</summary>
    public static void Step(Dictionary<string, KitPiece> kit, Dictionary<string, TruckState> trucks, Ground g, double dt)
    {
        foreach (var t in trucks.Values) t.haul = null;
        foreach (var k in kit.Values)
        {
            if (k.kind != "bag") continue;
            bool lying = k.place == "laid" || k.place == "rigged" || (k.place == "held" && k.down);
            if (!lying) continue;
            var B = Of(k);
            double gas = k.gas;
            double p = Pressure(gas, k.lift > 0 ? k.lift : B.flat, B);
            // What goes in: the exhaust of the engine its hose is on, while it runs.
            if (k.place == "rigged")
            {
                var tid = (k.ends?[0] ?? "").Split('/')[0];
                trucks.TryGetValue(tid, out var t);
                var m = Mouth(k, g);
                var pipe = t != null ? Tailpipe(t) : null;
                if (t == null || pipe == null || Len3(pipe, m) > B.hose + 0.3)
                {
                    // (Pulled off: it lies there with nothing on its hose.)
                    k.place = "laid"; k.ends = new string[2];
                }
                else if (t.engine.running && t.engine.rpm > 0)
                {
                    double swept = Data.SpecOf(t).engine.cylinders * B.cylinder * (t.engine.rpm / 60) * 0.5;
                    gas += swept * Math.Max(0, 1 - p / B.engineMost) * dt;
                }
            }
            else gas *= Math.Max(0, 1 - B.vent * dt); // No hose on: its valve is open, its gas goes.
            gas = Math.Max(0, gas);
            // Where her body is over it, the bag rises to meet it; free, it is a round tube.
            double ux = Math.Sin(k.yaw), uz = Math.Cos(k.yaw);
            double y = B.diameter;
            var hits = new List<(TruckState t, double x, double z, double g, double h)>();
            foreach (var t in trucks.Values)
            {
                if (Math.Abs(t.pos[0] - k.at[0]) > 8 || Math.Abs(t.pos[2] - k.at[1]) > 8) continue;
                foreach (var a in ALONG)
                {
                    double x = k.at[0] + ux * a * B.length, z = k.at[1] + uz * a * B.length;
                    double gh = g.Height(x, z);
                    var h = BodyAbove(t, x, z, gh);
                    if (h == null || h > B.diameter) continue;
                    hits.Add((t, x, z, gh, h.Value));
                    y = Math.Min(y, h.Value);
                }
            }
            // Slack, the bag only rises as far as its gas fills it (no pressure); with more, round and pressed.
            double full = B.length * Section(B.diameter, B).area;
            double free = B.diameter;
            if (gas < full)
            {
                double lo = B.flat, hi = B.diameter;
                for (int i = 0; i < 20; i++)
                {
                    double mid = (lo + hi) / 2;
                    if (B.length * Section(mid, B).area < gas) lo = mid; else hi = mid;
                }
                free = lo;
            }
            y = Math.Max(B.flat, Math.Min(y, free));
            // The relief valve: no more than `relief` over the air in what it holds now.
            double V = B.length * Section(y, B).area;
            gas = Math.Min(gas, (V * (P0 + B.relief)) / P0);
            k.gas = gas;
            k.lift = y;
            p = Pressure(gas, y, B);
            // The push: pressure on the flat, shared among the places her body is down on it.
            double area = B.length * Section(y, B).flat;
            var on = hits.FindAll(o => o.h <= y + 0.03);
            double force = p * area;
            k.load = on.Count > 0 ? force : 0;
            if (on.Count == 0 || force <= 0) continue;
            // Its steadying: a share (`steady`) of critical for the gas spring it is and the truck on it, never less than its own `damping`.
            double dy = 0.01;
            double stiff = Math.Max(0, force - Pressure(gas, y + dy, B) * B.length * Section(y + dy, B).flat) / dy;
            double mass = 0;
            foreach (var o in on) mass += Data.SpecOf(o.t).mass / on.Count;
            double damping = Math.Max(B.damping, B.steady * 2 * Math.Sqrt(stiff * mass));
            foreach (var o in on)
            {
                var at = new[] { o.x, o.g + Math.Max(B.flat, o.h), o.z };
                var v = VelocityAt(o.t, at);
                double share = force / on.Count;
                double up = Math.Max(0, share - (damping / on.Count) * v[1]);
                // (Its rubber holds her against sliding off it.)
                double most = B.grip * up;
                double fx = Math.Max(-most, Math.Min(most, -4000 * v[0]));
                double fz = Math.Max(-most, Math.Min(most, -4000 * v[2]));
                (o.t.haul ??= new List<Pull>()).Add(new Pull { at = at, f = new[] { fx, up, fz } });
            }
        }
    }

    /// <summary>The velocity of a point of her (world): her centre's, and her turning's about it (the web's `velocityAt`).</summary>
    static double[] VelocityAt(TruckState t, double[] p)
    {
        double rx = p[0] - t.pos[0], ry = p[1] - t.pos[1], rz = p[2] - t.pos[2];
        var w = t.angVel;
        return new[] { t.vel[0] + w[1] * rz - w[2] * ry, t.vel[1] + w[2] * rx - w[0] * rz, t.vel[2] + w[0] * ry - w[1] * rx };
    }
}
