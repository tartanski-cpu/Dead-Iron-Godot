using Godot;
using System;
using System.Collections.Generic;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// THE RECOVERY KIT, step 3: the tree strap and its snatch block (the web game's app/kitHands.ts, the
/// strap's part; the rules are sim/Planks.cs RigStrap / BlockAt / StepStraps and the winch's `via`).
/// Her strap rides coiled on her (her kind's `kitStow.strap`). Taken, it is carried; put round a tree
/// or post it hangs its snatch block there. With her winch hook in hand, the block takes the cable
/// through it (scripts/HookHands.cs), and the hook goes back on one of her own tow hooks: two lines
/// pull her, twice the pull at half the speed. Too much and the strap frays, then parts.
///
///   Desktop: look at her coiled strap and click (E, a controller's A) to take it. Carried, look at a
///   tree or post within reach (the yellow ring) and click: it goes round it. Click at the ground: put
///   down there. Q (B): back on her if you are by her, else down at your feet. Look at a rigged strap's
///   block, or a strap lying, and click: taken up (not while the cable runs through it).
///   Headset: grip her coil (or a block, or a strap lying) to take it; carried while the grip is held.
///   The trigger by a trunk puts it round it; let go by her coil's place, back on her; anywhere else, on
///   the ground.
/// Drawn: each strap a coil, or a band round its trunk with its block: two draw calls a strap.
/// </summary>
public sealed class StrapHands
{
    readonly Simulation _sim;
    readonly string _me, _truck;
    readonly Func<string, Transform3D?> _designOf;
    readonly Func<float, float, float> _ground;
    readonly Action<string, double, string, double[]> _say;
    readonly Node _parent;
    readonly MeshInstance3D _ring;
    readonly Dictionary<string, (MeshInstance3D coil, MeshInstance3D block)> _drawn = new();
    readonly bool[] _gripWas = new bool[2], _trigWas = new bool[2];
    readonly Material _strapMat, _steel;
    readonly Mesh _coil, _band, _blockMesh;

    const float REACH = 3.2f, CONE_DEG = 22, GRAB = 0.3f, HAND_STOW = 0.6f;

    /// <summary>Desktop: what a click would do now.</summary>
    string _aimedAnchor, _aimedPiece;
    bool _groundSeen;
    string _line = "";

