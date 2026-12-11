using System;
using Godot;

namespace DeadIron;

/// <summary>
/// Camera views from the driving seat (desktop): the web game's player/seatCamera.ts, line for line
/// (itself Workboat World's helm camera). A controller's View button cycles the cab, from behind,
/// round her (`Orbit`), a fly-past (`Flyby`) and the cab again (the "from behind" step is Drive's own,
/// as the web game's `seatBehind`); getting out puts you back inside.
///
///   Orbit   a camera on a sphere round the truck, a couple of her lengths off, turning with her
///           heading so it keeps its place behind her as she turns; the right stick orbits it round
///           and up and down. Eased, so it swings smoothly.
///   Flyby   a camera put down ahead of her, off to one side, a little above the ground, that stays
///           there and watches her pass; once she is well past it (or far off) a new spot is picked
///           ahead of her, the other side. The stick does nothing.
///
/// Zoom: the orbit camera comes in and goes out (`Zoom` scales its distance); the flyby camera
/// narrows and widens its lens (`FovScale`). Numbers: data/stage1.json "seatCam...", the web game's
/// CONFIG.seatCamera.
/// </summary>
public sealed class SeatCamera
{
    public enum Views { Inside, Orbit, Flyby }
    public Views View = Views.Inside;
    /// <summary>Orbit: the camera's bearing round her from astern (rad, + to her right) and its height angle (rad).</summary>
    public float Yaw, Pitch = 0.32f;
    public float Zoom = 1, FovScale = 1;

    // Orbit and flyby numbers (the web game's).
    public float OLengths = 2, OMinDist = 8, ORate = 2, OPitchMin = 0.04f, OPitchMax = 1.2f, OUp = 0.25f, OTau = 0.25f, OZoomMin = 0.4f, OZoomMax = 3, OClear = 0.6f;
    public float FAhead = 32, FOffset = 9, FHeight = 1.6f, FBehind = 12, FMaxDist = 90, FLookTau = 0.12f, FFovMin = 0.3f;
    public float ZoomRate = 0.9f;

    Vector3 _flyAt, _sPos, _sLook;
    bool _flySet, _placed;
    int _flySide = 1;
    readonly Func<float, float, float> _height;

    public SeatCamera(Func<float, float, float> groundHeight, Settings s)
    {
        _height = groundHeight;
        if (s == null) return;
        OLengths = s.F("seatCamOrbitLengths", OLengths);
        OMinDist = s.F("seatCamOrbitMinDist", OMinDist);
        ORate = s.F("seatCamOrbitRate", ORate);
        OTau = s.F("seatCamOrbitTau", OTau);
        FAhead = s.F("seatCamFlybyAhead", FAhead);
        FOffset = s.F("seatCamFlybyOffset", FOffset);
        FHeight = s.F("seatCamFlybyHeight", FHeight);
        ZoomRate = s.F("seatCamZoomRate", ZoomRate);
    }

    /// <summary>The next view round.</summary>
    public Views Cycle()
    {
        View = (Views)(((int)View + 1) % 3);
        _placed = false;
        _flySet = false;
        return View;
    }

    /// <summary>Zoom in (dir +1) or out (-1) while held (or a part of that, a stick's push): the orbit's distance, the flyby's lens.</summary>
    public void ZoomBy(float dir, float dt)
    {
        if (View == Views.Orbit) Zoom = Math.Clamp(Zoom * MathF.Exp(-dir * ZoomRate * dt), OZoomMin, OZoomMax);
        else if (View == Views.Flyby) FovScale = Math.Clamp(FovScale * MathF.Exp(-dir * ZoomRate * dt), FFovMin, 1);
    }

    /// <summary>Back inside (getting out).</summary>
    public void Reset()
    {
        View = Views.Inside;
        _placed = false;
        _flySet = false;
    }

    /// <summary>
    /// One frame: the camera's world pose for the view, or false inside. `stick`: the right stick
    /// (x right, y FORWARD, as Pad.Stick gives it). `pos`, `basis`: her place and turn (world);
    /// `length` her length (m); `vel` her velocity (world, m/s).
    /// </summary>
    public bool Update(float dt, Vector2 stick, Vector3 pos, Basis basis, float length, Vector3 vel, out Transform3D cam)
    {
        cam = default;
        if (View == Views.Inside) return false;
        var f0 = basis * new Vector3(0, 0, -1);
        float h = MathF.Atan2(-f0.X, -f0.Z);
        if (View == Views.Orbit)
        {
            Yaw -= stick.X * ORate * dt;
            // The stick pushed up looks UP, as from the cab: the camera goes lower round her and tips up.
            Pitch = Math.Clamp(Pitch - stick.Y * ORate * dt, OPitchMin, OPitchMax);
            float dist = Math.Max(OMinDist, OLengths * length) * Zoom;
            // Astern of her at yaw 0, level with her heading, up by the pitch; then turned to her heading.
            var off = new Vector3(MathF.Sin(Yaw) * MathF.Cos(Pitch), MathF.Sin(Pitch), MathF.Cos(Yaw) * MathF.Cos(Pitch)) * dist;
            off = new Basis(Vector3.Up, h) * off;
            var target = pos + Vector3.Up * OUp * length;
            var want = off + target;
            want.Y = Math.Max(want.Y, _height(want.X, want.Z) + OClear);
            float k = _placed ? 1 - MathF.Exp(-dt / OTau) : 1;
            _sPos = _sPos.Lerp(want, k);
            _sLook = _sLook.Lerp(target, k);
        }
        else
        {
            var fwd = new Vector3(f0.X, 0, f0.Z).Normalized();
            // Her course for the spot ahead: where she's going if she's moving, else where she points.
            float speed = new Vector2(vel.X, vel.Z).Length();
            var along = speed > 0.5f ? new Vector3(vel.X / speed, 0, vel.Z / speed) : fwd;
            float ahead = _flySet ? (pos - _flyAt).Dot(along) : 0;
            float far = _flySet ? _flyAt.DistanceTo(pos) : 0;
            if (!_flySet || ahead > FBehind || far > FMaxDist)
            {
                // A new spot: ahead along her course, off to the side (the other side each time), up.
                _flySide = -_flySide;
                var side = new Vector3(-along.Z, 0, along.X) * _flySide * FOffset;
                _flyAt = pos + along * FAhead + side;
                _flyAt.Y = _height(_flyAt.X, _flyAt.Z) + FHeight;
                _flySet = true;
                _placed = false;
            }
            var target = pos + Vector3.Up * 1.2f;
            float k = _placed ? 1 - MathF.Exp(-dt / FLookTau) : 1;
            _sPos = _flyAt;
            _sLook = _sLook.Lerp(target, k);
        }
        _placed = true;
        var look = _sLook - _sPos;
        cam = new Transform3D(look.LengthSquared() > 1e-6f ? Basis.LookingAt(look, Vector3.Up) : basis, _sPos);
        return true;
    }
}
