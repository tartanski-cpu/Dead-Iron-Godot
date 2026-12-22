using System;
using System.Collections.Generic;
using Godot;

namespace DeadIron;

/// <summary>
/// Hands on the cab's controls: the web game's InteractionSystem (src/controls), ported.
///
/// Per headset hand, every frame:
///   1. holding a grab control (the wheel, the gear stick, a lever): keep feeding it the hand
///      while the grip is held;
///   2. otherwise find what the hand is on: a grab control within `grabRadius` of the grip, a
///      press control (a switch, the starter, the stop knob) within `touchRadius` of the grip or
///      the controller's tip; the nearest wins. Failing those, a press control the hand's short
///      pointer ray reaches within `rayLength` (a thin pale blue beam shows while it is on one).
///      It lights up, with a tick in the hand;
///   3. the grip on a grab control takes it; the trigger presses a press control (touching it,
///      the grip does too).
/// The pointer and the pedals: in the seat the triggers are the pedals, so the beam only takes a
/// switch while that hand's trigger is let go (point first, see the beam, then pull), and the
/// drive turns the pointer off while she is moving faster than a crawl (`RayOn`).
///
/// Desktop: the middle of the screen picks the control (lit); a click presses a switch or puts
/// the mouse's hand on a lever or the wheel, where it stays (the mouse then works it; the right
/// button held looks round instead) until another click or Q.
/// </summary>
public sealed class CabHands
{
    public struct Frame
    {
        public bool Tracked, GripDown, TriggerDown, Thumb;
        public float Trigger;
        public Vector3 Grip, RayOrigin, RayDir;
    }

    sealed class Hand
    {
        public Control Held, Pressing, Hover;
        public bool ByRay, GripWas, TriggerWas;
        public readonly Pointer P = new();
        public MeshInstance3D Beam;
    }

    readonly List<Control> _controls;
    readonly Hand[] _hands = { new(), new() };
    readonly float _grabRadius, _touchRadius, _rayLength, _rayTriggerFree, _switchShape, _deskGrab, _deskPress, _deskReach;
    /// <summary>The pointer ray may be used (off in the seat while she moves).</summary>
    public bool RayOn = true;
    /// <summary>A pulse in a hand (0 left, 1 right): strength, seconds.</summary>
    public Action<int, float, float> Pulse = (_, _, _) => { };

