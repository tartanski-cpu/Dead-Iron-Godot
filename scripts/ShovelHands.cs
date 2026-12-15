using Godot;
using System;
using System.Collections.Generic;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// THE RECOVERY KIT, step 5: the shovel (the web game's app/kitHands.ts, the shovel's part; the rule is
/// sim/Planks.cs ShovelStroke and the ground's own `Spade`: sim/Soil.cs, sim/Dig.cs). Her shovel rides
/// clipped flat to her side (her kind's `kitStow.shovel`). A stroke with the blade empty takes a spadeful
/// out of the ground; the next throws it where it is to land, so a hole by a wheel and a heap away from it,
/// or a ruts' ridge cut down, or a hole filled in.
///
///   Desktop: look at her shovel and click (E, a controller's A) to take it. Carried, look at the ground
///   within 2.9 m and click: a spadeful out; click again at the ground within 4.5 m: thrown there. Q (B):
///   back on her by her, else down at your feet.
///   Headset: grip it to take it (by its shaft). Blade to the ground and the trigger takes a spadeful; the
///   trigger again throws it the way the shovel points, further the higher it points. Let go by her clips,
///   back on her; anywhere else, on the ground.
/// Drawn: the shovel one draw call, its spadeful one more while full.
/// </summary>
public sealed class ShovelHands
{
    readonly Simulation _sim;
    readonly string _me;
    readonly Func<string, Transform3D?> _designOf;
    readonly Func<float, float, float> _ground;
    readonly Action<string, double, string, double[]> _say;
    readonly Node _parent;
    readonly Dictionary<string, (MeshInstance3D tool, MeshInstance3D soil)> _drawn = new();
    readonly bool[] _gripWas = new bool[2], _trigWas = new bool[2];
    readonly Mesh _mesh, _soilMesh;
    readonly Material _wood, _earth;

    const float REACH = 3.2f, CONE_DEG = 22, GRAB = 0.35f, HAND_STOW = 0.6f;
    static ShovelConfig S => Data.Config.kit.shovel;

    string _aimedPiece;
    Vector3? _strokeAt;
    string _line = "";
    Func<Vector3> _feet = () => Vector3.Zero;

    public ShovelHands(Simulation sim, Node parent, string me, Func<string, Transform3D?> designOf, Func<float, float, float> ground, Action<string, double, string, double[]> say)
    {
        _sim = sim;
        _parent = parent;
        _me = me;
        _designOf = designOf;
        _ground = ground;
        _say = say;
        _wood = new StandardMaterial3D { AlbedoColor = new Color(0.55f, 0.4f, 0.24f), Roughness = 0.85f, VertexColorUseAsAlbedo = true };
        _earth = new StandardMaterial3D { AlbedoColor = new Color(0.33f, 0.24f, 0.15f), Roughness = 1f };
        // One mesh, its pieces' colours in the vertices: the D handle at the hand (the origin), the ash shaft
        // along -z, the steel blade at its end. Its blade's tip is `blade` m from the hand.
        float L = (float)S.blade;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var ash = new Color(0.62f, 0.47f, 0.3f);
        var steel = new Color(0.32f, 0.34f, 0.33f);
        Box(st, ash, new Vector3(0.14f, 0.025f, 0.025f), new Vector3(0, 0, 0.06f));
        Box(st, ash, new Vector3(0.025f, 0.025f, 0.08f), new Vector3(-0.06f, 0, 0.02f));
        Box(st, ash, new Vector3(0.025f, 0.025f, 0.08f), new Vector3(0.06f, 0, 0.02f));
        Box(st, ash, new Vector3(0.035f, 0.035f, L - 0.28f), new Vector3(0, 0, -(L - 0.28f) / 2));
        Box(st, steel, new Vector3(0.045f, 0.045f, 0.08f), new Vector3(0, 0, -(L - 0.28f)));
        Box(st, steel, new Vector3(0.23f, 0.012f, 0.28f), new Vector3(0, -0.01f, -(L - 0.14f)));
        st.GenerateNormals();
        _mesh = st.Commit();
        _soilMesh = new SphereMesh { Radius = 0.1f, Height = 0.09f, RadialSegments = 8, Rings = 4, Material = _earth };
    }

    static void Box(SurfaceTool st, Color col, Vector3 size, Vector3 at)
    {
        st.SetColor(col);
        var h = size / 2;
        Vector3[] c =
        {
            at + new Vector3(-h.X, -h.Y, -h.Z), at + new Vector3(h.X, -h.Y, -h.Z), at + new Vector3(h.X, h.Y, -h.Z), at + new Vector3(-h.X, h.Y, -h.Z),
            at + new Vector3(-h.X, -h.Y, h.Z), at + new Vector3(h.X, -h.Y, h.Z), at + new Vector3(h.X, h.Y, h.Z), at + new Vector3(-h.X, h.Y, h.Z),
        };
        int[][] faces = { new[] { 0, 3, 2, 1 }, new[] { 4, 5, 6, 7 }, new[] { 0, 1, 5, 4 }, new[] { 3, 7, 6, 2 }, new[] { 0, 4, 7, 3 }, new[] { 1, 2, 6, 5 } };
        foreach (var f in faces)
        {
            st.AddVertex(c[f[0]]); st.AddVertex(c[f[2]]); st.AddVertex(c[f[1]]);
            st.AddVertex(c[f[0]]); st.AddVertex(c[f[3]]); st.AddVertex(c[f[2]]);
        }
    }

