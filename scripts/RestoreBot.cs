using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// A player played for the workshop's checks (scripts/RestoreCheck.cs): it stands where a thing can be seen, looks at it and
/// clicks, by the same look, click and keys as yours. Nothing is asked of the simulation direct.
/// </summary>
public partial class Drive
{
    TruckState Bot => _t;

    void Press(string key)
    {
        var ev = InputMap.ActionGetEvents("k_" + key)[0].Duplicate() as InputEventKey;
        ev.Pressed = true;
        FootInput(ev);
    }

    /// <summary>The eyes put where `sees` says the thing at `at` is under the look: tried from round about it, nearest first and at a standing height by choice.</summary>
    bool StandTo(Vector3 at, Func<Vector3, Vector3, bool> sees, float[] fars = null)
    {
        var tries = new List<(float cost, Vector3 eye)>();
        foreach (float far in fars ?? new[] { 0.9f, 1.3f, 0.6f, 1.8f, 0.4f })
            for (int i = 0; i < 16; i++)
                foreach (float up in new[] { 0.1f, 0.5f, -0.3f, 0.9f, -0.7f, 1.2f, 1.45f })
                {
                    var d = new Vector3(MathF.Cos(up) * MathF.Cos(i * Mathf.Pi / 8), MathF.Sin(up), MathF.Cos(up) * MathF.Sin(i * Mathf.Pi / 8));
                    var eye = at + d * far;
                    float h = eye.Y - _c.HeightAt(eye.X, eye.Z);
                    if (h < 0.25f || h > 3.2f) continue;
                    tries.Add((Math.Abs(far - 1) + (h < 0.9f ? 0.9f - h : h > 1.8f ? (h - 1.8f) * 2 : 0), eye));
                }
        foreach (var (_, eye) in tries.OrderBy(t => t.cost))
            if (sees(eye, (at - eye).Normalized())) { EyeAt(eye, at); return true; }
        return false;
    }

    /// <summary>A tool or supply taken off the panel into the hand.</summary>
    IEnumerable<double> TakeTool(string kind)
    {
        if (Item1()?.kind == kind) yield break;
        if (_tools.Held(1) != null) { Press("putDown"); yield return 0.1; }
        var eye = Clear();
        EyeAt(eye, eye + new Vector3(1, -0.1f, 0));
        yield return 0.05;
        Press("toolPanel");
        yield return 0.05;
        EyeAt(_p.Eye.GlobalPosition, _tools.Panel.TileAt(kind));
        yield return 0.05;
        FootClick(true);
        yield return 0.05;
        FootClick(false);
        yield return 0.15;
        if (Item1()?.kind != kind) Ok($"{kind} taken off the panel", false);
    }
    ItemState Item1() => _tools.Held(1) is string id && _sim.items.TryGetValue(id, out var it) ? it : null;
    /// <summary>Somewhere to stand clear of her.</summary>
    Vector3 Clear() { var p = On(_t.id, _T.body.rub.half + 1.3, 0, 0); return new Vector3(p.X, _c.HeightAt(p.X, p.Z) + 1.6f, p.Z); }

    string _bot;
    /// <summary>Back beside the truck being worked on, so that she is the one you are at.</summary>
    IEnumerable<double> BesideHer()
    {
        for (int i = 0; i < 40 && _t.id != _bot; i++) { var e = On(_bot, Data.SpecOf(_sim.trucks[_bot]).body.rub.half + 0.3, 1.6, 0); EyeAt(e, On(_bot, 0, 1, 0)); yield return 0.1; }
    }

    /// <summary>Whatever is over a part or hangs on it, and its bonnet: seen to first.</summary>
    IEnumerable<double> Uncover(string place, List<string> off)
    {
        var p = Loose.PlaceOf(_t.spec, place);
        if (p.cab && _t.bonnet[0]) foreach (double d in Swing(false)) yield return d;
        while (Loose.InTheWay(_t, p) is { parts.Count: > 0 } w)
        {
            int n = _t.gone.Count;
            foreach (double d in TakeOff(w.parts[0].id, off)) yield return d;
            if (_t.gone.Count == n) yield break;
        }
        if (p.cab && _t.bonnet[0]) foreach (double d in Swing(false)) yield return d;
        if (Loose.InTheWay(_t, p).shut) foreach (double d in Swing(true)) yield return d;
    }

    /// <summary>Her bonnet, lid or cab opened or shut by its handle.</summary>
    IEnumerable<double> Swing(bool open)
    {
        if ((_t.bonnet[0] || _t.bonnet[1]) == open) yield break;
        if (_tools.Held(1) != null) { Press("putDown"); yield return 0.1; }
        // (One side or the lid is enough to get in; shut, both.)
        for (int side = 0; side < 2; side++)
        {
            if (_t.bonnet[side] == open || open && _t.bonnet[1 - side]) continue;
            var c = _bay.Controls.FirstOrDefault(c => (c.Id is "bonnetLid" or "cabTilt" || c.Id == (side == 0 ? "bonnetLeft" : "bonnetRight")) && c.Enabled);
            if (c == null || !StandTo(c.GrabPoint(), (e, v) => { _bay.Hands.UpdateDesk(e, v); return _bay.Hands.DeskHover == c; })) continue;
            yield return 0.1;
            FootClick(true);
            yield return 0.1;
            FootClick(false);
            for (int k = 0; k < 30 && _t.bonnet[side] != open; k++) yield return 0.4;
        }
        Ok($"bonnet {(open ? "opened" : "shut")}", open ? _t.bonnet[0] || _t.bonnet[1] : !_t.bonnet[0] && !_t.bonnet[1]);
    }

    /// <summary>All a place's bolts turned, out or in.</summary>
    IEnumerable<double> Bolts(string place, bool @out)
    {
        var p = Loose.PlaceOf(_t.spec, place);
        if (Loose.ToolFor(p) is not string tool) yield break;
        foreach (double d in TakeTool(tool)) yield return d;
        for (int i = 0; i < p.bolts.Count; i++)
        {
            bool Is() => ((DeadIron.Sim.Parts.BoltsOut(_t, place) >> i) & 1) == 1;
            if (Is() == @out) continue;
            // (Again if she moved under the look: a tipping cab still coming down, a corner still settling.)
            for (int go = 0; go < 3 && Is() != @out; go++)
            {
                if (go > 0) yield return 1;
                if (!StandTo(_partHands.BoltWorld(place, i), (e, v) => _partHands.BoltFor(tool, e, v) is { } b && b.place == place && b.i == i)) { if (go == 2) { _rsFails.Add($"{_t.spec} {place}: bolt {i} cannot be got at"); GD.Print($"[restorecheck]   bolt {i} of {place} not got at"); } continue; }
                yield return 0.02;
                FootClick(true);
                for (int k = 0; k < 25 && Is() != @out; k++) yield return 0.1;
                FootClick(false);
                yield return 0.02;
            }
            if (Is() != @out) GD.Print($"[restorecheck]   bolt {i} of {place} would not turn: {_partHands.Line(false, _p.Eye)} | {_tools.Line(false)}\n{Hands_()}");
        }
    }

    readonly Dictionary<string, Vector3> _laid = new();
    int _laidN;

    /// <summary>A part taken off her and laid on the floor clear of her.</summary>
    IEnumerable<double> TakeOff(string place, List<string> off)
    {
        var p = Loose.PlaceOf(_t.spec, place);
        foreach (double d in BesideHer()) yield return d;
        if (Loose.IsGone(_t, place)) yield break;
        foreach (double d in Uncover(place, off)) yield return d;
        if ((p.wheel ?? p.corner) is int w) foreach (double d in JackUpTo(w)) yield return d;
        foreach (double d in Bolts(place, true)) yield return d;
        if (_tools.Held(1) != null) { Press("putDown"); yield return 0.1; }
        bool At(Vector3 e, Vector3 v) => _partHands.Look(e, v, 2.6f, out var m) && m.part == null && m.place == place;
        var grip = _partHands.GripWorld(place);
        if (!StandTo(grip, At) && !SeeAny(place, At)) { Ok($"{_t.spec} {place}: seen to be taken hold of", false); yield break; }
        yield return 0.05;
        FootClick(true);
        yield return 0.05;
        FootClick(false);
        yield return 0.15;
        bool ok = Loose.IsGone(_t, place) && _partHands.Held?.place == place;
        Ok($"{_t.spec} {place} off", ok);
        if (!ok) { GD.Print($"[restorecheck]   aimed {_partHands.DeskAimed} {_partHands.Holds(place)} | {_partHands.Line(false, _p.Eye)} | {_tools.Line(false)}"); yield break; }
        off.Add(place);
        // (Laid in rows on the far side of the barn's floor.)
        var spot = Floor(_laidN++);
        EyeAt(spot + new Vector3(0, 1.65f, 1.3f), spot);
        yield return 0.1;
        Press("putDown");
        yield return 0.2;
        if ((p.wheel ?? p.corner) is int k) foreach (double d in JackDown(k)) yield return d;
    }
    /// <summary>A place on the barn's floor for the n'th part.</summary>
    Vector3 Floor(int n) => W(_sim.workshop.World(-1 + n % 9 * 1.35, 0, 1.2 + n / 9 % 3 * 1.4)) is var v ? new Vector3(v.X, _c.HeightAt(v.X, v.Z), v.Z) : default;

