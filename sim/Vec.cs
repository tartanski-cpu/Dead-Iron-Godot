using System;

namespace DeadIron.Sim;

/// <summary>
/// A 3-vector of doubles, mutable, with the same methods and the same arithmetic as three.js's
/// Vector3 (the web game's simulation is written with it). Kept as a class used as scratch values
/// so the port reads line for line against the TypeScript. The simulation is in doubles, as the
/// browser's is; Godot's own float Vector3 is only for drawing.
/// </summary>
public sealed class V3
{
    public double x, y, z;
    public V3() { }
    public V3(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
    public V3(double[] p) { x = p[0]; y = p[1]; z = p[2]; }

    public V3 set(double x, double y, double z) { this.x = x; this.y = y; this.z = z; return this; }
    public V3 copy(V3 v) { x = v.x; y = v.y; z = v.z; return this; }
    public V3 clone() => new V3(x, y, z);
    public V3 add(V3 v) { x += v.x; y += v.y; z += v.z; return this; }
    public V3 sub(V3 v) { x -= v.x; y -= v.y; z -= v.z; return this; }
    public V3 subVectors(V3 a, V3 b) { x = a.x - b.x; y = a.y - b.y; z = a.z - b.z; return this; }
    public V3 multiplyScalar(double s) { x *= s; y *= s; z *= s; return this; }
    public V3 addScaledVector(V3 v, double s) { x += v.x * s; y += v.y * s; z += v.z * s; return this; }
    public V3 negate() { x = -x; y = -y; z = -z; return this; }
    public double dot(V3 v) => x * v.x + y * v.y + z * v.z;
    public double length() => Math.Sqrt(x * x + y * y + z * z);
    public double lengthSq() => x * x + y * y + z * z;
    public V3 normalize() { var l = length(); return multiplyScalar(1 / (l == 0 ? 1 : l)); }
    public V3 setLength(double l) => normalize().multiplyScalar(l);
    public V3 cross(V3 v) => crossVectors(this, v);
    public V3 crossVectors(V3 a, V3 b)
    {
        double ax = a.x, ay = a.y, az = a.z, bx = b.x, by = b.y, bz = b.z;
        x = ay * bz - az * by;
        y = az * bx - ax * bz;
        z = ax * by - ay * bx;
        return this;
    }
    /// <summary>three.js's applyQuaternion: this rotated by q (q v q*).</summary>
    public V3 applyQuaternion(Q q)
    {
        double vx = x, vy = y, vz = z, qx = q.x, qy = q.y, qz = q.z, qw = q.w;
        double tx = 2 * (qy * vz - qz * vy);
        double ty = 2 * (qz * vx - qx * vz);
        double tz = 2 * (qx * vy - qy * vx);
        x = vx + qw * tx + qy * tz - qz * ty;
        y = vy + qw * ty + qz * tx - qx * tz;
        z = vz + qw * tz + qx * ty - qy * tx;
        return this;
    }
    public override string ToString() => $"({x:0.###}, {y:0.###}, {z:0.###})";
}

/// <summary>A quaternion of doubles with three.js's Quaternion's methods and arithmetic.</summary>
public sealed class Q
{
    public double x, y, z, w = 1;
    public Q() { }
    public Q(double x, double y, double z, double w) { this.x = x; this.y = y; this.z = z; this.w = w; }
    public Q set(double x, double y, double z, double w) { this.x = x; this.y = y; this.z = z; this.w = w; return this; }
    public Q copy(Q q) { x = q.x; y = q.y; z = q.z; w = q.w; return this; }
    public Q setFromAxisAngle(V3 axis, double angle)
    {
        double h = angle / 2, s = Math.Sin(h);
        x = axis.x * s; y = axis.y * s; z = axis.z * s; w = Math.Cos(h);
        return this;
    }
    /// <summary>Unit quaternions only, as three.js's: the conjugate.</summary>
    public Q invert() { x = -x; y = -y; z = -z; return this; }
    public Q multiply(Q q) => multiplyQuaternions(this, q);
    public Q premultiply(Q q) => multiplyQuaternions(q, this);
    public Q multiplyQuaternions(Q a, Q b)
    {
        double qax = a.x, qay = a.y, qaz = a.z, qaw = a.w, qbx = b.x, qby = b.y, qbz = b.z, qbw = b.w;
        x = qax * qbw + qaw * qbx + qay * qbz - qaz * qby;
        y = qay * qbw + qaw * qby + qaz * qbx - qax * qbz;
        z = qaz * qbw + qaw * qbz + qax * qby - qay * qbx;
        w = qaw * qbw - qax * qbx - qay * qby - qaz * qbz;
        return this;
    }
    public Q normalize()
    {
        double l = Math.Sqrt(x * x + y * y + z * z + w * w);
        if (l == 0) { x = 0; y = 0; z = 0; w = 1; }
        else { l = 1 / l; x *= l; y *= l; z *= l; w *= l; }
        return this;
    }
}

/// <summary>The web game's small maths helpers (src/core/math.ts), and JavaScript's own where C#'s differ.</summary>
public static class M
{
    public static double clamp(double v, double lo, double hi) => Math.Min(hi, Math.Max(lo, v));
    public static double lerp(double a, double b, double t) => a + (b - a) * t;
    public static double len2(double x, double y) => Math.Sqrt(x * x + y * y);
    public static double len3(double x, double y, double z) => Math.Sqrt(x * x + y * y + z * z);
    /// <summary>JavaScript's Math.round: halves go up (C#'s Math.Round goes to even).</summary>
    public static double round(double v) => Math.Floor(v + 0.5);
    /// <summary>JavaScript's Math.sign (0 for 0).</summary>
    public static double sign(double v) => v > 0 ? 1 : v < 0 ? -1 : 0;
}