    static Vector3 V(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);

    KitPiece Held(int hand = -1)
    {
        foreach (var k in _sim.kit.Values) if (k.kind == "shovel" && k.place == "held" && k.holder == _me && (hand < 0 || k.hand == hand)) return k;
        return null;
    }

    /// <summary>The shovel in my hand.</summary>
    public bool Busy => Held() != null;
    public void Feet(Func<Vector3> feet) => _feet = feet;

    /// <summary>
    /// Where a truck's shovel is clipped (world, its hand end): along her at her `kitStow.shovel`, rolled a quarter
    /// turn about its shaft so its blade lies flat against her side (the web's `stowAt`). Null for none.
    /// </summary>
    Transform3D? StowOf(string truck)
    {
        if (!_sim.trucks.TryGetValue(truck ?? "", out var t)) return null;
        var D = _designOf(truck);
        var st = Data.SpecOf(t).kitStow;
        if (D == null || st == null || !st.TryGetValue("shovel", out var s)) return null;
        float out_ = Math.Sign(s[0]) == 0 ? -1 : Math.Sign((float)s[0]);
        var basis = new Basis(Vector3.Back, out_ * Mathf.Pi / 2);
        var mid = V(s);
        // (Its middle at her place: the hand end half its length toward her tail.)
        return D.Value * new Transform3D(basis, mid + new Vector3(0, 0, (float)S.blade / 2));
    }

    /// <summary>Where a piece is taken by (world): the middle of its shaft.</summary>
    Vector3? WhereOf(KitPiece k)
    {
        if (k.place == "stowed") return StowOf(k.on) is Transform3D T ? T * new Vector3(0, 0, -(float)S.blade / 2) : null;
        if (k.place == "laid") return new Vector3((float)k.at[0], _ground((float)k.at[0], (float)k.at[1]) + 0.05f, (float)k.at[1]);
        return null;
    }

    string TruckBy(Vector3 p, float reach)
    {
        string best = null;
        foreach (var t in _sim.trucks.Values)
            if (StowOf(t.id) is Transform3D T && T.Origin.DistanceTo(p) < reach + 0.5f) { reach = T.Origin.DistanceTo(p) - 0.5f; best = t.id; }
        return best;
    }

    // ---- desktop ----

    /// <summary>Each frame on foot (desktop). `free`: nothing else in hand.</summary>
    public void UpdateDesk(Vector3 eye, Vector3 look, bool on, bool free)
    {
        _aimedPiece = null;
        _strokeAt = null;
        _line = "";
        bool InView(Vector3 p) => (p - eye).Length() < REACH && Mathf.RadToDeg(look.AngleTo(p - eye)) < CONE_DEG;
        var held = Held();
        if (held != null)
        {
            float reach = (float)(held.full ? S.throwReach : S.digReach);
            if (on)
                for (float d = 0.4f; d <= reach + 1.7f; d += 0.06f)
                {
                    var p = eye + look * d;
                    float g = _ground(p.X, p.Z);
                    if (p.Y > g) continue;
                    // (Within reach of where you stand: measured along the ground.)
                    if (new Vector2(p.X - eye.X, p.Z - eye.Z).Length() <= reach) _strokeAt = new Vector3(p.X, g, p.Z);
                    break;
                }
            bool byHer = TruckBy(eye, (float)Data.Config.kit.stowReach + 1.2f) != null;
            _line = _strokeAt != null ? (held.full ? "\nthe shovel: click to throw the spadeful here" : "\nthe shovel: click to dig here")
                : held.full ? "\nthe shovel (full): look at the ground where it is to go" : "\nthe shovel: look at the ground near you to dig";
            _line += $" · {Keys.Names("putDown")}: {(byHer ? "back on her" : "put it down")}";
            return;
        }
        if (!on || !free) return;
        float best = float.MaxValue;
        foreach (var k in _sim.kit.Values)
        {
            if (k.kind != "shovel" || k.place == "held" || WhereOf(k) is not Vector3 p || !InView(p)) continue;
            float ang = look.AngleTo(p - eye);
            if (ang < best) { best = ang; _aimedPiece = k.id; }
        }
        if (_aimedPiece != null) _line = _sim.kit[_aimedPiece].place == "stowed" ? "\nthe shovel: click to take it" : "\nthe shovel: click to take it up";
    }

    /// <summary>Desktop: the left click. True if it was the shovel's.</summary>
    public bool DeskClick()
    {
        var held = Held();
        if (held != null)
        {
            if (_strokeAt is Vector3 p) { _say("shovel", 1, held.id, new double[] { p.X, p.Z }); LastStroke = p; }
            return true;
        }
        if (_aimedPiece == null) return false;
        var f = _feet();
        _say("kitTake", 1, _aimedPiece, new double[] { f.X, f.Z });
        return true;
    }