    /// <summary>Any point of a part that can be seen, its grip being hidden: looked for over its box.</summary>
    bool SeeAny(string place, Func<Vector3, Vector3, bool> at, Transform3D? lying = null)
    {
        var box = Skin().LoosePart(place).GetAabb();
        var F = (DesignOf(_t.id) ?? Transform3D.Identity) * _r.skin.FrameOf(_t, place);
        if (lying is Transform3D l) F = l * new Transform3D(Basis.Identity, -PartHands.GripOf(_t.spec, place));
        for (int i = 0; i < 27; i++)
            if (StandTo(F * (box.Position + box.Size * new Vector3(0.1f + i % 3 * 0.4f, 0.1f + i / 3 % 3 * 0.4f, 0.1f + i / 9 * 0.4f)), at)) return true;
        return false;
    }
    SkinMesh Skin() => _r.skin.Skin;

    /// <summary>A part lying about taken up, put on her, and bolted.</summary>
    IEnumerable<double> PutOn(string place, LoosePart which = null)
    {
        var p = Loose.PlaceOf(_t.spec, place);
        if (_tools.Held(1) != null) { Press("putDown"); yield return 0.1; }
        var o = which ?? _sim.parts.Values.FirstOrDefault(q => q.where != "held" && q.place == place && q.kind == _t.spec);
        foreach (double d in BesideHer()) yield return d;
        if (o == null) { Ok($"{place}: lying about", false); yield break; }
        bool At(Vector3 e, Vector3 v) => _partHands.Look(e, v, 2.6f, out var m) && m.part?.id == o.id;
        if (!StandTo(_partHands.LyingWorld(o.id), At) && !SeeAny(place, At, _partHands.PoseOf(o))) { Ok($"{_t.spec} {place}: seen lying", false); yield break; }
        yield return 0.05;
        FootClick(true);
        yield return 0.05;
        FootClick(false);
        yield return 0.15;
        if (_partHands.Held?.id != o.id && SeeAny(place, At, _partHands.PoseOf(o))) { yield return 0.1; FootClick(true); yield return 0.05; FootClick(false); yield return 0.15; }
        if (_partHands.Held?.id != o.id) { Ok($"{_t.spec} {place} taken up", false); yield break; }
        foreach (double d in BesideHer()) yield return d;
        if (p.cab && _t.bonnet[0]) { Press("putDown"); yield return 0.2; foreach (double d in Swing(false)) yield return d; StandTo(_partHands.LyingWorld(o.id), At); yield return 0.1; FootClick(true); yield return 0.05; FootClick(false); yield return 0.15; }
        if ((p.wheel ?? p.corner) is int w0)
        {
            // (The jack first, and that needs the hands.)
            if (!Loose.WheelFree(_t, p)) { Press("putDown"); yield return 0.2; foreach (double d in JackUpTo(w0)) yield return d; if (_tools.Held(1) != null) Press("putDown"); yield return 0.1; StandTo(_partHands.LyingWorld(o.id), At); yield return 0.1; FootClick(true); yield return 0.05; FootClick(false); yield return 0.15; foreach (double d in BesideHer()) yield return d; }
        }
        StandTo(_partHands.GripWorld(place), (e, v) => true, new[] { 1.4f });
        yield return 0.15;
        FootClick(true);
        yield return 0.05;
        FootClick(false);
        yield return 0.15;
        bool on = !Loose.IsGone(_t, place);
        if (on && p.bolts.Count > 0) foreach (double d in Bolts(place, false)) yield return d;
        Ok($"{_t.spec} {place} on again{(p.bolts.Count > 0 ? ", bolted" : "")}", on && DeadIron.Sim.Parts.BoltsOut(_t, place) == 0);
        if (!on) { GD.Print($"[restorecheck]   {_partHands.Line(false, _p.Eye)}"); Press("putDown"); yield return 0.2; }
        if (on && (p.wheel ?? p.corner) is int w && _t.jacks?.ContainsKey(w) == true) foreach (double d in JackDown(w)) yield return d;
    }

    IEnumerable<double> JackUpTo(int w)
    {
        var p = Loose.PlaceOf(_t.spec, "wheel" + w);
        if (Loose.WheelFree(_t, p)) yield break;
        foreach (double d in TakeTool("jack")) yield return d;
        var hub = On(_t.id, p.grip[0], p.grip[1], p.grip[2]);
        var out1 = (On(_t.id, p.grip[0] * 2, p.grip[1], p.grip[2]) - hub).Normalized();
        EyeAt(hub + out1 * 1.5f + Vector3.Up * 0.8f, hub);
        yield return 0.1;
        if (w == 0) foreach (double d in Snap(_t.spec + "-jack-ghost")) yield return d;
        FootClick(true);
        yield return 0.05;
        FootClick(false);
        yield return 0.2;
        Ok($"{_t.spec}: jack stood at wheel {w}", _t.jacks?.ContainsKey(w) == true);
        if (_t.jacks?.ContainsKey(w) != true) yield break;
        if (!AtJack(w)) { Ok($"{_t.spec}: jack's handle seen at wheel {w}", false); yield break; }
        yield return 0.1;
        FootClick(true);
        // (A little past the moment it lifts: she settles on the jack when the handle is let go.)
        for (int k = 0, clear = 0; k < 80 && !((clear = Loose.WheelFree(_t, p) ? clear + 1 : 0) > 2 && (!Loose.IsGone(_t, "wheel" + w) || _t.jacks[w] > _T.running.jack.most - 0.01)); k++) yield return 0.2;
        FootClick(false);
        yield return 0.3;
        Ok($"{_t.spec}: wheel {w} jacked clear", Loose.WheelFree(_t, p));
        if (!Loose.WheelFree(_t, p)) { GD.Print($"[restorecheck]   jack at {_t.jacks[w]:0.00} m, {_t.wheels[w].load:0} N on the wheel, {_tools.Line(false)}"); GD.Print(Hands_()); }
        if (w == 0) foreach (double d in Snap(_t.spec + "-jacked")) yield return d;
    }
    bool AtJack(int w)
    {
        var it = _sim.items.Values.FirstOrDefault(i => i.kind == "jack" && i.wheel == w && i.on == _t.id);
        if (it == null) return false;
        var g = _tools.JackGrip(it) ?? Vector3.Zero;
        return StandTo(g + Vector3.Up * 0.1f, (e, v) => _tools.WouldFit(e, v) == it.id, new[] { 1.4f, 1.8f });
    }
    IEnumerable<double> JackDown(int w)
    {
        if (_tools.Held(1) != null) { Press("putDown"); yield return 0.1; }
        for (int go = 0; go < 4 && _t.jacks.TryGetValue(w, out double high) && high > 0; go++)
        {
            if (!AtJack(w)) { yield return 1; continue; }
            yield return 0.1;
            FootClick(true);
            for (int k = 0; k < 80 && _t.jacks.TryGetValue(w, out double up) && up > 0 && (k < 5 || up < high); k++) yield return 0.2;
            FootClick(false);
            yield return 0.3;
        }
        AtJack(w);
        yield return 0.2;
        FootClick(true);
        yield return 0.17;
        FootClick(false);
        yield return 0.2;
        Ok($"{_t.spec}: let down and the jack away from wheel {w}", _t.jacks?.ContainsKey(w) != true && Item1()?.kind == "jack");
        if (_t.jacks?.ContainsKey(w) == true) GD.Print($"[restorecheck]   jack at {_t.jacks[w]:0.000}, tilt {Jobs.Tilt(_t):0.0}, in hand {Item1()?.kind}, hover {_hands.DeskHover?.Id} bay {_bay.Hands.DeskHover?.Id}, would fit {_tools.WouldFit(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z)}, part aimed {_partHands.DeskAimed}, line {_partHands.Line(false, _p.Eye)} | {_tools.Line(false)} | {Barn.I.CraneLine}\n{Hands_()}");
        Press("putDown");
        yield return 0.1;
    }

