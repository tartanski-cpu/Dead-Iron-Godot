using System;
using Godot;

namespace DeadIron;

/// <summary>
/// How her motion reaches your eyes in the seat: the web game's `player/rideComfort.ts`, line for
/// line (owner, Nov 2026: "you should be fixed in the cabin with ... your body and your neck
/// providing a bit of the dampening").
///
/// You are fixed in the cab. Sitting in it, your body and neck keep your head a little steadier
/// than the seat:
///   - tilt: your head would stay upright in the world, but it leans at most about `leanDeg`
///     from the cab's upright: a small rock or jolt is soaked up, anything bigger carries you
///     with it, the limit coming on smoothly;
///   - bounce: the seat and your spine take up at most about `heaveM` of her bounce, measured
///     from a slow reference (a hill isn't a bounce);
///   - both through a critically damped spring-damper (`tau`), so nothing jerks.
/// Her heading is always followed exactly. Only the eyes are steadied: your hands (and the wheel
/// and levers in them) stay fixed to the truck (`Player` keeps the hands on the rigid seat).
///
/// `coupling`: 0 as above, 1 rigid to the cab; in between a blend (the desktop eases to rigid
/// while the pointer is on a control, so it holds still to click).
/// </summary>
public class RideComfort
{
    /// <summary>Critically damped second-order follower: x'' = w^2 (target - x) - 2 w x'.</summary>
    class Follower
    {
        public double x, v;
        public double Step(double target, double omega, double dt)
        {
            // Substep so that omega*h stays small whatever the frame time (stable, accurate).
            int n = Math.Max(1, (int)Math.Ceiling(omega * dt / 0.2));
            double h = dt / n;
            for (int i = 0; i < n; i++)
            {
                v += (omega * omega * (target - x) - 2 * omega * v) * h;
                x += v * h;
            }
            return x;
        }
        public void Reset(double to) { x = to; v = 0; }
    }

    /// <summary>A smooth limit: x itself while small, easing to +-m as it grows (no stop, no kink).</summary>
    static double Soft(double x, double m) => m * Math.Tanh(x / m);

    readonly Follower _roll = new(), _pitch = new(), _height = new();
    double _refHeight;
    bool _needsReset = true;
    double _lastEye = double.NaN;

    public double LeanDeg = 3, HeaveM = 0.03, Tau = 0.12, JumpM = 1, HeaveReference = 4;

    /// <summary>Boarding: the filters start from her attitude as it is.</summary>
    public void Reset() => _needsReset = true;

    /// <summary>
    /// Her seat's world orientation in, your eyes' world orientation out (her heading, her pitch
    /// and roll less what your body takes up), and the world-vertical offset of the eye (m).
    /// </summary>
    public Basis Update(double dt, double coupling, Basis seat, double eyeY, out double offset)
    {
        // (Three.js's 'YXZ' Euler is Godot's Yxz: x pitch, y heading, z roll.)
        var e = seat.GetEuler(EulerOrder.Yxz);
        double sPitch = e.X, sRoll = e.Z;
        // A jump in where the seat is (she was put somewhere): not her motion, so start afresh.
        if (Math.Abs(eyeY - _lastEye) > JumpM) _needsReset = true;
        _lastEye = eyeY;
        double c = Math.Clamp(coupling, 0, 1);
        if (_needsReset || c >= 0.999)
        {
            _needsReset = false;
            _roll.Reset(0);
            _pitch.Reset(0);
            _height.Reset(0);
            _refHeight = eyeY;
            if (c >= 0.999) { offset = 0; return seat; }
        }
        // Your lean against hers: toward upright in the world, as far as your body allows.
        double L = LeanDeg * Math.PI / 180;
        double omega = 1 / Tau;
        double r = _roll.Step(Soft(-sRoll, L), omega, dt);
        double p = _pitch.Step(Soft(-sPitch, L), omega, dt);
        // Bounce, from a slowly following reference, as far as the seat and your spine give.
        _refHeight += (eyeY - _refHeight) * Math.Min(1, dt / HeaveReference);
        double y = _height.Step(Soft(_refHeight - eyeY, HeaveM), omega, dt);
        // Her tilt undone, hers plus your lean put on; blended toward rigid by the coupling.
        // (The web game turns the head by tilt^-1 * tilt' in her frame; with her orientation
        // heading * tilt that is exactly heading * tilt' in the world.)
        double k = 1 - c;
        offset = k * y;
        return Basis.FromEuler(new Vector3((float)(sPitch + k * p), e.Y, (float)(sRoll + k * r)), EulerOrder.Yxz);
    }
}
