using System;
using System.Collections.Generic;
using static DeadIron.Sim.M;

namespace DeadIron.Sim;

/// <summary>One spring's top, in her own frame about the centre of mass.</summary>
public sealed class Mount { public V3 p; public bool front; public double stiffness, damping; }

/// <summary>
/// What is worked out once for each kind from her description (sim/vehicle.ts `kitOf`): her
/// wheel radius and wheelbase, her centre of mass, the "normal" load on a wheel, where her springs
/// are mounted, and the points of her that touch the ground, posts, trees and water, all in her
/// own frame about the centre of mass. Every kind the same way: no kind is named here.
/// (Her shell as a soft body is not in this stage of the port: her chassis's points are at full size,
/// as the web game has them with the bendable bodywork off, the Quest's setting.)
/// </summary>
public sealed class Kit
{
    public const double G = 9.81;
    const double TYRE_PATCH = 0.7;

    public VehicleSpec T;
    public double R, WHEELBASE, QUARTER, BEARING, HULL_LIFT, HULL_SLAB;
    public V3 COM, FAIRLEAD, INTAKE, SNORKEL;
    public List<Mount> MOUNTS;
    public List<V3> BODY_POINTS, BUMPER_POINTS, HULL;

    static readonly Dictionary<VehicleSpec, Kit> kits = new();

    public static Kit Of(VehicleSpec T)
    {
        if (kits.TryGetValue(T, out var k)) return k;
        k = new Kit { T = T };
        k.R = T.wheel.radius;
        k.WHEELBASE = T.axles.rear.z - T.axles.front.z;
        k.COM = new V3(T.com);
        var B = T.body.rub;
        k.BUMPER_POINTS = new List<V3>();
        foreach (var z in B.ends) foreach (var x in new double[] { -1, -0.5, 0, 0.5, 1 }) k.BUMPER_POINTS.Add(new V3(x * B.half, B.y, z).sub(k.COM));
        int along = Math.Max(2, (int)round(B.length / 1.1));
        foreach (var x in new[] { -B.sides, B.sides }) for (int i = -along; i <= along; i++) k.BUMPER_POINTS.Add(new V3(x, B.y, B.mid + (double)i / along * B.length).sub(k.COM));
        k.QUARTER = T.mass * G / (T.track != null ? T.track.stations.Length * 2 : T.axles.rear2 != null ? 6 : 4);
        var C = Data.Config.truck;
        k.BEARING = C.mass * G / 4 * ((T.track != null ? T.track.width * StationPitch(T) : T.wheel.width * T.wheel.radius * TYRE_PATCH) / (C.tyre.tunedWidth * C.wheel.radius * TYRE_PATCH));
        k.MOUNTS = WheelMounts(T);
        k.BODY_POINTS = new List<V3>();
        foreach (var p in T.body.points) k.BODY_POINTS.Add(new V3(p).sub(k.COM));
        k.FAIRLEAD = new V3(T.winch.fairlead).sub(k.COM);
        // (Her body's points for the water: 2 across x 3 along x 3 up, between her bumpers' ends.)
        var WA = T.water;
        k.HULL = new List<V3>();
        double slab = (WA.top - WA.bottom) / 3;
        for (int l = 0; l < 3; l++) for (int a = 0; a < 3; a++) foreach (var x in new[] { -B.half * 0.8, B.half * 0.8 })
                    k.HULL.Add(new V3(x, WA.bottom + slab * (l + 0.5), B.ends[0] + (B.ends[1] - B.ends[0]) * (a + 0.5) / 3).sub(k.COM));
        k.HULL_LIFT = WA.@float * T.mass * G / k.HULL.Count;
        k.HULL_SLAB = slab;
        k.INTAKE = new V3(Data.Pack(T.id).works.engine.intake).sub(k.COM);
        k.SNORKEL = T.snorkel != null ? new V3(T.snorkel.head).sub(k.COM) : null;
        return kits[T] = k;
    }

    static double StationPitch(VehicleSpec T)
    {
        var z = T.track.stations;
        return (z[^1] - z[0]) / (z.Length - 1);
    }

    /// <summary>The tyre radius her springs' mountings were worked out from: her own, whatever tyres are on her.</summary>
    public static double AxleRadius(VehicleSpec T) => T.wheel.design ?? T.wheel.radius;

    /// <summary>Where her springs are mounted, so that at rest on firm level ground she sits level: front left, front right, then each rear axle's left and right (a tracked kind: each station, left then right).</summary>
    public static List<Mount> WheelMounts(VehicleSpec T)
    {
        var S = T.suspension;
        var COM = new V3(T.com);
        var o = new List<Mount>();
        if (T.track != null)
        {
            var TR = T.track;
            int n = TR.stations.Length;
            double mid = 0, spread = 0;
            foreach (var z in TR.stations) mid += z;
            mid /= n;
            foreach (var z in TR.stations) spread += (z - mid) * (z - mid);
            double a = -n * (mid - T.com[2]) / spread;
            foreach (var z in TR.stations)
            {
                double load = T.mass * G / (2 * n) * (1 + a * (z - mid));
                double length = S.maxLength - load / S.rear.stiffness;
                foreach (var side in new double[] { -1, 1 }) o.Add(new Mount { p = new V3(side * TR.halfTrack, T.wheel.radius + length, z).sub(COM), front = false, stiffness = S.rear.stiffness, damping = S.rear.damping });
            }
            return o;
        }
        double R = AxleRadius(T);
        var rears = T.axles.rear2 != null ? new[] { T.axles.rear, T.axles.rear2 } : new[] { T.axles.rear };
        double bogie = 0;
        foreach (var r in rears) bogie += r.z;
        bogie /= rears.Length;
        double frontShare = (bogie - T.com[2]) / (bogie - T.axles.front.z);
        var axles = new List<Axle> { T.axles.front };
        axles.AddRange(rears);
        foreach (var axle in axles)
        {
            bool front = axle == T.axles.front;
            var spring = front ? S.front : S.rear;
            double load = T.mass * G * (front ? frontShare : (1 - frontShare) / rears.Length) / 2;
            double length = S.maxLength - (S.lift ?? 0) - load / spring.stiffness;
            foreach (var side in new double[] { -1, 1 })
                o.Add(new Mount { p = new V3(side * axle.halfTrack, R + length, axle.z).sub(COM), front = front, stiffness = spring.stiffness, damping = spring.damping });
        }
        return o;
    }

    /// <summary>A spring's length at rest (m), front or rear.</summary>
    public static double RestLength(VehicleSpec T, bool front)
    {
        var k = Of(T);
        var m = k.MOUNTS[front ? 0 : 2];
        return m.p.y + k.COM.y - AxleRadius(T) + (T.suspension.lift ?? 0);
    }
}