    public StrapHands(Simulation sim, string truck, Node parent, string me, Func<string, Transform3D?> designOf, Func<float, float, float> ground, Action<string, double, string, double[]> say)
    {
        _sim = sim;
        _truck = truck;
        _parent = parent;
        _me = me;
        _designOf = designOf;
        _ground = ground;
        _say = say;
        _strapMat = new StandardMaterial3D { AlbedoColor = new Color(0.85f, 0.55f, 0.12f), Roughness = 0.85f };
        _steel = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.32f, 0.3f), Metallic = 0.6f, Roughness = 0.45f };
        _coil = new TorusMesh { InnerRadius = 0.11f, OuterRadius = 0.2f, Rings = 16, RingSegments = 6, Material = _strapMat };
        _band = new TorusMesh { InnerRadius = 0.16f, OuterRadius = 0.2f, Rings = 16, RingSegments = 4, Material = _strapMat };
        _blockMesh = new CylinderMesh { TopRadius = 0.07f, BottomRadius = 0.07f, Height = 0.06f, RadialSegments = 10, Rings = 1, Material = _steel };
        _ring = new MeshInstance3D
        {
            Name = "StrapRing",
            Mesh = new TorusMesh { InnerRadius = 0.26f, OuterRadius = 0.31f, Rings = 16, RingSegments = 6 },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1f, 0.85f, 0.2f), NoDepthTest = true },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        parent.AddChild(_ring);
    }

    static Vector3 V(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);

    KitPiece Held(int hand = -1)
    {
        foreach (var k in _sim.kit.Values) if (k.kind == "strap" && k.place == "held" && k.holder == _me && (hand < 0 || k.hand == hand)) return k;
        return null;
    }

    /// <summary>A strap in my hand.</summary>
    public bool Busy => Held() != null;
    public int Hand => Held()?.hand ?? -1;

    bool CableThrough(string id) { foreach (var t in _sim.trucks.Values) if (t.Through(id)) return true; return false; }

    /// <summary>Where a truck carries her strap (world), or null.</summary>
    Vector3? StowOf(string truck)
    {
        if (!_sim.trucks.TryGetValue(truck ?? "", out var t)) return null;
        var D = _designOf(truck);
        var st = Data.SpecOf(t).kitStow;
        if (D == null || st == null || !st.TryGetValue("strap", out var s)) return null;
        return D.Value * V(s);
    }

    /// <summary>Where a piece is to be taken by (world): its coil on her, its block on its tree, or where it lies.</summary>
    Vector3? WhereOf(KitPiece k)
    {
        if (k.place == "stowed") return StowOf(k.on);
        if (k.place == "rigged") { var b = Planks.BlockAt(k, _sim.ground); return b != null ? V(b) : null; }
        if (k.place == "laid") return new Vector3((float)k.at[0], _ground((float)k.at[0], (float)k.at[1]) + 0.05f, (float)k.at[1]);
        return null;
    }

    /// <summary>Trees and posts with no strap on them yet, near `p`.</summary>
    IEnumerable<Anchor> FreeAnchors(Vector3 p, float r)
    {
        foreach (var a in _sim.ground.Anchors.Values)
        {
            if (Math.Abs(a.x - p.X) > r || Math.Abs(a.z - p.Z) > r) continue;
            bool used = false;
            foreach (var k in _sim.kit.Values) if (k.place == "rigged" && k.anchor == a.id) { used = true; break; }
            if (!used) yield return a;
        }
    }

    void ShowRing(string anchorId, float scale = 1)
    {
        var a = _sim.ground.AnchorById(anchorId);
        _ring.Visible = a != null;
        if (a != null) { _ring.GlobalPosition = V(_sim.ground.AnchorPoint(a)); _ring.Scale = Vector3.One * scale; }
    }

    // ---- desktop ----

    /// <summary>Each frame on foot (desktop). `free`: nothing else in hand.</summary>
    public void UpdateDesk(Vector3 eye, Vector3 look, bool on, bool free)
    {
        _aimedAnchor = _aimedPiece = null;
        _groundSeen = false;
        _line = "";
        bool InView(Vector3 p) => (p - eye).Length() < REACH && Mathf.RadToDeg(look.AngleTo(p - eye)) < CONE_DEG;
        var held = Held();
        if (held != null)
        {
            if (on)
            {
                float off = float.MaxValue;
                foreach (var a in FreeAnchors(eye, REACH + 1))
                {
                    var p = V(_sim.ground.AnchorPoint(a));
                    if (!InView(p)) continue;
                    float ang = look.AngleTo(p - eye);
                    if (ang < off) { off = ang; _aimedAnchor = a.id; }
                }
                if (_aimedAnchor == null)
                    for (float d = 0.4f; d <= 4; d += 0.08f)
                    {
                        var p = eye + look * d;
                        if (p.Y <= _ground(p.X, p.Z)) { _groundSeen = true; break; }
                    }
            }
            ShowRing(_aimedAnchor);
            bool byHer = StowOf(held.on) is Vector3 s && s.DistanceTo(eye) < (float)Data.Config.kit.stowReach + 1.2f;
            _line = _aimedAnchor != null ? "\nthe strap: click to put it round this (its block hangs there)"
                : _groundSeen ? "\nthe strap: click to put it down here" : "\nthe strap: carry it to a tree or post, look at it and click";
            _line += $" · {Keys.Names("putDown")}: {(byHer ? "back on her" : "put it down")}";
            return;
        }
        _ring.Visible = false;
        if (!on || !free) return;
        float best = float.MaxValue;
        foreach (var k in _sim.kit.Values)
        {
            if (k.kind != "strap" || k.place == "held" || WhereOf(k) is not Vector3 p || !InView(p)) continue;
            float ang = look.AngleTo(p - eye);
            if (ang < best) { best = ang; _aimedPiece = k.id; }
        }
        if (_aimedPiece != null)
        {
            var k = _sim.kit[_aimedPiece];
            _line = k.place == "rigged" ? (CableThrough(k.id) ? "\nthe strap's block: the cable runs through it (take the hook out of it first)" : "\nthe strap: click to take it off the tree")
                : k.place == "stowed" ? "\nthe tree strap and block: click to take it" : "\nthe strap: click to take it up";
        }
    }

    /// <summary>Desktop: the left click. True if it was the strap's.</summary>
    public bool DeskClick()
    {
        var held = Held();
        if (held != null)
        {
            if (_aimedAnchor != null) _say("kitRig", 1, $"{held.id}|{_aimedAnchor}", null);
            else if (_groundSeen) PutDown(held, null);
            return true;
        }
        if (_aimedPiece == null || CableThrough(_aimedPiece)) return false;
        _say("kitTake", 1, _aimedPiece, null);
        return true;
    }

    void PutDown(KitPiece held, Vector3? at)
    {
        var p = at ?? _parentEye();
        _say("kitLay", held.hand, held.id, new double[] { p.X, p.Z, 0 });
    }

    Func<Vector3> _parentEye = () => Vector3.Zero;
    /// <summary>Where the player stands now (for putting a thing down at the feet).</summary>
    public void Feet(Func<Vector3> feet) => _parentEye = feet;

    /// <summary>Desktop Q (a controller's B): back on her by her, else down at your feet. True if it was the strap's.</summary>
    public bool DeskPutDown(Vector3 eye)
    {
        var held = Held();
        if (held == null) return false;
        if (StowOf(held.on) is Vector3 s && s.DistanceTo(eye) < (float)Data.Config.kit.stowReach + 1.2f) _say("kitStow", 1, held.id, null);
        else PutDown(held, null);
        _ring.Visible = false;
        return true;
    }

    // ---- headset ----

    /// <summary>Each frame on foot in the headset. Returns the hands the strap has.</summary>
    public bool[] UpdateXR(CabHands.Frame[] f)
    {
        var mine = new bool[2];
        string showFor = null;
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
                if (!f[h].Tracked) continue;
                // The trigger by a trunk: round it.
                string near = null;
                float bd = (float)Data.Config.kit.strap.rigReach;
                foreach (var a in FreeAnchors(f[h].Grip, bd + 1))
                {
                    float d = V(_sim.ground.AnchorPoint(a)).DistanceTo(f[h].Grip);
                    if (d < bd) { bd = d; near = a.id; }
                }
                showFor = near;
                if (tp && near != null) { _say("kitRig", h, $"{held.id}|{near}", null); continue; }
                if (released)
                {
                    if (StowOf(held.on) is Vector3 s && s.DistanceTo(f[h].Grip) < HAND_STOW) _say("kitStow", h, held.id, null);
                    else _say("kitLay", h, held.id, new double[] { f[h].Grip.X, f[h].Grip.Z, 0 });
                }
                continue;
            }
            if (!f[h].Tracked || !gp) continue;
            foreach (var k in _sim.kit.Values)
            {
                if (k.kind != "strap" || k.place == "held" || CableThrough(k.id) || WhereOf(k) is not Vector3 p || p.DistanceTo(f[h].Grip) > GRAB) continue;
                var feet = _parentEye();
                _say("kitTake", h, k.id, new double[] { feet.X, feet.Z });
                mine[h] = true;
                break;
            }
        }
        ShowRing(showFor);
        return mine;
    }

    /// <summary>The readout's line (desktop).</summary>
    public string Line => _line;

    // ---- drawing ----

    /// <summary>Each frame: every strap drawn where it is (coiled on her, in a hand, lying, or round its tree with its block).</summary>
    public void Draw(Transform3D eye, bool xr, Vector3[] grips)
    {
        foreach (var k in _sim.kit.Values)
        {
            if (k.kind != "strap") continue;
            if (!_drawn.TryGetValue(k.id, out var d))
            {
                d = (new MeshInstance3D { Mesh = _coil, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, TopLevel = true },
                     new MeshInstance3D { Mesh = _blockMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, TopLevel = true });
                _parent.AddChild(d.coil);
                _parent.AddChild(d.block);
                _drawn[k.id] = d;
            }
            d.block.Visible = false;
            d.coil.Visible = true;
            d.coil.Mesh = _coil;
            if (k.place == "stowed")
            {
                var D = _designOf(k.on);
                if (D == null || StowOf(k.on) is not Vector3 s) { d.coil.Visible = false; continue; }
                // (Hung on its peg on her side: the coil stands against her.)
                d.coil.GlobalTransform = new Transform3D(D.Value.Basis * new Basis(Vector3.Forward, Mathf.Pi / 2), s);
            }
            else if (k.place == "held")
            {
                if (k.holder != _me) { d.coil.Visible = false; continue; }
                Vector3 at;
                if (xr) at = grips[k.hand];
                else
                {
                    var flat = new Vector3(-eye.Basis.Z.X, 0, -eye.Basis.Z.Z).Normalized();
                    at = eye.Origin + flat * 0.6f + new Vector3(-flat.Z, 0, flat.X) * 0.3f + Vector3.Down * 0.6f;
                }
                d.coil.GlobalTransform = new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2), at);
            }
            else if (k.place == "rigged" && Planks.BlockAt(k, _sim.ground) is double[] b)
            {
                // A band round the trunk, and its block hanging on the side toward her winch.
                var p = V(b);
                d.coil.Mesh = _band;
                d.coil.GlobalTransform = new Transform3D(Basis.Identity, p);
                var to = p;
                foreach (var t in _sim.trucks.Values) for (int n = 0; n < t.LineCount(); n++) if (t.Line(n).via?.strap == k.id) to = V(_sim.Fairlead(t, n));
                var dir = new Vector3(to.X - p.X, 0, to.Z - p.Z);
                dir = dir.LengthSquared() > 1e-4f ? dir.Normalized() : Vector3.Forward;
                d.block.Visible = true;
                d.block.GlobalTransform = new Transform3D(new Basis(dir.Cross(Vector3.Up).Normalized(), Mathf.Pi / 2), p + dir * 0.26f);
            }
            else if (k.place == "laid")
            {
                var p = new Vector3((float)k.at[0], _ground((float)k.at[0], (float)k.at[1]) + 0.03f, (float)k.at[1]);
                d.coil.GlobalTransform = new Transform3D(Basis.Identity, p);
            }
            else d.coil.Visible = false;
        }
    }

    /// <summary>Getting into her with the strap in hand: it goes back on her.</summary>
    public void LetGo()
    {
        var held = Held();
        if (held != null) _say("kitStow", held.hand, held.id, null);
        _ring.Visible = false;
    }
}