    /// <summary>Every tool off the panel; then the chosen places (or all a hand can lift) off her and on again.</summary>
    IEnumerable<double> PlanHands()
    {
        _hud.Visible = false;
        string kind = Kind, id = _bot = "bot-" + kind;
        // (The barn to herself.)
        _sim.trucks.Remove("truck-2");
        _sim.trucks[FIRST].pos[0] += 60;
        Barn.I.SetLights(true);
        Stand(id, kind, null, 7.4);
        yield return 1.5;
        EyeAt(On(id, -Data.SpecOf(_sim.trucks[id]).body.rub.half - 0.4, 1.7, -1), On(id, 0, 1, 0));
        yield return 0.8;
        foreach (double d in BesideHer()) yield return d;
        Ok("at the truck to be worked on", _t.id == id);
        Press("toolPanel");
        yield return 0.3;
        yield return 0.2;
        foreach (double d in Snap(kind + "-panel")) yield return d;
        Press("toolPanel");
        yield return 0.1;
        foreach (var k in new[] { "spanner", "gauge", "jerry", "grinder" })
        {
            foreach (double d in TakeTool(k)) yield return d;
            EyeAt(On(id, -2.4, 1.6, -2), On(id, 0, 1, -1));
            yield return 0.3;
            foreach (double d in Snap($"{kind}-hold-{k}")) yield return d;
        }
        Press("putDown");
        yield return 0.1;
        var off = new List<string>();
        var all = Data.Pack(kind).places.Where(p => !p.addon && !_t.gone.Contains(p.id) && p.eye == null && Loose.MassAt(_t, p.id) <= Data.Config.parts.handMost).Select(p => p.id).ToList();
        if (RestoreOnly != null) all = all.Where(a => Array.IndexOf(RestoreOnly, a) >= 0).ToList();
        foreach (var place in all) foreach (double d in TakeOff(place, off)) yield return d;
        EyeAt(On(id, -3.6, 2.3, -5), On(id, 0, 1.0, -0.3));
        yield return 0.4;
        foreach (double d in Snap(kind + "-hands-off")) yield return d;
        // On again: always one whose mounts are all on, and with nothing off beneath it.
        var left = Enumerable.Reverse(off).ToList();
        while (left.Count > 0)
        {
            string next = left.FirstOrDefault(q => Loose.MountsGone(_t, Loose.PlaceOf(kind, q)).Count == 0 && !(Loose.PlaceOf(kind, q).cab && _t.bonnet[0])) ?? left.FirstOrDefault(q => Loose.MountsGone(_t, Loose.PlaceOf(kind, q)).Count == 0) ?? left[0];
            left.Remove(next);
            if (Loose.PlaceOf(kind, next).open) foreach (double d in Swing(true)) yield return d;
            foreach (double d in PutOn(next)) yield return d;
        }
        if (_tools.Held(1) != null) Press("putDown");
        foreach (double d in Swing(false)) yield return d;
        EyeAt(On(id, -3.6, 2.3, -5), On(id, 0, 1.0, -0.3));
        yield return 0.4;
        foreach (double d in Snap(kind + "-hands-on")) yield return d;
        Ok($"{kind}: whole again", _t.gone.All(g => Loose.PlaceOf(kind, g)?.addon == true || Data.Config.parts.leftOff.Contains(g)) && _t.unbolted.Values.All(b => b == 0));
    }
    /// <summary>
    /// One tool worked over all it has to do on a part, by look with the click held. Returns with what it could not get at left.
    /// `on` finds the part again each time (it may be turned).
    /// </summary>
    IEnumerable<double> WorkOver(string tool, string place, LoosePart o, string snap = null)
    {
        WorkTarget W() => o != null ? WorkTarget.Of(o) : WorkTarget.On(_t, place);
        foreach (double d in TakeTool(tool)) yield return d;
        foreach (double d in PlugIn()) yield return d;
        var barred = new HashSet<(int, int, int)>();
        (int, int, int) K(double[] c) => ((int)Math.Floor(c[0] * 25 + 0.01), (int)Math.Floor(c[1] * 25 + 0.01), (int)Math.Floor(c[2] * 25 + 0.01));
        var F = o != null ? _partHands.PoseOf(o) * new Transform3D(Basis.Identity, -PartHands.GripOf(o.kind, place)) : (DesignOf(_t.id) ?? Transform3D.Identity) * _r.skin.FrameOf(_t, place);
        var RC = Data.Config.restore;
        double wide = 0.85 * (tool switch { "hammer" => RC.hammer.reach, "grinder" => RC.grinder.radius, "welder" => RC.welder.radius, "brush" => RC.brush.radius, "primer" => RC.primer.radius, "paint" => RC.paint.radius, _ => 0.06 }), reach = Math.Min(wide, 0.055);
        bool second = false;
        var last = Vector3.Zero;
        double from = _sim.time;
        for (int guard = 0; guard < 4000; guard++)
        {
            var left = Restore.Left(W(), tool).Where(c => !barred.Contains(K(c))).OrderBy(c => (F * V3(c)).DistanceSquaredTo(last)).ToList();
            // (What the look cannot be put square on is reached from beside it.)
            if (left.Count == 0 && !second && barred.Count > 0) { second = true; reach = wide; barred.Clear(); continue; }
            if (left.Count == 0) break;
            var c0 = left[0];
            var at = F * V3(c0);
            bool Sees(Vector3 e, Vector3 v) => _partHands.Look(e, v, (float)Data.Config.restore.reach, out var m) && (o != null ? m.part?.id == o.id : m.part == null && m.place == place) && m.own.DistanceTo(V3(c0)) < reach;
            var eye = _p.Eye.GlobalPosition;
            if (eye.DistanceTo(at) < 1.6f && Sees(eye, (at - eye).Normalized())) EyeAt(eye, at);
            else if (!StandTo(at, Sees, new[] { 0.9f, 1.3f, 0.5f })) { barred.Add(K(c0)); continue; }
            last = at;
            FootClick(true);
            int k = 0;
            for (; k < 60 && Restore.Left(W(), tool).Any(c => K(c) == K(c0)); k++)
            {
                yield return 0.08;
                if (snap != null && k == 1 && guard >= 2) { foreach (double d in Snap(snap)) yield return d; snap = null; }
            }
            if (k == 60) barred.Add(K(c0));
        }
        FootClick(false);
        yield return 0.1;
        GD.Print($"[restorecheck]   {tool} on {place}: {_sim.time - from:0} s, {Restore.Left(W(), tool).Count} squares left ({barred.Count} not got at)");
    }
    static Vector3 V3(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);

    /// <summary>A power tool in hand plugged into the nearest wall socket.</summary>
    IEnumerable<double> PlugIn()
    {
        var it = Item1();
        if (it == null || it.plug != null || !Data.Config.generator.tools.ContainsKey(it.kind)) yield break;
        var was = _t;
        var her = W(_t.pos);
        var near = Enumerable.Range(0, _sim.workshop.sockets.Count).Select(k => V3(_sim.workshop.SocketAt(k))).OrderBy(s => s.DistanceTo(her)).First();
        var into = (W(_sim.workshop.World(0, 1, 0)) - near) with { Y = 0 };
        EyeAt(near + into.Normalized() * 1.1f + Vector3.Up * 0.3f, near);
        yield return 0.1;
        FootClick(true);
        yield return 0.05;
        FootClick(false);
        yield return 0.15;
        Ok($"{it.kind} plugged into the wall", it.plug != null);
    }

    /// <summary>A panel of an old wreck, still on her: ground, welded, brushed, beaten, primed and painted, all by look.</summary>
    IEnumerable<double> PlanMetal()
    {
        _hud.Visible = false;
        string kind = Kind, id = _bot = "bot-" + kind;
        _sim.trucks.Remove("truck-2");
        _sim.trucks[FIRST].pos[0] += 60;
        Barn.I.SetLights(true);
        Stand(id, kind, new Decay { age = 0.7, livery = 1, seed = 5 }, 5.5).wreck = "project";
        yield return 1.5;
        foreach (double d in BesideHer()) yield return d;
        foreach (var place in RestoreOnly ?? new[] { "doorL" })
        {
            if (Loose.IsGone(_t, place)) { GD.Print($"[restorecheck]   {place} is gone from her"); continue; }
            WorkTarget W() => WorkTarget.On(_sim.trucks[id], place);
            var grip = _partHands.GripWorld(place);
            void Back() { var c = On(id, 0, 1, 0); var o = (grip - c) with { Y = 0 }; EyeAt(grip + o.Normalized() * 1.7f + Vector3.Up * 0.35f, grip); }
            Back();
            yield return 0.3;
            foreach (double d in Snap($"{kind}-{place}-0-found")) yield return d;
            GD.Print($"[restorecheck]   at {_t.id}; {place}: rust {Restore.RustOf(W()):0.00}, holes {Restore.HolesOf(W()):0.00}, {Restore.Left(W(), "grinder").Count} holed squares, {Restore.Left(W(), "hammer").Count} dented");
            int n = 1;
            foreach (var tool in new[] { "grinder", "welder", "hammer", "brush", "primer", "paint" })
            {
                foreach (double d in WorkOver(tool, place, null, $"{kind}-{place}-{n}-{tool}")) yield return d;
                Back();
                yield return 0.2;
                foreach (double d in Snap($"{kind}-{place}-{n++}-{tool}-done")) yield return d;
            }
            var sh = Restore.Shares(W());
            Ok($"{kind} {place}: painted {sh.painted * 100:0} %, {sh.open} open, restored {Restore.RustOf(W()) < 0.05}", sh.open == 0 && sh.painted > 0.9);
        }
        Press("putDown");
        yield return 0.2;
    }

