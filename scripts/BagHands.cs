using Godot;
using System;
using System.Collections.Generic;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// THE RECOVERY KIT, step 6: the lifting bag (the web game's app/kitHands.ts, the bag's part, and its
/// drawing; the rules are sim/LiftBag.cs). An exhaust jack: laid flat under her, its hose on a running
/// engine's tailpipe, her own exhaust blows it up and it lifts what is over it: a wheel out of a hole,
/// her side up to get planks under, a light truck back off her side. The Ranger carries the large one.
///
///   Desktop: look at the rolled bag on her and click (E, a controller's A) to take it. Carried, look at
///   the ground (under her, where she is to come up) and click: laid flat there, its hose in your hand.
///   Look at an exhaust the hose reaches and click: the hose goes on; start her and give her revs. Q (B)
///   with the hose in hand drops it (the bag lets down); with the rolled bag, back on her by her.
///   Empty-handed, look at a lying bag's hose end (or the hose on a pipe) and click: the hose is taken
///   (off the pipe); at the bag itself: it is rolled up and taken.
///   Headset: grip the rolled bag to take it; let go by her, back on her; anywhere else, on the ground.
///   Grip a lying bag's hose end to take the hose; the trigger by an exhaust puts it on. Let go of the
///   hose: dropped.
/// Drawn: each bag one draw call, its hose one more while laid.
/// </summary>
public sealed class BagHands
{
    readonly Simulation _sim;
    readonly string _me;
    readonly Func<string, Transform3D?> _designOf;
    readonly Func<float, float, float> _ground;
    readonly Action<string, double, string, double[]> _say;
    readonly Node _parent;
    readonly Dictionary<string, (MeshInstance3D bag, MeshInstance3D hose)> _drawn = new();
    readonly bool[] _gripWas = new bool[2], _trigWas = new bool[2];
    readonly Mesh _tube, _hoseMesh;
    readonly Material _rubber, _hoseMat;

    const float REACH = 3.2f, CONE_DEG = 22, GRAB = 0.35f, HAND_STOW = 0.6f, LAY_REACH = 4.5f;

    string _aimedPiece;
    int _aimedEnd;
    Vector3? _layAt;
    float _layYaw;
    string _aimedPipe;
    string _line = "";
    Func<Vector3> _feet = () => Vector3.Zero;

