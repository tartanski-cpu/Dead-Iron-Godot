using System;
using System.Collections.Generic;

namespace DeadIron.Sim;

/// <summary>
/// FALLEN TREES ACROSS THE TRACKS, solid to the trucks (the web game's sim/logs.ts, change sets 363
/// and 373), its questions ported line for line. The logs themselves are dealt by the web game
/// (game number 1) and exported with the place (tools/export/place.test.ts), so they lie where its
/// do. Here they stay where they lie: no chainsaw, no winching them yet.
///
/// Her body meets a log as a row of posts along it, `postGap` apart, each with its top (a body above
/// the bark passes over). A tyre meets it as a round against a round (`Against`): the tyre's centre
/// must stand at least sqrt((R + r)^2 - d^2) above the log's axis, d its distance across from the
/// axis, so a log across her way holds a wheel back as a kerb does until drive and grip climb it,
/// and one along her way carries her on its crown. A sawn end's top edge is a kerb too. Its grip is
/// a tyre's on wet bark (`BarkMu`). Asked four times a tick for every wheel: makes nothing.
/// </summary>
public sealed class Logs
{
    public sealed class Log
    {
        public double x, z, yaw, len, r0, r1;
        /// <summary>The axis's height at its two ends (worked out once: it lies still).</summary>
        public double h0, h1;
    }

    public readonly List<Log> All = new();
    public readonly double BarkMu, Camber;

    /// <summary>What `Against` found: the height the tyre's centre must be R above, where they touch, and the push (unit).</summary>
    public double HoldGround;
    public readonly double[] HoldP = new double[3], HoldN = new double[3];

    static double Ax(Log l) => Math.Cos(l.yaw);
    static double Az(Log l) => Math.Sin(l.yaw);

    /// <summary>Its radius `s` m along from its middle (toward end 1).</summary>
    public static double RadiusAt(Log l, double s)
    {
        double k = Math.Min(1, Math.Max(0, s / l.len + 0.5));
        return l.r0 + (l.r1 - l.r0) * k;
    }

    static (double, double) AlongPoint(Log l, double s) => (l.x + Ax(l) * s, l.z + Az(l) * s);

    /// <param name="logs">Each log's x, z (the ground's own frame), yaw, length and its two ends' radii.</param>
    public Logs(Ground ground, IEnumerable<double[]> logs, double barkMu, double camber, double postGap)
    {
        BarkMu = barkMu; Camber = camber;
        foreach (var a in logs)
        {
            var l = new Log { x = a[0], z = a[1], yaw = a[2], len = a[3], r0 = a[4], r1 = a[5] };
            Line(ground, l);
            All.Add(l);
            // Solid to her body as a row of posts (sim/logs.ts useLogs), each with its top.
            int n = Math.Max(1, (int)Math.Round(l.len / postGap));
            for (int j = 0; j <= n; j++)
            {
                double s = -l.len / 2 + l.len * j / n;
                var (x, z) = AlongPoint(l, s);
                double r = RadiusAt(l, s);
                ground.AddObstacle(new Obstacle { x = x, z = z, r = Math.Max(0.12, r), top = AxisHeight(l, s) + r });
            }
        }
    }

    /// <summary>
    /// A straight log lies on its two ends' ground, lifted as one where the ground between rises above
    /// that line (the crown of a track, a bank): so it rests on the high points (sim/logs.ts axisHeight).
    /// </summary>
    static void Line(Ground ground, Log l)
    {
        double End(int e)
        {
            var (x, z) = AlongPoint(l, e * (l.len / 2 - 0.2));
            return ground.Height(x, z) + (e < 0 ? l.r0 : l.r1);
        }
        double h0 = End(-1), h1 = End(1);
        double lift = 0;
        for (int i = 1; i < 12; i++)
        {
            double k = i / 12.0;
            var (x, z) = AlongPoint(l, (k - 0.5) * l.len);
            lift = Math.Max(lift, ground.Height(x, z) + RadiusAt(l, (k - 0.5) * l.len) * 0.8 - (h0 * (1 - k) + h1 * k));
        }
        l.h0 = h0 + lift;
        l.h1 = h1 + lift;
    }