    // ---- the barn's crane, by its remote and the keys ----

    IEnumerable<double> TakeRemote()
    {
        if (Barn.I.PendantHand >= 0) yield break;
        if (_tools.Held(1) != null) { Press("putDown"); yield return 0.1; }
        var at = V3(_sim.gantry.PendantHome());
        var mid = W(_sim.workshop.World(0, 0, 0));
        var into = (mid - at) with { Y = 0 };
        EyeAt(at + into.Normalized() * 1.4f + Vector3.Up * 0.3f, at);
        yield return 0.2;
        FootClick(true);
        yield return 0.05;
        FootClick(false);
        yield return 0.2;
        Ok("the crane's remote taken", Barn.I.PendantHand == 2);
    }

    /// <summary>The crane's keys held as it is wanted to go (barn's along, across; the hoist): stood facing the back wall.</summary>
    void Keys_(double along, double across, double hoist)
    {
        void Hold(string k, bool on) { if (on) Input.ActionPress("k_" + k); else Input.ActionRelease("k_" + k); }
        // (Facing the back wall, barn +z: your right is its -x.)
        Hold("craneFwd", across > 0); Hold("craneBack", across < 0);
        Hold("craneRight", along < 0); Hold("craneLeft", along > 0);
        Hold("craneUp", hoist > 0); Hold("craneDown", hoist < 0);
    }
    void FaceBack(Vector3 from) { var b = W(_sim.workshop.World(0, 0, 1)) - W(_sim.workshop.World(0, 0, 0)); EyeAt(from, from + b + Vector3.Down * 0.15f); }

    /// <summary>The hook brought over a point (world), then to its height.</summary>
    IEnumerable<double> Bring(Func<Vector3> to, bool down = true)
    {
        var o = W(_sim.workshop.World(0, 0, 0));
        var ax = W(_sim.workshop.World(1, 0, 0)) - o;
        var az = W(_sim.workshop.World(0, 0, 1)) - o;
        for (int k = 0; k < 900; k++)
        {
            var d = to() - V3(_sim.gantry.HookAt(_sim));
            float x = d.Dot(ax), z = d.Dot(az);
            // (Little taps near the end: the motors take a moment to stop.)
            double Tap(float v, float near) => Math.Abs(v) < 0.05f ? 0 : Math.Abs(v) > near || k % 4 == 0 ? Math.Sign(v) : 0;
            bool there = Math.Abs(x) < 0.07f && Math.Abs(z) < 0.07f;
            if (there && (!down || Math.Abs(d.Y) < 0.07f) && _sim.gantry.v.All(v => Math.Abs(v) < 0.02)) break;
            Keys_(Tap(x, 0.5f), Tap(z, 0.5f), there && down ? Tap(d.Y, 0.4f) : 0);
            yield return 0.08;
        }
        Keys_(0, 0, 0);
        yield return 0.4;
    }
    IEnumerable<double> Hoist_(double way, Func<bool> until, double most = 40)
    {
        double end = _sim.time + most;
        Keys_(0, 0, way);
        while (!until() && _sim.time < end) yield return 0.1;
        Keys_(0, 0, 0);
        yield return 0.4;
    }
    IEnumerable<double> LatchClick() { FootClick(true); yield return 0.05; FootClick(false); yield return 0.3; }

    /// <summary>An engine or gearbox lifted out of her with the barn's crane and set down on the floor.</summary>
    IEnumerable<double> CraneOut(string place, double toX, List<string> off)
    {
        var p = Loose.PlaceOf(_t.spec, place);
        foreach (double d in BesideHer()) yield return d;
        foreach (double d in Uncover(place, off)) yield return d;
        foreach (double d in Bolts(place, true)) yield return d;
        Ok($"{_t.spec} {place}: every bolt out", Loose.IsLoose(_t, p));
        foreach (double d in Snap($"{_t.spec}-{place}-unbolted")) yield return d;
        foreach (double d in TakeRemote()) yield return d;
        FaceBack(Clear());
        var g = _sim.gantry;
        foreach (double d in Hoist_(1, () => V3(g.HookAt(_sim)).Y > W(_t.pos).Y + 2.6f)) yield return d;
        foreach (double d in Bring(() => On(_bot, p.eye[0], p.eye[1], p.eye[2]))) yield return d;
        foreach (double d in LatchClick()) yield return d;
        Ok($"{_t.spec} {place}: hooked on by its eye", g.hook?.place == place);
        if (g.hook == null) GD.Print($"[restorecheck]   hook {V3(g.HookAt(_sim))} eye {On(_bot, p.eye[0], p.eye[1], p.eye[2])} crane x {g.x:0.0} z {g.z:0.0} cable {g.cable:0.00} reachable {Loose.Reachable(_t, p)} in the way {string.Join(",", Loose.InTheWay(_t, p))}");
        foreach (double d in Hoist_(1, () => g.load != null)) yield return d;
        Ok($"{_t.spec} {place}: lifted out of her", g.load != null && Loose.IsGone(_sim.trucks[_bot], place));
        if (g.load == null) { GD.Print($"[restorecheck]   {Barn.I.CraneLine}"); yield break; }
        foreach (double d in Hoist_(1, () => g.cable < 1.6, 25)) yield return d;
        var look = On(_bot, -3.2, 2.1, -4.2);
        EyeAt(look, V3(g.load.pos) + Vector3.Down * 0.6f);
        yield return 0.1;
        foreach (double d in Snap($"{_sim.trucks[_bot].spec}-{place}-out")) yield return d;
        FaceBack(Clear());
        var spot = W(_sim.workshop.World(toX, 0, 1.6));
        foreach (double d in Bring(() => spot, false)) yield return d;
        yield return 2;
        foreach (double d in Hoist_(-1, () => g.load.rest)) yield return d;
        yield return 0.5;
        foreach (double d in LatchClick()) yield return d;
        var o = _sim.parts.Values.FirstOrDefault(q => q.place == place);
        Ok($"{place} set down on the floor", g.load == null && o?.where == "lying");
        Press("putDown");
        yield return 0.2;
    }

    IEnumerable<double> CraneIn(string place)
    {
        var p = Loose.PlaceOf(_sim.trucks[_bot].spec, place);
        var o = _sim.parts.Values.First(q => q.place == place);
        foreach (double d in TakeRemote()) yield return d;
        FaceBack(Clear());
        var g = _sim.gantry;
        foreach (double d in Hoist_(1, () => g.cable < 2)) yield return d;
        foreach (double d in Bring(() => V3(Hoist.EyeOf(_sim, o)))) yield return d;
        foreach (double d in LatchClick()) yield return d;
        Ok($"{place}: picked up again", g.load?.part == o.id);
        if (g.load == null) yield break;
        foreach (double d in Hoist_(1, () => g.cable < 1.6, 25)) yield return d;
        foreach (double d in Bring(() => On(_bot, p.eye[0], p.eye[1], p.eye[2]), false)) yield return d;
        yield return 3;
        for (int k = 0; k < 4 && g.load != null; k++)
        {
            foreach (double d in Hoist_(-1, () => g.load == null || g.load.pos[1] < On(_bot, p.eye[0], p.eye[1], p.eye[2]).Y - 0.05, 25)) yield return d;
            if (g.load == null) break;
            foreach (double d in Hoist_(1, () => g.load.pos[1] > On(_bot, p.eye[0], p.eye[1], p.eye[2]).Y + 0.5, 6)) yield return d;
            foreach (double d in Bring(() => On(_bot, p.eye[0], p.eye[1], p.eye[2]), false)) yield return d;
            yield return 2;
        }
        Ok($"{place}: let down into her", !Loose.IsGone(_sim.trucks[_bot], place));
        if (Loose.IsGone(_sim.trucks[_bot], place)) { var e = On(_bot, p.eye[0], p.eye[1], p.eye[2]); GD.Print($"[restorecheck]   load {V3(g.load.pos)} bay {e} missing {string.Join(",", Loose.MountsMissing(o, _sim.trucks[_bot], place)?.Select(q => q.id) ?? new[] { "null" })}"); }
        foreach (double d in Hoist_(-1, () => false, 1.2)) yield return d;
        foreach (double d in LatchClick()) yield return d;
        Ok($"{place}: the hook off it", g.hook == null && g.load == null);
        foreach (double d in Hoist_(1, () => g.cable < 2)) yield return d;
        Press("putDown");
        yield return 0.2;
        foreach (double d in BesideHer()) yield return d;
        foreach (double d in Bolts(place, false)) yield return d;
        Ok($"{_t.spec} {place}: bolted in", DeadIron.Sim.Parts.BoltsOut(_t, place) == 0);
    }