    public BagHands(Simulation sim, Node parent, string me, Func<string, Transform3D?> designOf, Func<float, float, float> ground, Action<string, double, string, double[]> say)
    {
        _sim = sim;
        _parent = parent;
        _me = me;
        _designOf = designOf;
        _ground = ground;
        _say = say;
        _rubber = new StandardMaterial3D { AlbedoColor = new Color(0.62f, 0.13f, 0.08f), Roughness = 0.8f };
        _hoseMat = new StandardMaterial3D { AlbedoColor = new Color(0.08f, 0.08f, 0.08f), Roughness = 0.7f };
        _tube = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 1, RadialSegments = 14, Rings = 1, Material = _rubber };
        _hoseMesh = new CylinderMesh { TopRadius = 0.025f, BottomRadius = 0.025f, Height = 1, RadialSegments = 6, Rings = 1, Material = _hoseMat };
    }

    static Vector3 V(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);

    KitPiece Held(int hand = -1)
    {
        foreach (var k in _sim.kit.Values) if (k.kind == "bag" && k.place == "held" && k.holder == _me && (hand < 0 || k.hand == hand)) return k;
        return null;
    }

    public bool Busy => Held() != null;
    public void Feet(Func<Vector3> feet) => _feet = feet;

    static bool Lying(KitPiece k) => k.place == "laid" || k.place == "rigged" || (k.place == "held" && k.down);

    /// <summary>Where a truck carries her bag (world, rolled up, its roll across her), or null.</summary>
    Transform3D? StowOf(string truck)
    {
        if (!_sim.trucks.TryGetValue(truck ?? "", out var t)) return null;
        var D = _designOf(truck);
        var st = Data.SpecOf(t).kitStow;
        if (D == null || st == null || !st.TryGetValue("bag", out var s)) return null;
        return D.Value * new Transform3D(new Basis(Vector3.Back, Mathf.Pi / 2), V(s) + Vector3.Up * 0.2f);
    }

    string TruckBy(Vector3 p, float reach)
    {
        string best = null;
        foreach (var t in _sim.trucks.Values)
            if (StowOf(t.id) is Transform3D T && T.Origin.DistanceTo(p) < reach) { reach = T.Origin.DistanceTo(p); best = t.id; }
        return best;
    }

    Vector3 Middle(KitPiece k) => new((float)k.at[0], _ground((float)k.at[0], (float)k.at[1]) + (float)Math.Max(0.05, k.lift / 2), (float)k.at[1]);
    Vector3 MouthAt(KitPiece k) => V(LiftBag.Mouth(k, _sim.ground));

    /// <summary>The hose's far end (world): on the pipe it is on, else lying at its mouth.</summary>
    Vector3 HoseEnd(KitPiece k)
    {
        var tid = (k.ends?[0] ?? "").Split('/')[0];
        if (k.place == "rigged" && _sim.trucks.TryGetValue(tid, out var t)) return V(LiftBag.Tailpipe(t));
        return MouthAt(k) + new Vector3(MathF.Sin((float)k.yaw), 0, MathF.Cos((float)k.yaw)) * 0.4f;
    }

    /// <summary>Each exhaust this bag's hose reaches, by where a hand (or a look) takes it nearest `near`.</summary>
    IEnumerable<(string truck, Vector3 at)> Pipes(KitPiece k, Vector3 near)
    {
        var m = LiftBag.Mouth(k, _sim.ground);
        var B = LiftBag.Of(k);
        foreach (var t in _sim.trucks.Values)
        {
            var tp = LiftBag.Tailpipe(t);
            double d = Math.Sqrt((tp[0] - m[0]) * (tp[0] - m[0]) + (tp[1] - m[1]) * (tp[1] - m[1]) + (tp[2] - m[2]) * (tp[2] - m[2]));
            if (d <= B.hose) yield return (t.id, V(LiftBag.PipeReach(t, new double[] { near.X, near.Y, near.Z })));
        }
    }

    // ---- desktop ----

    public void UpdateDesk(Vector3 eye, Vector3 look, bool on, bool free)
    {
        _aimedPiece = null;
        _aimedPipe = null;
        _layAt = null;
        _line = "";
        bool InView(Vector3 p, float reach = REACH) => (p - eye).Length() < reach && Mathf.RadToDeg(look.AngleTo(p - eye)) < CONE_DEG;
        var held = Held();
        if (held != null)
        {
            if (!held.down)
            {
                if (on)
                    for (float d = 0.4f; d <= LAY_REACH + 1.7f; d += 0.06f)
                    {
                        var p = eye + look * d;
                        float g = _ground(p.X, p.Z);
                        if (p.Y > g) continue;
                        if (new Vector2(p.X - eye.X, p.Z - eye.Z).Length() <= LAY_REACH) { _layAt = new Vector3(p.X, g, p.Z); _layYaw = MathF.Atan2(-look.X, -look.Z) + MathF.PI / 2; }
                        break;
                    }
                bool byHer = TruckBy(eye, (float)Data.Config.kit.stowReach + 1.2f) != null;
                _line = _layAt != null ? "\nthe lifting bag: click to lay it flat here (under her, where she is to come up)" : "\nthe lifting bag: look at the ground under her and click";
                _line += $" · {Keys.Names("putDown")}: {(byHer ? "back on her" : "put it down")}";
                return;
            }
            // Its hose in hand: an exhaust within its reach.
            float best = 14;
            if (on)
                foreach (var (truck, at) in Pipes(held, eye))
                {
                    float ang = Mathf.RadToDeg(look.AngleTo(at - eye));
                    if ((at - eye).Length() < (float)LiftBag.Of(held).look && ang < best) { best = ang; _aimedPipe = truck; }
                }
            _line = _aimedPipe != null ? "\nthe bag's hose: click to put it on this exhaust" : "\nthe bag's hose: take it to her exhaust and look at it";
            _line += $" · {Keys.Names("putDown")}: drop the hose";
            return;
        }
        if (!on || !free) return;
        float bestAng = float.MaxValue;
        foreach (var k in _sim.kit.Values)
        {
            if (k.kind != "bag" || k.place == "held") continue;
            void Try(Vector3 p, int end)
            {
                if (!InView(p)) return;
                float ang = look.AngleTo(p - eye);
                if (ang < bestAng) { bestAng = ang; _aimedPiece = k.id; _aimedEnd = end; }
            }
            if (k.place == "stowed") { if (StowOf(k.on) is Transform3D T) Try(T.Origin, 0); continue; }
            Try(Middle(k), 0);
            if (Lying(k)) Try(HoseEnd(k), 1);
        }
        if (_aimedPiece != null)
        {
            var k = _sim.kit[_aimedPiece];
            _line = k.place == "stowed" ? "\nthe lifting bag: click to take it"
                : _aimedEnd == 1 ? (k.place == "rigged" ? "\nthe bag's hose: click to take it off the exhaust" : "\nthe bag's hose: click to take it")
                : $"\nthe lifting bag ({k.load / 1000:0} kN, {k.lift * 100:0} cm high): click to roll it up and take it";
        }
    }

    public bool DeskClick()
    {
        var held = Held();
        if (held != null)
        {
            if (!held.down) { if (_layAt is Vector3 p) _say("bagLay", held.hand, held.id, new double[] { p.X, p.Z, _layYaw }); }
            else if (_aimedPipe != null) _say("bagHose", held.hand, $"{held.id}|{_aimedPipe}", null);
            return true;
        }
        if (_aimedPiece == null) return false;
        var f = _feet();
        _say("kitTake", 1, _aimedPiece, new double[] { f.X, f.Z, _aimedEnd });
        return true;
    }

    public bool DeskPutDown(Vector3 eye, Vector3 look)
    {
        var held = Held();
        if (held == null) return false;
        if (held.down) _say("kitLay", held.hand, held.id, new double[] { held.at[0], held.at[1], held.yaw });
        else if (TruckBy(eye, (float)Data.Config.kit.stowReach + 1.2f) != null) _say("kitStow", held.hand, held.id, null);
        else { var f = _feet(); _say("kitLay", held.hand, held.id, new double[] { f.X, f.Z, MathF.Atan2(-look.X, -look.Z) }); }
        return true;
    }

    // ---- headset ----

    public bool[] UpdateXR(CabHands.Frame[] f)
    {
        var mine = new bool[2];
        for (int h = 0; h < 2; h++)
        {
            bool gp = f[h].GripDown && !_gripWas[h], tp = f[h].TriggerDown && !_trigWas[h];
            bool released = _gripWas[h] && !f[h].GripDown;
            _gripWas[h] = f[h].GripDown;
            _trigWas[h] = f[h].TriggerDown;
            var held = Held(h);
            if (held != null)
            {
                mine[h] = true;
                if (released)
                {
                    // Let go: its hose in hand, the hose is dropped; the bag, at her, stowed, else laid under the hand.
                    if (held.down) _say("kitLay", h, held.id, new double[] { held.at[0], held.at[1], held.yaw });
                    else if (TruckBy(f[h].Grip, HAND_STOW) != null) _say("kitStow", h, held.id, null);
                    else _say("kitLay", h, held.id, new double[] { f[h].Grip.X, f[h].Grip.Z, 0 });
                    continue;
                }
                if (held.down && tp && f[h].Tracked)
                    foreach (var (truck, at) in Pipes(held, f[h].Grip))
                        if (at.DistanceTo(f[h].Grip) < (float)LiftBag.Of(held).reach) { _say("bagHose", h, $"{held.id}|{truck}", null); break; }
                continue;
            }
            if (!f[h].Tracked || !gp) continue;
            string pick = null;
            int end = 0;
            float bd = GRAB;
            foreach (var k in _sim.kit.Values)
            {
                if (k.kind != "bag" || k.place == "held") continue;
                if (k.place == "stowed") { if (StowOf(k.on) is Transform3D T && T.Origin.DistanceTo(f[h].Grip) < bd + 0.2f) { bd = T.Origin.DistanceTo(f[h].Grip) - 0.2f; pick = k.id; end = 0; } continue; }
                float dm = Middle(k).DistanceTo(f[h].Grip) - 0.3f, de = HoseEnd(k).DistanceTo(f[h].Grip);
                if (de < bd) { bd = de; pick = k.id; end = 1; }
                if (dm < bd) { bd = dm; pick = k.id; end = 0; }
            }
            if (pick == null) continue;
            var feet = _feet();
            _say("kitTake", h, pick, new double[] { feet.X, feet.Z, end });
            mine[h] = true;
        }
        return mine;
    }

    public string Line => _line;

    // ---- drawing ----

    static void Stretch(MeshInstance3D m, Vector3 a, Vector3 b)
    {
        var d = b - a;
        float len = d.Length();
        if (len < 1e-3f) { m.Visible = false; return; }
        var y = d / len;
        var x = Mathf.Abs(y.Y) < 0.95f ? y.Cross(Vector3.Up).Normalized() : y.Cross(Vector3.Right).Normalized();
        var z = x.Cross(y);
        m.Visible = true;
        m.GlobalTransform = new Transform3D(new Basis(x, y * len, z), (a + b) / 2);
    }

    public void Draw(Transform3D eye, bool xr, Vector3[] grips)
    {
        foreach (var k in _sim.kit.Values)
        {
            if (k.kind != "bag") continue;
            if (!_drawn.TryGetValue(k.id, out var d))
            {
                d = (new MeshInstance3D { Mesh = _tube, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, TopLevel = true },
                     new MeshInstance3D { Mesh = _hoseMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, TopLevel = true });
                _parent.AddChild(d.bag);
                _parent.AddChild(d.hose);
                _drawn[k.id] = d;
            }
            var B = LiftBag.Of(k);
            var roll = new Vector3((float)B.roll.radius * 2, (float)B.roll.length, (float)B.roll.radius * 2);
            d.bag.Visible = true;
            d.hose.Visible = false;
            if (Lying(k))
            {
                // A tube squashed to its height: its section's width the flat and the round ends, its height `lift`.
                float y = (float)Math.Max(B.flat, k.lift);
                float w = (float)((Math.PI * B.diameter - Math.PI * y) / 2) + y;
                var along = new Vector3(MathF.Sin((float)k.yaw), 0, MathF.Cos((float)k.yaw));
                var side = along.Cross(Vector3.Up);
                var g = new Vector3((float)k.at[0], _ground((float)k.at[0], (float)k.at[1]), (float)k.at[1]);
                d.bag.GlobalTransform = new Transform3D(new Basis(side * w, along * (float)B.length, Vector3.Up * y), g + Vector3.Up * (y / 2));
                Vector3 end;
                if (k.place == "held") end = xr ? grips[k.hand] : eye.Origin + new Vector3(-eye.Basis.Z.X, 0, -eye.Basis.Z.Z).Normalized() * 0.4f + Vector3.Down * 0.7f;
                else end = HoseEnd(k);
                Stretch(d.hose, MouthAt(k), end);
            }
            else if (k.place == "stowed")
            {
                if (StowOf(k.on) is not Transform3D T) { d.bag.Visible = false; continue; }
                d.bag.GlobalTransform = new Transform3D(T.Basis * Basis.FromScale(roll), T.Origin);
            }
            else if (k.place == "held")
            {
                if (k.holder != _me) { d.bag.Visible = false; continue; }
                var flat = new Vector3(-eye.Basis.Z.X, 0, -eye.Basis.Z.Z).Normalized();
                var at = xr ? grips[k.hand] : eye.Origin + flat * 0.5f + new Vector3(-flat.Z, 0, flat.X) * 0.3f + Vector3.Down * 0.6f;
                d.bag.GlobalTransform = new Transform3D(new Basis(new Vector3(flat.Z, 0, -flat.X), Mathf.Pi / 2) * Basis.FromScale(roll), at);
            }
            else d.bag.Visible = false;
        }
    }

    public void LetGo()
    {
        var held = Held();
        if (held == null) return;
        if (held.down) _say("kitLay", held.hand, held.id, new double[] { held.at[0], held.at[1], held.yaw });
        else _say("kitStow", held.hand, held.id, null);
    }
}