    public CabHands(List<Control> controls, Node parent, Settings s)
    {
        _controls = controls;
        _grabRadius = s.F("grabRadius", 0.13f);
        _touchRadius = s.F("touchRadius", 0.09f);
        _rayLength = s.F("rayLength", 1.5f);
        _rayTriggerFree = s.F("rayTriggerFree", 0.05f);
        _switchShape = s.F("switchShape", 0.032f);
        _deskGrab = s.F("deskGrabShape", 0.05f);
        _deskPress = s.F("deskPressShape", 0.035f);
        _deskReach = s.F("deskReach", 2.4f);
        var mat = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.55f, 0.8f, 1f, 0.7f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha };
        foreach (var h in _hands)
        {
            h.Beam = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.0015f, BottomRadius = 0.0015f, Height = 1, RadialSegments = 4, Rings = 1 }, MaterialOverride = mat, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            parent.AddChild(h.Beam);
        }
    }

    void Bind(Control c, int hand) => c.Haptic = (i, sec) => Pulse(hand, i, sec);

    /// <summary>What hand `h` is on now (held, pressing or touching), if anything.</summary>
    public Control OnControl(int h) => _hands[h].Held ?? _hands[h].Pressing ?? _hands[h].Hover;
    public Control HeldBy(int h) => _hands[h].Held;

    /// <summary>Headset. Returns, per hand, whether its grip belongs to a control this frame.</summary>
    /// <summary>A hand at `grip` is on or near one of her controls (within `margin` times its reach): your grip there is
    /// meant for the control, not for something carried at your belt.</summary>
    public bool InReach(Vector3 grip, float margin = 1.5f)
    {
        foreach (var c in _controls)
        {
            if (!c.Enabled) continue;
            if (c.DistanceTo(grip) < margin * (c.Kind == Control.Kinds.Grab ? _grabRadius : _touchRadius)) return true;
        }
        return false;
    }

    public bool[] UpdateXR(Frame[] frames)
    {
        var busy = new bool[2];
        for (int hand = 0; hand < 2; hand++)
        {
            var f = frames[hand];
            var h = _hands[hand];
            bool gripPressed = f.GripDown && !h.GripWas, triggerPressed = f.TriggerDown && !h.TriggerWas;
            h.GripWas = f.GripDown;
            h.TriggerWas = f.TriggerDown;
            h.P.Position = f.Grip;
            h.P.Thumb = f.Thumb;
            if (!f.Tracked) { Release(hand); continue; }
            if (h.Held != null)
            {
                if (f.GripDown) h.Held.GrabMove(h.P);
                else { h.Held.GrabEnd(h.P); h.Held = null; }
                busy[hand] = true;
                h.Beam.Visible = false;
                continue;
            }
            if (h.Pressing != null && !f.TriggerDown && !f.GripDown) { h.Pressing.PressEnd(); h.Pressing = null; }
            Control best = null;
            double bestScore = 1;
            foreach (var c in _controls)
            {
                if (!c.Enabled) continue;
                if (c.Kind == Control.Kinds.Grab && c.Held && !c.MultiGrab) continue;
                double s = c.DistanceTo(f.Grip) / (c.Kind == Control.Kinds.Grab ? _grabRadius : _touchRadius);
                if (c.Kind == Control.Kinds.Press) s = Math.Min(s, c.DistanceTo(f.RayOrigin) / _touchRadius);
                if (s < bestScore) { best = c; bestScore = s; }
            }
            // Nothing in reach: the pointer ray, for switches and buttons, only while the trigger is let go (or was, when it took this one).
            Vector3? rayHit = null;
            if (best == null && _rayLength > 0 && RayOn && (f.Trigger < _rayTriggerFree || h.ByRay))
            {
                double first = _rayLength;
                foreach (var c in _controls)
                {
                    if (c.Kind != Control.Kinds.Press || !c.Enabled) continue;
                    double d = c.RayDistance(f.RayOrigin, f.RayDir, out double along);
                    if (d < _switchShape && along < first) { first = along; best = c; rayHit = f.RayOrigin + f.RayDir * (float)along; }
                }
            }
            ShowBeam(h, f.RayOrigin, rayHit);
            if (best != h.Hover)
            {
                if (best != null) Pulse(hand, rayHit != null ? 0.06f : 0.12f, 0.01f);
                h.Hover = best;
            }
            h.ByRay = rayHit != null;
            if (best?.Kind == Control.Kinds.Grab)
            {
                busy[hand] = true;
                if (gripPressed)
                {
                    Bind(best, hand);
                    best.GrabStart(h.P);
                    h.Held = best;
                    Pulse(hand, 0.4f, 0.025f);
                }
            }
            else if (best?.Kind == Control.Kinds.Press)
            {
                // (Pointing at a switch doesn't take the hand's grip.)
                if (rayHit == null) busy[hand] = true;
                if ((triggerPressed || (gripPressed && rayHit == null)) && h.Pressing == null)
                {
                    Bind(best, hand);
                    best.PressStart();
                    h.Pressing = best;
                }
            }
        }
        RefreshHover();
        return busy;
    }

    void ShowBeam(Hand h, Vector3 origin, Vector3? hit)
    {
        h.Beam.Visible = hit != null;
        if (hit == null) return;
        var d = hit.Value - origin;
        float len = d.Length();
        if (len < 1e-3f) { h.Beam.Visible = false; return; }
        var y = d / len;
        var x = y.Cross(Mathf.Abs(y.Y) < 0.9f ? Vector3.Up : Vector3.Right).Normalized();
        var z = x.Cross(y);
        h.Beam.GlobalTransform = new Transform3D(new Basis(x, y * len, z), origin + d * 0.5f);
    }

    /// <summary>Let go of everything a hand has (it went out of tracking, or you got out).</summary>
    public void Release(int hand)
    {
        var h = _hands[hand];
        if (h.Held != null) { h.Held.GrabEnd(h.P); h.Held = null; }
        if (h.Pressing != null) { h.Pressing.PressEnd(); h.Pressing = null; }
        h.Hover = null;
        h.ByRay = false;
        h.Beam.Visible = false;
        RefreshHover();
    }

    public void ReleaseAll()
    {
        Release(0);
        Release(1);
        DeskLetGo();
        if (_deskPressing != null) { _deskPressing.PressEnd(); _deskPressing = null; }
        _deskHover = null;
        RefreshHover();
    }

    // ---- desktop ----

    Control _deskHover, _deskHeld, _deskPressing;
    readonly Pointer _deskP = new();
    public Control DeskHover => _deskHover;
    public Control DeskHeld => _deskHeld;

    /// <summary>The control under the middle of the screen (the first along the look, within reach).</summary>
    public void UpdateDesk(Vector3 origin, Vector3 dir)
    {
        Control best = null;
        double first = _deskReach;
        foreach (var c in _controls)
        {
            if (!c.Enabled) continue;
            double d = c.RayDistance(origin, dir, out double along);
            if (d < (c.DeskShape ?? (c.Kind == Control.Kinds.Grab ? _deskGrab : _deskPress)) && along < first) { first = along; best = c; }
        }
        _deskHover = best;
        RefreshHover();
    }

    /// <summary>The left button pressed: a switch pressed, or the hand put on (or taken off) a lever or the wheel. Whether the click was the controls'.</summary>
    public bool DeskDown()
    {
        var c = _deskHover;
        if (_deskHeld != null && (c == null || c == _deskHeld)) { DeskLetGo(); return true; }
        if (c == null) return false;
        if (c.Kind == Control.Kinds.Press)
        {
            Bind(c, -1);
            c.PressStart();
            _deskPressing = c;
            return true;
        }
        DeskLetGo();
        Bind(c, -1);
        _deskP.Position = c.GrabPoint();
        c.GrabStart(_deskP);
        _deskHeld = c;
        RefreshHover();
        return true;
    }

    public void DeskUp()
    {
        if (_deskPressing == null) return;
        _deskPressing.PressEnd();
        _deskPressing = null;
    }

    /// <summary>Desktop, each frame: a control the mouse's hand is on that works by itself (a lever pumped) is worked; one that was shut away is let go.</summary>
    public void DeskTick(double dt)
    {
        if (_deskHeld != null && !_deskHeld.Enabled) { DeskLetGo(); return; }
        _deskHeld?.DeskWork(dt);
    }

    /// <summary>The mouse works the control the hand is on.</summary>
    public void DeskNudge(float dx, float dy) => _deskHeld?.Nudge(dx, dy);

    public void DeskLetGo()
    {
        if (_deskHeld == null) return;
        _deskHeld.GrabEnd(_deskP);
        _deskHeld = null;
        RefreshHover();
    }

    void RefreshHover()
    {
        foreach (var c in _controls)
            c.SetHover(c == _deskHover || c == _deskHeld || c == _deskPressing || OnControl(0) == c || OnControl(1) == c);
    }
}