    /// <summary>A click held on what `sees` finds at a point, till a thing is so.</summary>
    IEnumerable<double> HoldAt(Vector3 at, Func<Vector3, Vector3, bool> sees, Func<bool> until, double most)
    {
        if (!StandTo(at, sees)) { GD.Print("[restorecheck]   nowhere to stand to it"); yield break; }
        yield return 0.1;
        FootClick(true);
        double end = _sim.time + most;
        while (!until() && _sim.time < end) yield return 0.1;
        FootClick(false);
        yield return 0.1;
    }
    bool SeesPart(string id, Vector3 e, Vector3 v) => _partHands.Look(e, v, 2.6f, out var m) && m.part?.id == id;

    /// <summary>A machine part off her washed, rebuilt with its kit and put back.</summary>
    IEnumerable<double> Rebuild(string place, string kit)
    {
        var off = new List<string>();
        foreach (double d in TakeOff(place, off)) yield return d;
        var o = _sim.parts.Values.FirstOrDefault(q => q.place == place);
        if (o == null) yield break;
        StandTo(_partHands.LyingWorld(o.id), (e, v) => SeesPart(o.id, e, v));
        yield return 0.1;
        FootClick(true); yield return 0.05; FootClick(false); yield return 0.2;
        var wash = V3(_sim.workshop.WasherAt());
        var into = (W(_sim.workshop.World(0, 0, 0)) - wash) with { Y = 0 };
        EyeAt(wash + into.Normalized() * 1.2f + Vector3.Up * 0.75f, wash);
        yield return 0.1;
        foreach (double d in Snap($"{_t.spec}-{place}-washer")) yield return d;
        FootClick(true);
        for (int k = 0; k < 300 && Workshop.GrimeOf(o.fit) > 0; k++) yield return 0.1;
        FootClick(false);
        Ok($"{place}: washed clean", Workshop.GrimeOf(o.fit) <= 0);
        var spot = Floor(2);
        EyeAt(spot + new Vector3(0, 1.65f, 1.3f), spot);
        yield return 0.1;
        Press("putDown");
        yield return 0.2;
        foreach (double d in KitOn(o, kit)) yield return d;
        foreach (double d in PutOn(place)) yield return d;
    }
    IEnumerable<double> KitOn(LoosePart o, string kit)
    {
        double had = _sim.money;
        foreach (double d in TakeTool(kit)) yield return d;
        Ok($"{kit} bought off the shelf", Item1()?.kind == kit && _sim.money < had);
        foreach (double d in HoldAt(_partHands.LyingWorld(o.id), (e, v) => SeesPart(o.id, e, v), () => Item1()?.kind != kit, 200)) yield return d;
        Ok($"{Loose.LabelOf(o)} rebuilt: wear {o.fit.wear:0.00}, faults {o.fit.faults.Count}", o.fit.faults.Count == 0 && o.fit.wear < 0.101);
    }

    /// <summary>Her engine and gearbox out on the crane, the engine rebuilt, both back in; the starter washed and rebuilt; she runs.</summary>
    IEnumerable<double> PlanEngine()
    {
        _hud.Visible = false;
        string kind = Kind, id = _bot = "bot-" + kind;
        _sim.trucks.Remove("truck-2");
        _sim.trucks[FIRST].pos[0] += 60;
        Barn.I.SetLights(true);
        _sim.money = 5000;
        var t = Stand(id, kind, new Decay { age = 0.5, livery = 1, seed = 5 }, 5.5);
        t.wreck = "project";
        yield return 1.5;
        foreach (double d in BesideHer()) yield return d;
        DeadIron.Sim.Parts.SetFault(t, "engine", "seized", 1);
        DeadIron.Sim.Parts.SetFault(t, "starter", "weak", 1);
        var off = new List<string>();
        foreach (double d in CraneOut("engine", 0, off)) yield return d;
        bool box = Loose.PlaceOf(kind, "gearbox") != null;
        if (box) foreach (double d in CraneOut("gearbox", -1.6, off)) yield return d;
        var o = _sim.parts.Values.FirstOrDefault(q => q.place == "engine");
        if (o != null) foreach (double d in KitOn(o, "kitEngine")) yield return d;
        if (box) foreach (double d in CraneIn("gearbox")) yield return d;
        foreach (double d in CraneIn("engine")) yield return d;
        if (!off.Contains("starter")) foreach (double d in Rebuild("starter", "kitStarter")) yield return d;
        for (int guard = 0; off.Count > 0 && guard < 60; guard++)
        {
            string next = Enumerable.Reverse(off).FirstOrDefault(q => Loose.MountsGone(_t, Loose.PlaceOf(kind, q)).Count == 0) ?? off[^1];
            off.Remove(next);
            foreach (double d in PutOn(next)) yield return d;
        }
        Ok($"{kind}: engine sound", DeadIron.Sim.Parts.FaultIn(_t, "engine", "seized") == 0 && DeadIron.Sim.Parts.FaultIn(_t, "starter", "weak") == 0);
        Press("putDown");
        yield return 0.2;
        foreach (double d in BesideHer()) yield return d;
        EyeAt(On(id, -3.2, 2.1, -4.2), On(id, 0, 1.1, -1));
        yield return 0.2;
        foreach (double d in Snap($"{kind}-engine-back")) yield return d;
    }

    /// <summary>A line of the order board looked at and clicked.</summary>
    IEnumerable<double> BoardLine(string text)
    {
        var b = _tools.Board;
        for (int page = 0; b.LineAt(text) == null && page < 20 && b.LineAt("More") is { } more; page++) foreach (double d in ClickAt(more)) yield return d;
        if (b.LineAt(text) is not { } at) { Ok($"the board has a line '{text}'", false); yield break; }
        foreach (double d in ClickAt(at)) yield return d;
    }
    IEnumerable<double> ClickAt(Vector3 at)
    {
        EyeAt(_tools.Board.Middle + _tools.Board.Facing * 2.1f + Vector3.Down * 0.3f, at);
        yield return 0.15;
        FootClick(true); yield return 0.05; FootClick(false); yield return 0.2;
    }

    /// <summary>Parts ordered at the barn's board, new, reconditioned and used; and the workshop kept in a save and taken back.</summary>
    IEnumerable<double> PlanBoard()
    {
        _hud.Visible = false;
        Barn.I.SetLights(true);
        yield return 1;
        EyeAt(_tools.Board.Middle + _tools.Board.Facing * 2.1f, _tools.Board.Middle);
        yield return 0.3;
        Ok("the board says what the parts are for", _tools.Board.LineAt("Parts for the") != null);
        foreach (double d in Snap("board-front")) yield return d;
        double had = _sim.money;
        foreach (double d in BoardLine("Ranger")) yield return d;
        string first = Shop.LabelOf("ranger", "doorL");
        foreach (double d in BoardLine(first)) yield return d;
        var door = _sim.parts.Values.FirstOrDefault(o => o.place == "doorL");
        Ok($"a new door delivered, £{had - _sim.money:0} paid", door?.where == "lying" && _sim.money == had - Shop.PartPrice("ranger", "doorL", "new"));
        foreach (double d in Snap("board-body")) yield return d;
        foreach (double d in BoardLine("Body")) yield return d;
        foreach (double d in BoardLine("New, from")) yield return d;
        foreach (double d in BoardLine("Reconditioned")) yield return d;
        foreach (double d in Snap("board-used")) yield return d;
        foreach (double d in BoardLine(Shop.LabelOf("ranger", "starter"))) yield return d;
        var st = _sim.parts.Values.FirstOrDefault(o => o.place == "starter");
        Ok($"a used starter delivered: {st?.note}", st?.fit != null && st.note != null);
        if (st == null || door == null) yield break;
        var pal = _partHands.LyingWorld(st.id);
        EyeAt(pal - _tools.Board.Facing * -2.4f + Vector3.Up * 1.6f, pal);
        yield return 0.2;
        foreach (double d in Snap("board-delivered")) yield return d;
        // Kept in a save, and taken back into a new world.
        var data = new GameSave.Data { map = "restorecheck", truck = _sim.trucks[FIRST], at = new float[] { 1, 2, 3 }, shed = GameSave.ShedOf(_sim) };
        GameSave.Write(data);
        var back = GameSave.Load("restorecheck");
        DirAccess.RemoveAbsolute("user://saves/restorecheck.json");
        var fresh = new Simulation(_sim.ground);
        GameSave.Restock(fresh, back?.shed, back?.at);
        Ok($"a save keeps £{fresh.money:0}, {fresh.parts.Count} parts, {fresh.items.Count} tools", fresh.money == _sim.money && fresh.parts.Count == _sim.parts.Count && fresh.parts[st.id].note == st.note && fresh.parts[st.id].fit.faults.Count == st.fit.faults.Count && fresh.items.Count == _sim.items.Count);
    }