    /// <summary>Desktop Q (a controller's B): back on her by her, else down at your feet. True if it was the shovel's.</summary>
    public bool DeskPutDown(Vector3 eye, Vector3 look)
    {
        var held = Held();
        if (held == null) return false;
        if (TruckBy(eye, (float)Data.Config.kit.stowReach + 1.2f) != null) _say("kitStow", held.hand, held.id, null);
        else { var f = _feet(); _say("kitLay", held.hand, held.id, new double[] { f.X, f.Z, MathF.Atan2(-look.X, -look.Z) }); }
        return true;
    }

    // ---- headset ----

    /// <summary>Each frame on foot in the headset (`bases`: the hands' turn). Returns the hands the shovel has.</summary>
    public bool[] UpdateXR(CabHands.Frame[] f, Basis[] bases)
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
                var axis = -bases[h].Z;
                var tip = f[h].Grip + axis * (float)S.blade;
                if (released)
                {
                    if (TruckBy(f[h].Grip, HAND_STOW) != null) _say("kitStow", h, held.id, null);
                    else _say("kitLay", h, held.id, new double[] { f[h].Grip.X, f[h].Grip.Z, MathF.Atan2(-axis.X, -axis.Z) });
                    continue;
                }
                if (!tp || !f[h].Tracked) continue;
                if (!held.full)
                {
                    // Blade to the ground: a spadeful out.
                    if (tip.Y - _ground(tip.X, tip.Z) < 0.3f) _say("shovel", h, held.id, new double[] { tip.X, tip.Z });
                }
                else
                {
                    // Thrown the way the shovel points: further the higher it points.
                    float flat = new Vector2(axis.X, axis.Z).Length();
                    float far = Math.Min((float)S.throwReach, Math.Max(0.2f, 1 + 3.5f * Math.Max(0, axis.Y + 0.25f)));
                    float n = flat > 0.05f ? 1 / flat : 0;
                    _say("shovel", h, held.id, new double[] { tip.X + axis.X * n * far, tip.Z + axis.Z * n * far });
                }
                continue;
            }
            if (!f[h].Tracked || !gp) continue;
            foreach (var k in _sim.kit.Values)
            {
                if (k.kind != "shovel" || k.place == "held" || WhereOf(k) is not Vector3 p || p.DistanceTo(f[h].Grip) > GRAB + (float)S.blade / 2) continue;
                var feet = _feet();
                _say("kitTake", h, k.id, new double[] { feet.X, feet.Z });
                mine[h] = true;
                break;
            }
        }
        return mine;
    }

    public string Line => _line;
    /// <summary>Where the desktop's last stroke was aimed (for the checks).</summary>
    public Vector3 LastStroke;

    // ---- drawing ----

    public void Draw(Transform3D eye, bool xr, Vector3[] grips, Basis[] bases)
    {
        foreach (var k in _sim.kit.Values)
        {
            if (k.kind != "shovel") continue;
            if (!_drawn.TryGetValue(k.id, out var d))
            {
                d = (new MeshInstance3D { Mesh = _mesh, MaterialOverride = _wood, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, TopLevel = true },
                     new MeshInstance3D { Mesh = _soilMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Position = new Vector3(0, 0.03f, -(float)S.blade + 0.14f) });
                d.tool.AddChild(d.soil);
                _parent.AddChild(d.tool);
                _drawn[k.id] = d;
            }
            d.tool.Visible = true;
            d.soil.Visible = k.full && k.place == "held";
            if (k.place == "stowed")
            {
                if (StowOf(k.on) is not Transform3D T) { d.tool.Visible = false; continue; }
                d.tool.GlobalTransform = T;
            }
            else if (k.place == "held")
            {
                if (k.holder != _me) { d.tool.Visible = false; continue; }
                if (xr) d.tool.GlobalTransform = new Transform3D(bases[k.hand], grips[k.hand]);
                else
                {
                    // Held before you at your right, its blade toward the ground ahead.
                    var flat = new Vector3(-eye.Basis.Z.X, 0, -eye.Basis.Z.Z).Normalized();
                    var at = eye.Origin + flat * 0.25f + new Vector3(-flat.Z, 0, flat.X) * 0.28f + Vector3.Down * 0.45f;
                    var axis = (flat + Vector3.Down * 0.9f).Normalized();
                    d.tool.GlobalTransform = new Transform3D(Basis.LookingAt(axis, Vector3.Up), at);
                }
            }
            else if (k.place == "laid")
            {
                var mid = new Vector3((float)k.at[0], _ground((float)k.at[0], (float)k.at[1]) + 0.03f, (float)k.at[1]);
                var b = new Basis(Vector3.Up, (float)k.yaw);
                d.tool.GlobalTransform = new Transform3D(b, mid + b * new Vector3(0, 0, (float)S.blade / 2));
            }
            else d.tool.Visible = false;
        }
    }

    /// <summary>Getting into her with the shovel in hand: it goes back on her.</summary>
    public void LetGo()
    {
        var held = Held();
        if (held != null) _say("kitStow", held.hand, held.id, null);
    }
}