    /// <summary>The height of its axis `s` m from its middle.</summary>
    public static double AxisHeight(Log l, double s)
    {
        double k = s / l.len + 0.5;
        return l.h0 * (1 - k) + l.h1 * k;
    }

    /// <summary>Whether any log lies within `r` of (x, z): the wheels ask only then.</summary>
    public bool Near(double x, double z, double r)
    {
        foreach (var l in All)
        {
            double h = l.len / 2 + r;
            if (Math.Abs(x - l.x) <= h && Math.Abs(z - l.z) <= h) return true;
        }
        return false;
    }

    /// <summary>
    /// A round tyre of radius R round its centre (hx, hy, hz) against the logs (sim/logs.ts logAgainst).
    /// Sets `HoldGround`, `HoldP`, `HoldN`; false when no log is under or against this tyre.
    /// </summary>
    public bool Against(double hx, double hy, double hz, double R)
    {
        double best = double.NegativeInfinity;
        foreach (var l in All)
        {
            double h = l.len / 2;
            if (Math.Abs(hx - l.x) > h + R + 0.5 || Math.Abs(hz - l.z) > h + R + 0.5) continue;
            double ux = Math.Cos(l.yaw), uz = Math.Sin(l.yaw);
            double dx = hx - l.x, dz = hz - l.z;
            double s = dx * ux + dz * uz;
            double off = dz * ux - dx * uz;
            if (Math.Abs(s) > h)
            {
                // Beyond an end, rolling onto it: the sawn end's top edge is a kerb the tyre climbs.
                double e = Math.Abs(s) - h;
                double end = s > 0 ? h : -h;
                double re = RadiusAt(l, end);
                if (e >= R || Math.Abs(off) >= re * 0.95) continue;
                double edge = AxisHeight(l, end) + Math.Sqrt(re * re - off * off);
                double ycE = edge + Math.Sqrt(R * R - e * e);
                if (ycE <= best || hy - ycE > 1) continue;
                best = ycE;
                double px = l.x + ux * end - uz * off, pz = l.z + uz * end + ux * off;
                HoldP[0] = px; HoldP[1] = edge; HoldP[2] = pz;
                HoldN[0] = (hx - px) / R; HoldN[1] = (ycE - edge) / R; HoldN[2] = (hz - pz) / R;
                continue;
            }
            double r = RadiusAt(l, s);
            double reach = R + r;
            if (Math.Abs(off) >= reach) continue;
            double ay = AxisHeight(l, s);
            double yc = ay + Math.Sqrt(reach * reach - off * off);
            // (The highest the tyre is held by, where several are under it; one far below her mount is no matter.)
            if (yc <= best || hy - yc > 1) continue;
            best = yc;
            // Where they touch: on the line between the centres, `r` out from the log's axis.
            double k = r / reach;
            double ox = -uz * off, oz = ux * off, oy = yc - ay;
            HoldP[0] = l.x + ux * s + ox * k;
            HoldP[1] = ay + oy * k;
            HoldP[2] = l.z + uz * s + oz * k;
            // The push: from the log's axis to the tyre's centre (its part across felt at `Camber`), tilted with the log's slope along.
            double along = (AxisHeight(l, h) - AxisHeight(l, -h)) / l.len;
            double nx = ox / reach * Camber - ux * along, ny = oy / reach, nz = oz / reach * Camber - uz * along;
            double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (nl == 0) nl = 1;
            HoldN[0] = nx / nl; HoldN[1] = ny / nl; HoldN[2] = nz / nl;
        }
        if (double.IsNegativeInfinity(best)) return false;
        HoldGround = best - R;
        return true;
    }
}