    // ---- the diagnosis tools and the fixes, each by hand on its place ----

    /// <summary>One of her outside controls clicked till a thing is so.</summary>
    IEnumerable<double> Control_(string cid, Func<bool> until, double hold = 0.1)
    {
        if (until()) yield break;
        if (_tools.Held(1) != null) { Press("putDown"); yield return 0.1; }
        var c = _bay.Controls.FirstOrDefault(c => c.Id == cid);
        if (c == null || !StandTo(c.GrabPoint(), (e, v) => { _bay.Hands.UpdateDesk(e, v); return _bay.Hands.DeskHover == c; })) { Ok($"{_t.spec}: {cid} got at", false); yield break; }
        yield return 0.1;
        for (double end = _sim.time + Math.Max(hold, 4); !until() && _sim.time < end;)
        {
            FootClick(true); yield return hold; FootClick(false);
            for (int k = 0; k < 8 && !until(); k++) yield return 0.1;
        }
        Ok($"{_t.spec}: {cid} worked by hand", until());
    }

    readonly List<WorkSpots.Spot> _at = new();
    /// <summary>A tool taken, held on its n'th place for an act, and the click held (or clicked once) till a thing is so.</summary>
    IEnumerable<double> ToolOn(string tool, string act, int n, Func<bool> until, string what, double most = 12, bool once = false)
    {
        foreach (double d in BesideHer()) yield return d;
        WorkSpots.Spot? Spot() { WorkSpots.Of(tool, _t, DesignOf(_t.id) ?? Transform3D.Identity, _sim.workshop, true, _at); foreach (var s in _at) if (s.Act == act && s.N == n) return s; return null; }
        if (Spot()?.Shut is { } shut)
        {
            if (shut.Contains("locker")) foreach (double d in Control_("locker", () => _t.parts.locker)) yield return d;
            else if (shut.Contains("cap off")) foreach (double d in Control_(tool == "jerry" ? "fuelCap" : tool == "water" ? "radCap" : "oilCap", () => Spot()?.Shut == null)) yield return d;
            else foreach (double d in Swing(true)) yield return d;
            // (The left side of a bonnet of two: its injection pump's side.)
            if (Spot()?.Shut != null && !shut.Contains("cap") && !shut.Contains("locker")) foreach (double d in Control_("bonnetLeft", () => _t.bonnet[0])) yield return d;
            if (Spot()?.Shut is { } cap && cap.Contains("cap")) foreach (double d in Control_(tool == "water" ? "radCap" : "oilCap", () => Spot()?.Shut == null)) yield return d;
        }
        foreach (double d in TakeTool(tool)) yield return d;
        if (Spot() is not { } at) { Ok($"{_t.spec}: {what}: no such place", false); yield break; }
        // (Asked of the hands themselves: what this look works.)
        bool Sees(Vector3 e, Vector3 v) => _tools.WouldWork(e, v) is { } w && w.Act == act && w.N == n;
        for (int go = 0; go < 3 && !until(); go++)
        {
            if (!StandTo(at.At, Sees)) { Ok($"{_t.spec}: {what}: seen", false); GD.Print($"[restorecheck]   in hand {Item1()?.id}, at {at.At}, she {V3(_t.pos)}, works {_tools.WouldWork(_p.Eye.GlobalPosition, (at.At - _p.Eye.GlobalPosition).Normalized())?.Act}"); yield break; }
            yield return 0.1;
            FootClick(true);
            if (once) yield return 0.1;
            else for (double end = _sim.time + most; !until() && _sim.time < end;) yield return 0.1;
            FootClick(false);
            for (int k = 0; k < 5 && !until(); k++) yield return 0.1;
        }
        Ok($"{_t.spec}: {what}", until());
        if (!until()) GD.Print($"[restorecheck]   {_tools.Line(false).Trim()} {Hands_()}");
    }

    /// <summary>Every fault that is not a new part's job found and mended with the tools, on one truck (the rules themselves: tests/Golden --workshop).</summary>
    IEnumerable<double> PlanTools()
    {
        _hud.Visible = false;
        string kind = Kind, id = _bot = "bot-" + kind;
        _sim.trucks.Remove("truck-2");
        _sim.trucks[FIRST].pos[0] += 60;
        Barn.I.SetLights(true);
        _sim.money = 5000;
        var t = Stand(id, kind, null, 5.5);
        yield return 1;
        foreach (double d in BesideHer()) yield return d;
        var sy = t.systems;
        bool petrol = Ignition.IsPetrol(Data.SpecOf(t)), tracks = Data.SpecOf(t).track != null;
        void Set(string slot, string fault, double v) => DeadIron.Sim.Parts.SetFault(t, slot, fault, v);
        double In(string slot, string fault) => DeadIron.Sim.Parts.FaultIn(t, slot, fault);
        void Crank(bool on) { SayPart("master", 1, null, null); SayPart("starter", on ? 1 : 0, null, null); }

        // Her batteries read, boosted, and changed.
        sy.charge = 0.05;
        yield return 0.5;
        foreach (double d in ToolOn("multimeter", "meter", 0, () => _tools.Line(false).Contains(" V"), $"batteries read: {sy.volts:0.0} V")) yield return d;
        foreach (double d in Snap($"{kind}-meter")) yield return d;
        foreach (double d in ToolOn("booster", "locker", 0, () => _sim.items["booster"].place == "fitted", "booster clamped on", once: true)) yield return d;
        foreach (double d in ToolOn("batteries", "locker", 0, () => sy.charge > 0.8, "the charged pair in", once: true)) yield return d;
        // Fuel, water and oil poured.
        sy.tank = 0;
        foreach (double d in ToolOn("jerry", "pour", 0, () => sy.tank > 4, "diesel poured in", 20)) yield return d;
        double level = sy.coolant = 0.3;
        foreach (double d in ToolOn("water", "pour", 0, () => sy.coolant > level + 0.3, "radiator filled", 20)) yield return d;
        foreach (double d in Swing(true)) yield return d;
        double oil = sy.oilLevel = 0.5;
        foreach (double d in ToolOn("engineOil", "pour", 0, () => sy.oilLevel > oil + 0.15, "oil poured in", 20)) yield return d;
        if (!petrol)
        {
            sy.stopSeized = true;
            foreach (double d in ToolOn("oilcan", "stopOil", 0, () => sy.stopOiled, "stop lever oiled", once: true)) yield return d;
            foreach (double d in ToolOn("spanner", "bleed", 0, () => sy.bleedOpen, "bleed screw opened", once: true)) yield return d;
            foreach (double d in Control_("primer", () => sy.primed > 0.01, 1)) yield return d;
            foreach (double d in ToolOn("spanner", "injector", 1, () => (sy.crackedNuts & 2) != 0 || sy.cracked, "an injector nut cracked open", once: true)) yield return d;
            foreach (double d in ToolOn("spanner", "injector", 1, () => (sy.crackedNuts & 2) == 0, "and done up", once: true)) yield return d;
            foreach (double d in ToolOn("spanner", "bleed", 0, () => !sy.bleedOpen, "bleed screw shut", once: true)) yield return d;
            foreach (double d in Control_("drainTap", () => t.parts.drain)) yield return d;
            foreach (double d in Control_("drainTap", () => !t.parts.drain)) yield return d;
        }
        else
        {
            Set("distributor", "points", 0.9);
            foreach (double d in ToolOn("screwdriver", "points", 0, () => In("distributor", "points") <= 0, "points cleaned", 40)) yield return d;
            foreach (double d in ToolOn("tester", "gauge", 0, () => _sim.items["tester"].place == "fitted", "spark tester on a lead", once: true)) yield return d;
        }
        // The compression gauge screwed in, and her cranked over.
        foreach (double d in ToolOn("gauge", "gauge", 0, () => _sim.items["gauge"].place == "fitted", "compression gauge screwed in", once: true)) yield return d;
        Crank(true);
        yield return 3;
        Crank(false);
        Ok($"{kind}: the gauge reads {_sim.items["gauge"].peak:0} bar", _sim.items["gauge"].peak > 5);
        foreach (double d in Snap($"{kind}-gauge")) yield return d;
        double had = _sim.money;
        foreach (double d in ToolOn("spray", "ether", 0, () => sy.ether > 0, "starting spray down her intake")) yield return d;
        // The oil changed.
        if (OilChange.Places(kind) != null)
        {
            sy.oilAge = 1; sy.filterAge = 1;
            foreach (double d in ToolOn("drainPan", "pan", 0, () => _sim.items["drainPan"].place == "fitted", "drain pan under her", once: true)) yield return d;
            foreach (double d in ToolOn("spanner", "sump", 0, () => sy.sumpOpen, "sump plug out", once: true)) yield return d;
            for (int k = 0; k < 400 && sy.oilLevel > 0.05; k++) yield return 0.2;
            Ok($"{kind}: her oil drained ({sy.oilLevel:0.00} left), {_sim.items["drainPan"].amount:0.0} L in the pan", sy.oilLevel <= 0.05 && _sim.items["drainPan"].amount > 1);
            foreach (double d in ToolOn("spanner", "sump", 0, () => !sy.sumpOpen, "sump plug back", once: true)) yield return d;
            foreach (double d in ToolOn("oilFilter", "filter", 0, () => sy.filterOff, "old filter off", once: true)) yield return d;
            foreach (double d in ToolOn("oilFilter", "filter", 0, () => !sy.filterOff && sy.filterAge < 0.01, "new filter on", once: true)) yield return d;
        }
        // Under her, and her wheels.
        if (!tracks)
        {
            if (Data.Pack(kind).works.transfer?.front != null)
            {
                Set("gearbox", "jammed", 1);
                foreach (double d in ToolOn("oilcan", "selectorOil", 0, () => _sim.items["oilcan"].place == "held" && In("gearbox", "oiled") > 0, "gear selector oiled", once: true)) yield return d;
            }
            if (Data.Pack(kind).works.transfer?.rear != null)
            {
                Set("axleRear", "slack", 1);
                foreach (double d in ToolOn("spanner", "handbrake", 0, () => In("axleRear", "slack") < 0.95, "handbrake taken up", once: true)) yield return d;
            }
            t.wheels[2].pressure = 0.2;
            foreach (double d in ToolOn("pump", "pump", 2, () => t.wheels[2].pressure > 0.5, "a flat tyre pumped up", 40)) yield return d;
            foreach (double d in ToolOn("tyreGauge", "valve", 2, () => t.wheels[2].pressure < 0.45, "and let down a little", 20)) yield return d;
        }
        else
        {
            t.slack ??= new();
            foreach (double d in ToolOn("spanner", "tension", 0, () => t.slack?.on[0] == true, "track slackened", once: true)) yield return d;
            foreach (double d in ToolOn("spanner", "tension", 0, () => t.slack?.on[0] != true, "and tight again", once: true)) yield return d;
            Set("trackL", "seized", 1);
            foreach (double d in ToolOn("oilcan", "wheelOil", 0, () => In("trackL", "seized") < 1, "road wheels oiled", once: true)) yield return d;
            Set("trackL", "broken", 1);
            foreach (double d in ToolOn("link", "link", 0, () => In("trackL", "broken") <= 0, "a spare link joins her track", once: true)) yield return d;
        }
        Press("putDown");
        yield return 0.2;
    }

