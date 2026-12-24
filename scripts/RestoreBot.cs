using System;
using System.Collections.Generic;
using System.Linq;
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
            if (!StandTo(_partHands.BoltWorld(place, i), (e, v) => _partHands.BoltFor(tool, e, v) is { } b && b.place == place && b.i == i)) { _rsFails.Add($"{_t.spec} {place}: bolt {i} cannot be got at"); continue; }
            yield return 0.02;
            FootClick(true);
            for (int k = 0; k < 40 && Is() != @out; k++) yield return 0.1;
            FootClick(false);
            yield return 0.02;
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
    IEnumerable<double> PutOn(string place)
    {
        var p = Loose.PlaceOf(_t.spec, place);
        if (_tools.Held(1) != null) { Press("putDown"); yield return 0.1; }
        var o = _sim.parts.Values.FirstOrDefault(q => q.where != "held" && q.place == place && q.kind == _t.spec);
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
        for (int k = 0; k < 80 && !(Loose.WheelFree(_t, p) && (!Loose.IsGone(_t, "wheel" + w) || _t.jacks[w] > _T.running.jack.most - 0.01)); k++) yield return 0.2;
        FootClick(false);
        yield return 0.3;
        Ok($"{_t.spec}: wheel {w} jacked clear", Loose.WheelFree(_t, p));
        if (w == 0) foreach (double d in Snap(_t.spec + "-jacked")) yield return d;
    }
    bool AtJack(int w)
    {
        var it = _sim.items.Values.First(i => i.kind == "jack" && i.wheel == w && i.on == _t.id);
        var g = _tools.JackGrip(it) ?? Vector3.Zero;
        return StandTo(g + Vector3.Up * 0.1f, (e, v) => _tools.WouldFit(e, v) == it.id, new[] { 1.4f, 1.8f });
    }
    IEnumerable<double> JackDown(int w)
    {
        if (_tools.Held(1) != null) { Press("putDown"); yield return 0.1; }
        if (!AtJack(w)) yield break;
        yield return 0.1;
        FootClick(true);
        for (int k = 0; k < 80 && _t.jacks.TryGetValue(w, out double up) && up > 0; k++) yield return 0.2;
        FootClick(false);
        yield return 0.3;
        FootClick(true);
        yield return 0.05;
        FootClick(false);
        yield return 0.2;
        Ok($"{_t.spec}: let down and the jack away from wheel {w}", _t.jacks?.ContainsKey(w) != true && Item1()?.kind == "jack");
        if (_t.jacks?.ContainsKey(w) == true) GD.Print($"[restorecheck]   jack at {_t.jacks[w]:0.000}, tilt {Jobs.Tilt(_t):0.0}, in hand {Item1()?.kind}, would fit {_tools.WouldFit(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z)}, part aimed {_partHands.DeskAimed}, line {_partHands.Line(false, _p.Eye)} | {_tools.Line(false)} | {Barn.I.CraneLine}");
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
            WorkTarget W() => WorkTarget.On(_t, place);
            var grip = _partHands.GripWorld(place);
            void Back() { var c = On(id, 0, 1, 0); var o = (grip - c) with { Y = 0 }; EyeAt(grip + o.Normalized() * 1.7f + Vector3.Up * 0.35f, grip); }
            Back();
            yield return 0.3;
            foreach (double d in Snap($"{kind}-{place}-0-found")) yield return d;
            GD.Print($"[restorecheck]   {place}: rust {Restore.RustOf(W()):0.00}, holes {Restore.HolesOf(W()):0.00}, {Restore.Left(W(), "grinder").Count} holed squares, {Restore.Left(W(), "hammer").Count} dented");
            int n = 1;
            foreach (var tool in new[] { "grinder", "welder", "hammer", "brush", "primer", "paint" })
            {
                foreach (double d in WorkOver(tool, place, null, $"{kind}-{place}-{n}-{tool}")) yield return d;
                Back();
                yield return 0.2;
                foreach (double d in Snap($"{kind}-{place}-{n++}-{tool}-done")) yield return d;
            }
            var sh = Restore.Shares(W());
            Ok($"{kind} {place}: painted {sh.painted * 100:0} %, {sh.open} open", sh.open == 0 && sh.painted > 0.9);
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

    /// <summary>--places=a,b: only these are worked.</summary>
    public static string[] RestoreOnly;
}