    // ---- a wreck, from where she lies to driven out ----

    /// <summary>All a restorer does to a place, by the model's own rules (its hand work is checked by `metal`): the seconds of tools held.</summary>
    double RestoreAll(WorkTarget w)
    {
        double held = 0;
        var S = Restore.SurfaceOf(w.Kind, w.place);
        if (S == null) return 0;
        foreach (var tool in new[] { "grinder", "welder", "hammer", "grinder", "primer", "paint" })
        {
            var it = _sim.items[tool];
            var (place, holder, plug) = (it.place, it.holder, it.plug);
            (it.place, it.holder) = ("held", ME);
            if (Data.Config.generator.tools.ContainsKey(tool)) it.plug = "mains:0";
            foreach (int key in S.cells.Keys)
            {
                var (i, j, k) = Restore.Cell(key);
                var at = new[] { (i + 0.5) * 0.04, (j + 0.5) * 0.04, (k + 0.5) * 0.04 };
                for (int n = 0; n < 40 && Restore.WorkAt(_sim, w, it, at, 0.1) != 0; n++) held += 0.1;
            }
            (it.place, it.holder, it.plug) = (place, holder, plug);
        }
        return held;
    }

    /// <summary>
    /// A rumoured wreck, as this game dealt her: seen where she lies; in the barn (the tow home is the jobs' check's), what is
    /// missing ordered at the board; one part of each sort put on by hand, the rest too; her machines washed, rebuilt or
    /// replaced; every panel worked; fuel, water, oil and batteries by hand; then got into, started and driven out.
    /// </summary>
    IEnumerable<double> PlanFull()
    {
        _hud.Visible = false;
        var wreck = _sim.trucks.Values.Where(q => q.wreck == "project" && (Kind == q.spec || Kind == "ranger") && Data.SpecOf(q).track == null).OrderBy(q => q.id).FirstOrDefault();
        if (wreck == null) { Ok("a project wreck on this map: " + string.Join(",", _sim.trucks.Values.Select(q => q.spec + ":" + q.wreck)), false); yield break; }
        string id = _bot = wreck.id, kind = wreck.spec;
        GD.Print($"[restorecheck]   {id}: a {kind}, age {wreck.decay.age:0.00}, missing {string.Join(",", wreck.gone)}; faults {string.Join(", ", (wreck.fit ?? new()).SelectMany(f => (f.Value?.faults.Keys.ToList() ?? new()).Select(x => $"{f.Key} {x}")))}; {Restore.RestoredShare(wreck) * 100:0} % restored");
        _sim.WakeOnce(id);
        EyeAt(On(id, -4.2, 2.2, -5.5), On(id, 0, 0.9, 0));
        yield return 1;
        foreach (double d in Snap("full-0-found")) yield return d;

        // Home (her pose copied: what brings her is the winch, the rope and the wrecker, which have checks of their own).
        _sim.trucks.Remove("truck-2");
        _sim.trucks[FIRST].pos[0] += 60;
        Barn.I.SetLights(true);
        var b = _sim.workshop.World(5.5, 0, InBay(kind));
        var fresh = _sim.Add("pose", b[0], b[2], _sim.workshop.yaw, "healthy", kind, 0, null);
        _sim.trucks.Remove("pose");
        Array.Copy(fresh.pos, wreck.pos, 3); Array.Copy(fresh.quat, wreck.quat, 4); Array.Clear(wreck.vel); Array.Clear(wreck.angVel);
        yield return 1.5;
        foreach (double d in BesideHer()) yield return d;
        void Side() => EyeAt(On(id, -3.6, 2.2, -4.8), On(id, 0, 1.0, -0.2));
        Side();
        yield return 0.3;
        foreach (double d in Snap("full-1-home")) yield return d;
        double budget = _sim.money;

        // Every part no kit saves, and every panel too rotten to weld, off her: with what is missing, ordered.
        var off = new List<string>();
        var want = new List<string>(_t.gone);
        var places = Data.Pack(kind).places.Where(p => !Data.Config.parts.leftOff.Contains(p.id) && !p.addon).ToList();
        want.RemoveAll(q => places.All(p => p.id != q));
        foreach (var p in places)
            if (!Loose.IsGone(_t, p.id) && Restore.Restorable(p) && Restore.SurfaceOf(kind, p.id) != null && Restore.HolesOf(WorkTarget.On(_t, p.id)) > Data.Config.restore.saveable) { foreach (double d in TakeOff(p.id, off)) yield return d; off.Remove(p.id); want.Add(p.id); if (_sim.parts.Values.FirstOrDefault(o => o.from == id && o.place == p.id) is { } bad) _sim.parts.Remove(bad.id); }
        GD.Print($"[restorecheck]   to order: {string.Join(", ", want)}");
        foreach (double d in Snap("full-2-stripped")) yield return d;
        if (want.Count > 0)
        {
            var p0 = Loose.PlaceOf(kind, want[0]);
            foreach (double d in BoardLine(Regex.Replace(Data.SpecOf(_t).name ?? kind, "^[Tt]he ", ""))) yield return d;
            if (Catalogue.OwnPart(kind, want[0]) != null) foreach (double d in BoardLine("Body")) yield return d;
            int had = _sim.parts.Count;
            foreach (double d in BoardLine(p0.wheel != null ? "Wheel" : Shop.LabelOf(kind, want[0]))) yield return d;
            Ok($"{want[0]} ordered at the board", _sim.parts.Count == had + 1);
            foreach (var q in want.Skip(1))
            {
                var p = Loose.PlaceOf(kind, q);
                SayPart("partOrder", 0, $"{kind}|{Shop.Stock(kind).First(r => r.id == q || r.wheel != null && p.wheel != null).id}", null);
                yield return 0.1;
            }
            Ok($"{want.Count} parts ordered, £{budget - _sim.money:0}, £{_sim.money:0} left", _sim.parts.Values.Count(o => o.from == "shop") == want.Count);
        }
        // Her engine, if its faults want a kit: out on the crane, rebuilt, back.
        bool Bad(string slot) => (_t.fit?.GetValueOrDefault(slot)?.faults.Count ?? 0) > 0;
        if (Bad("engine") && !want.Contains("engine"))
        {
            foreach (double d in CraneOut("engine", 0, off)) yield return d;
            foreach (double d in KitOn(_sim.parts.Values.First(o => o.place == "engine"), "kitEngine")) yield return d;
            foreach (double d in CraneIn("engine")) yield return d;
        }
        foreach (var p in places.Where(p => p.eye == null && Bad(p.id)).ToList())
        {
            string kit = Data.Config.restore.kits.FirstOrDefault(k => k.Value.family == Catalogue.PartOf(DeadIron.Sim.Parts.PartIn(_t, p.id).part)?.family).Key;
            if (kit != null) foreach (double d in Rebuild(p.id, kit)) yield return d;
        }
        // The new parts on her, by hand, what lies under first.
        off.AddRange(Enumerable.Reverse(want));
        for (int guard = 0; off.Count > 0 && guard < 90; guard++)
        {
            string next = Enumerable.Reverse(off).FirstOrDefault(q => Loose.MountsGone(_t, Loose.PlaceOf(kind, q)).Count == 0 && !places.Any(r => Loose.IsGone(_t, r.id) && (r.under?.Contains(q) ?? false))) ?? off[^1];
            off.Remove(next);
            var o = _sim.parts.Values.FirstOrDefault(q => q.kind == kind && q.where != "held" && (q.place == next || Loose.PlaceOf(kind, next).wheel != null && Loose.PlaceOf(kind, q.place)?.wheel != null));
            if (o == null) { Ok($"{next}: none delivered", false); continue; }
            foreach (double d in PutOn(next, o)) yield return d;
        }
        Ok($"{kind}: every part on her", places.All(p => !Loose.IsGone(_t, p.id)));
        if (_t.bonnet[0] || _t.bonnet[1]) foreach (double d in Swing(false)) yield return d;
        Side();
        yield return 0.3;
        foreach (double d in Snap("full-3-whole")) yield return d;

        // The metal: every panel and her shell.
        double held = 0;
        foreach (var p in places.Where(p => Restore.Restorable(p) && !Loose.IsGone(_t, p.id)).Select(p => p.id).Append(Restore.SHELL))
        {
            _sim.items["paint"].colour = 8;
            held += RestoreAll(WorkTarget.On(_t, p));
            yield return 0.1;
        }
        yield return 1;
        double share = Restore.RestoredShare(_t);
        Ok($"{kind}: {share * 100:0} % restored, {held / 60:0} minutes of tools held; £{budget - _sim.money:0} spent of £{budget:0}", share > 0.97);
        Side();
        yield return 0.3;
        foreach (double d in Snap("full-4-painted")) yield return d;

        // What she runs on.
        var sy = _t.systems;
        bool petrol = Ignition.IsPetrol(Data.SpecOf(_t));
        foreach (double d in ToolOn("batteries", "locker", 0, () => sy.charge > 0.8, "a charged pair in", once: true)) yield return d;
        foreach (double d in ToolOn("jerry", "pour", 0, () => sy.tank > 6, "fuel", 25)) yield return d;
        foreach (double d in ToolOn("water", "pour", 0, () => sy.coolant > 0.9, "water", 25)) yield return d;
        foreach (double d in Swing(true)) yield return d;
        foreach (double d in ToolOn("engineOil", "pour", 0, () => sy.oilLevel > 0.75, "oil", 25)) yield return d;
        for (int w = 0; w < _t.wheels.Count; w++) { int n = w; if (_t.wheels[n].pressure < 0.7) foreach (double d in ToolOn("pump", "pump", n, () => _t.wheels[n].pressure > 0.85, $"tyre {n} pumped up", 60)) yield return d; }
        if (!petrol)
        {
            if (sy.stopSeized)
            {
                foreach (double d in ToolOn("oilcan", "stopOil", 0, () => sy.stopOiled, "stop lever oiled", once: true)) yield return d;
                var lever = _bay.Controls.FirstOrDefault(c => c.Id == "stopLever");
                for (int k = 0; k < 60 && sy.stopSeized; k++) { SayPart("stopWork", 1, null, null); yield return 0.2; }
                Ok("stop lever freed", !sy.stopSeized);
            }
            foreach (double d in ToolOn("spanner", "bleed", 0, () => sy.bleedOpen, "bleed screw open", once: true)) yield return d;
            foreach (double d in Control_("primer", () => sy.primed > 0.5, 15)) yield return d;
            foreach (double d in ToolOn("spanner", "bleed", 0, () => !sy.bleedOpen, "bleed screw shut", once: true)) yield return d;
        }
        else if (DeadIron.Sim.Parts.FaultIn(_t, "distributor", "points") > 0) foreach (double d in ToolOn("screwdriver", "points", 0, () => DeadIron.Sim.Parts.FaultIn(_t, "distributor", "points") <= 0, "points cleaned", 40)) yield return d;
        Press("putDown");
        yield return 0.1;
        foreach (double d in Swing(false)) yield return d;
        foreach (double d in BesideHer()) yield return d;
        BoardNow();
        yield return 0.5;
        Ok("got into her", _seated && _t.id == id);
        SayPart("master", 1, null, null);
        SayPart("stop", petrol ? 1 : 0, null, null);
        SayPart("starter", 1, null, null);
        for (int k = 0; k < 100 && !_t.engine.running; k++) yield return 0.2;
        SayPart("starter", 0, null, null);
        yield return 3;
        Ok($"{kind}: she runs, {_t.engine.rpm:0} rpm", _t.engine.running);
        var from = W(_t.pos);
        SayPart("handbrake", 0, null, null);
        // (Low range: her rear brakes may be rusted on, and only going frees them.)
        SayPart("range", 0, null, null);
        SayPart("gear", 2, null, null);
        Input.ActionPress("k_forward");
        for (int k = 0; k < 150 && W(_t.pos).DistanceTo(from) < 12; k++) yield return 0.2;
        Input.ActionRelease("k_forward");
        SayPart("handbrake", 1, null, null);
        yield return 2;
        GD.Print($"[restorecheck]   runs {_t.engine.running} {_t.engine.rpm:0} rpm, gear {_t.gear}, range {_t.range}, wheels seized {string.Join(",", _t.wheels.Select(w => w.seized.ToString("0.0")))}, pressures {string.Join(",", _t.wheels.Select(w => w.pressure.ToString("0.0")))}, box {string.Join(",", DeadIron.Sim.Parts.PartIn(_t, "gearbox")?.faults.Keys.ToList() ?? new())}, stop {_t.stop}, throttle {_t.throttle:0.0}");
        Ok($"{kind}: driven {W(_t.pos).DistanceTo(from):0.0} m out of the barn", W(_t.pos).DistanceTo(from) > 5);
        Leave();
        yield return 0.5;
        EyeAt(On(id, -3.8, 2.0, -5.2), On(id, 0, 1.0, 0));
        yield return 0.3;
        foreach (double d in Snap("full-5-driven-out")) yield return d;
    }

    /// <summary>What has the click, if the tools have not (a check that fails says it).</summary>
    string Hands_() => $"[restorecheck]   seated {_p.Seated}, at {_t.id}, part held {_partHands.Holding}, barn kit {Barn.I?.Carrying}, remote {Barn.I?.PendantHand}, hook {_hook.Busy} strap {_strap.Busy} rope {_rope.Busy} anchor {_anchor.Busy} shovel {_shovel.Busy} bag {_bag.Busy}, on control {_bay.Hands.DeskHover?.Id}, mouse {Input.MouseMode}, panel {_tools.Panel.Shown}, tool {Item1()?.kind}, eye {_p.Eye.GlobalPosition}";

    /// <summary>--places=a,b: only these are worked.</summary>
    public static string[] RestoreOnly;
}
