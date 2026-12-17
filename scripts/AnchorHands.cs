using Godot;
using System;
using System.Collections.Generic;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// THE RECOVERY KIT, step 4: the ground anchor (the web game's app/kitHands.ts, the anchor's part, and
/// view/kitView.ts `anchorMesh` / `anchorSpade`; the rules are sim/Planks.cs UseKitAnchors / StepAnchors).
/// A folding plough anchor for where there is no tree: laid on the ground it IS an anchor, `ground:&lt;id&gt;`,
/// which the winch's hook (scripts/HookHands.cs) and the strap (scripts/StrapHands.cs) take as a tree.
/// Pulled harder than it holds, it drags toward the pull and digs itself in as it goes, holding more.
/// No truck goes out with one: it is bought off the barn floor (the web game's shelves: in front of the
/// planks' rack), and once taken it rides on her load floor.
///
///   Desktop: look at the anchors on the barn floor, or one on her floor, or one lying, and click (E, a
///   controller's A) to take it. Carried, look at the ground within 4.5 m and click: laid there, its
///   shackle toward you. Q (B): back on her if you are by her, else down at your feet.
///   Headset: grip it to take it; let go by her load floor, back on her; anywhere else, laid on the ground
///   under your hand, its shackle toward you.
/// Not taken up while a hook or a strap is on it. Drawn: each anchor its frame and its spade, two draw calls.
/// </summary>
public sealed class AnchorHands
{
    readonly Simulation _sim;
    readonly string _me;
    readonly Func<string, Transform3D?> _designOf;
    readonly Func<float, float, float> _ground;
    readonly Action<string, double, string, double[]> _say;
    readonly Node _parent;
    readonly Dictionary<string, (MeshInstance3D frame, Node3D hinge)> _drawn = new();
    readonly bool[] _gripWas = new bool[2];
    readonly Material _yellow, _steel;
    readonly Mesh _frameMesh, _spadeMesh;

    const float REACH = 3.2f, CONE_DEG = 22, GRAB = 0.35f, HAND_STOW = 0.8f, LAY_REACH = 4.5f, L = 1.1f;
    /// <summary>The spade's angle from upright, just laid and fully set (rad): the web's ANCHOR_UNSET, ANCHOR_SET.</summary>
    const float UNSET = 1.4f, SET = 0.8f;

    string _aimedPiece;
    bool _aimedShelf;
    Vector3? _layAt;
    float _layYaw;
    string _line = "";
    bool _shelfDrawn;
    Func<Vector3> _feet = () => Vector3.Zero;

    public AnchorHands(Simulation sim, Node parent, string me, Func<string, Transform3D?> designOf, Func<float, float, float> ground, Action<string, double, string, double[]> say)
    {
        _sim = sim;
        _parent = parent;
        _me = me;
        _designOf = designOf;
        _ground = ground;
        _say = say;
        _yellow = new StandardMaterial3D { AlbedoColor = new Color(0.85f, 0.68f, 0.12f), Roughness = 0.6f };
        _steel = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.32f, 0.3f), Metallic = 0.6f, Roughness = 0.45f };
        // The frame: its boom (50 mm square, its clevis at the front, the origin on the ground under it) and
        // the skid across its tail, as one mesh; the spade a pointed plate hanging from the hinge at its tail.
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        AddBox(st, new Vector3(0.05f, 0.05f, L - 0.08f), new Vector3(0, 0.07f, (L - 0.08f) / 2 + 0.06f));
        AddBox(st, new Vector3(0.07f, 0.07f, 0.08f), new Vector3(0, 0.07f, L * 0.5f));
        AddBox(st, new Vector3(0.012f, 0.11f, 0.12f), new Vector3(-0.04f, 0.045f, L));
        AddBox(st, new Vector3(0.012f, 0.11f, 0.12f), new Vector3(0.04f, 0.045f, L));
        AddBox(st, new Vector3(0.46f, 0.012f, 0.06f), new Vector3(0, 0.006f, L + 0.05f));
        AddBox(st, new Vector3(0.06f, 0.06f, 0.07f), new Vector3(0, 0.07f, 0.03f));
        st.GenerateNormals();
        _frameMesh = st.Commit();
        st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        AddBox(st, new Vector3(0.36f, 0.4f, 0.012f), new Vector3(0, -0.2f, 0));
        AddBox(st, new Vector3(0.14f, 0.2f, 0.012f), new Vector3(0, -0.5f, 0));
        AddBox(st, new Vector3(0.03f, 0.5f, 0.025f), new Vector3(0, -0.27f, 0.017f));
        st.GenerateNormals();
        _spadeMesh = st.Commit();
    }

    /// <summary>A box's six faces into a SurfaceTool (outward winding).</summary>
    static void AddBox(SurfaceTool st, Vector3 size, Vector3 at)
    {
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
        foreach (var k in _sim.kit.Values) if (k.kind == "anchor" && k.place == "held" && k.holder == _me && (hand < 0 || k.hand == hand)) return k;
        return null;
    }

    /// <summary>An anchor in my hand.</summary>
    public bool Busy => Held() != null;
    public int Hand => Held()?.hand ?? -1;

    /// <summary>Where the player stands now (for putting it down at the feet).</summary>
    public void Feet(Func<Vector3> feet) => _feet = feet;

    /// <summary>Where the barn's anchors lie (world), or null where there is no barn.</summary>
    static Vector3? Shelf() => Barn.I?.AnchorSpot;

    /// <summary>
    /// Where a truck carries a ground anchor (design frame): on her load floor or stores deck toward the back
    /// (the web's `kitPlace` for an anchor), or null for a kind with neither.
    /// </summary>
    static Vector3? StowDesign(TruckState t)
    {
        var S = Data.SpecOf(t);
        var fl = S.loadFloor ?? S.stores;
        if (fl == null || fl.z == null || fl.z.Length < 2) return null;
        return new Vector3((float)(fl.x * 0.45), (float)fl.y, (float)((fl.z[0] + fl.z[1]) / 2 - 0.55));
    }

    Vector3? StowOf(string truck)
    {
        if (!_sim.trucks.TryGetValue(truck ?? "", out var t)) return null;
        var D = _designOf(truck);
        return D != null && StowDesign(t) is Vector3 s ? D.Value * s : null;
    }

    /// <summary>The truck beside `p` that carries kit (the anchor goes onto whichever is near: a bought one is no truck's yet).</summary>
    string TruckBy(Vector3 p, float reach)
    {
        string best = null;
        foreach (var t in _sim.trucks.Values)
            if (StowOf(t.id) is Vector3 s && s.DistanceTo(p) < reach) { reach = s.DistanceTo(p); best = t.id; }
        return best;
    }

    Vector3 LaidAt(KitPiece k) => new((float)k.at[0], _ground((float)k.at[0], (float)k.at[1]), (float)k.at[1]);

    /// <summary>Where a piece is taken by (world): on her floor, or where it lies (its middle).</summary>
    Vector3? WhereOf(KitPiece k)
    {
        if (k.place == "stowed") return StowOf(k.on);
        if (k.place == "laid")
        {
            float s = MathF.Sin((float)k.yaw), c = MathF.Cos((float)k.yaw);
            return LaidAt(k) + new Vector3(s, 0, c) * (L / 2) + Vector3.Up * 0.08f;
        }
        return null;
    }

    bool InUse(KitPiece k) => Planks.AnchorInUse(_sim.kit, _sim.trucks.Values, k.id);

    // ---- desktop ----

    /// <summary>Each frame on foot (desktop). `free`: nothing else in hand.</summary>
    public void UpdateDesk(Vector3 eye, Vector3 look, bool on, bool free)
    {
        _aimedPiece = null;
        _aimedShelf = false;
        _layAt = null;
        _line = "";
        bool InView(Vector3 p) => (p - eye).Length() < REACH && Mathf.RadToDeg(look.AngleTo(p - eye)) < CONE_DEG;
        float viewYaw = MathF.Atan2(-look.X, -look.Z);
        var held = Held();
        if (held != null)
        {
            if (on)
                for (float d = 0.4f; d <= LAY_REACH; d += 0.08f)
                {
                    var p = eye + look * d;
                    float g = _ground(p.X, p.Z);
                    if (p.Y <= g) { _layAt = new Vector3(p.X, g, p.Z); _layYaw = viewYaw + MathF.PI; break; }
                }
            bool byHer = TruckBy(eye, (float)Data.Config.kit.stowReach + 1.2f) != null;
            _line = _layAt != null ? "\nthe ground anchor: click to lay it here (the pull digs it in)" : "\nthe ground anchor: look at the ground where it is to lie and click";
            _line += $" · {Keys.Names("putDown")}: {(byHer ? "on her load floor" : "put it down at your feet")}";
            return;
        }
        if (!on || !free) return;
        float best = float.MaxValue;
        foreach (var k in _sim.kit.Values)
        {
            if (k.kind != "anchor" || k.place == "held" || WhereOf(k) is not Vector3 p || !InView(p)) continue;
            float ang = look.AngleTo(p - eye);
            if (ang < best) { best = ang; _aimedPiece = k.id; }
        }
        if (Shelf() is Vector3 sh && InView(sh) && look.AngleTo(sh - eye) < best) { _aimedPiece = null; _aimedShelf = true; }
        if (_aimedShelf) _line = "\nground anchors: click to take one";
        else if (_aimedPiece != null)
        {
            var k = _sim.kit[_aimedPiece];
            _line = k.place == "stowed" ? "\nthe ground anchor: click to take it"
                : InUse(k) ? $"\nthe ground anchor: holding {k.load / 1000:0.0} kN, set {k.sink * 100:0} % (take the hook or strap off it first)"
                : "\nthe ground anchor: click to take it up";
        }
    }

    /// <summary>Desktop: the left click. True if it was the anchor's.</summary>
    public bool DeskClick()
    {
        var held = Held();
        if (held != null)
        {
            if (_layAt is Vector3 p) _say("kitLay", held.hand, held.id, new double[] { p.X, p.Z, _layYaw });
            return true;
        }
        if (_aimedShelf) { _say("kitNew", 1, "anchor", null); return true; }
        if (_aimedPiece == null || InUse(_sim.kit[_aimedPiece])) return false;
        var f = _feet();
        _say("kitTake", 1, _aimedPiece, new double[] { f.X, f.Z });
        return true;
    }

    /// <summary>Desktop Q (a controller's B): onto her floor by her, else down at your feet. True if it was the anchor's.</summary>
    public bool DeskPutDown(Vector3 eye, Vector3 look)
    {
        var held = Held();
        if (held == null) return false;
        var truck = TruckBy(eye, (float)Data.Config.kit.stowReach + 1.2f);
        if (truck != null) _say("kitStow", held.hand, held.id, null);
        else { var f = _feet(); _say("kitLay", held.hand, held.id, new double[] { f.X, f.Z, MathF.Atan2(-look.X, -look.Z) + MathF.PI }); }
        return true;
    }

    // ---- headset ----

    /// <summary>Each frame on foot in the headset. Returns the hands the anchor has.</summary>
    public bool[] UpdateXR(CabHands.Frame[] f, Vector3 head)
    {
        var mine = new bool[2];
        for (int h = 0; h < 2; h++)
        {
            bool gp = f[h].GripDown && !_gripWas[h];
            bool released = _gripWas[h] && !f[h].GripDown;
            _gripWas[h] = f[h].GripDown;
            var held = Held(h);
            if (held != null)
            {
                mine[h] = true;
                if (!released) continue;
                var truck = TruckBy(f[h].Grip, HAND_STOW);
                if (truck != null) _say("kitStow", h, held.id, null);
                else
                {
                    var away = new Vector3(f[h].Grip.X - head.X, 0, f[h].Grip.Z - head.Z);
                    float yaw = away.LengthSquared() > 1e-4f ? MathF.Atan2(-away.X, -away.Z) + MathF.PI : 0;
                    _say("kitLay", h, held.id, new double[] { f[h].Grip.X, f[h].Grip.Z, yaw });
                }
                continue;
            }
            if (!f[h].Tracked || !gp) continue;
            if (Shelf() is Vector3 sh && sh.DistanceTo(f[h].Grip) < GRAB * 2) { _say("kitNew", h, "anchor", null); mine[h] = true; continue; }
            foreach (var k in _sim.kit.Values)
            {
                if (k.kind != "anchor" || k.place == "held" || InUse(k) || WhereOf(k) is not Vector3 p || p.DistanceTo(f[h].Grip) > GRAB) continue;
                var feet = _feet();
                _say("kitTake", h, k.id, new double[] { feet.X, feet.Z });
                mine[h] = true;
                break;
            }
        }
        return mine;
    }

    /// <summary>The readout's line (desktop).</summary>
    public string Line => _line;

    // ---- drawing ----

    /// <summary>Each frame: every anchor where it is (on her floor, in a hand, or lying with its spade by how set it is).</summary>
    public void Draw(Transform3D eye, bool xr, Vector3[] grips)
    {
        // The barn's pair on its floor (the shop's: as many as you take), drawn once.
        if (!_shelfDrawn && Barn.I?.AnchorFloor is Transform3D floor)
        {
            _shelfDrawn = true;
            for (int i = 0; i < 2; i++)
            {
                var m = new MeshInstance3D { Mesh = _frameMesh, MaterialOverride = _steel, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, TopLevel = true };
                var hinge = new Node3D { Position = new Vector3(0, 0.03f, L), Rotation = new Vector3(Mathf.Pi / 2, 0, 0) };
                hinge.AddChild(new MeshInstance3D { Mesh = _spadeMesh, MaterialOverride = _yellow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
                m.AddChild(hinge);
                _parent.AddChild(m);
                m.GlobalTransform = floor * new Transform3D(Basis.Identity, new Vector3(i * 0.42f - 0.21f, 0, 0));
            }
        }
        foreach (var k in _sim.kit.Values)
        {
            if (k.kind != "anchor") continue;
            if (!_drawn.TryGetValue(k.id, out var d))
            {
                var frame = new MeshInstance3D { Mesh = _frameMesh, MaterialOverride = _steel, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, TopLevel = true };
                var hinge = new Node3D { Position = new Vector3(0, 0.03f, L) };
                hinge.AddChild(new MeshInstance3D { Mesh = _spadeMesh, MaterialOverride = _yellow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
                frame.AddChild(hinge);
                _parent.AddChild(frame);
                _drawn[k.id] = d = (frame, hinge);
            }
            d.frame.Visible = true;
            d.hinge.Rotation = new Vector3(k.place == "laid" ? Mathf.Lerp(UNSET, SET, (float)k.sink) : Mathf.Pi / 2, 0, 0);
            if (k.place == "stowed")
            {
                var D = _designOf(k.on);
                if (D == null || !_sim.trucks.TryGetValue(k.on, out var t) || StowDesign(t) is not Vector3 s) { d.frame.Visible = false; continue; }
                // (Lying along her floor, its folded spade under the boom.)
                d.frame.GlobalTransform = new Transform3D(D.Value.Basis, D.Value * (s + new Vector3(0, 0.0f, -L / 2)));
            }
            else if (k.place == "held")
            {
                if (k.holder != _me) { d.frame.Visible = false; continue; }
                Vector3 at;
                var flat = new Vector3(-eye.Basis.Z.X, 0, -eye.Basis.Z.Z).Normalized();
                if (xr) at = grips[k.hand] - Vector3.Up * 0.07f - flat * (L / 2);
                else at = eye.Origin + flat * 0.1f + new Vector3(-flat.Z, 0, flat.X) * 0.35f + Vector3.Down * 0.9f;
                d.frame.GlobalTransform = new Transform3D(new Basis(Vector3.Up, MathF.Atan2(-flat.X, -flat.Z)), at);
            }
            else if (k.place == "laid")
            {
                // Its shackle toward the pull (yaw), the spade at its tail turned down as it sets; sunk by how set it is.
                var p = LaidAt(k) + Vector3.Down * (0.12f * (float)k.sink);
                d.frame.GlobalTransform = new Transform3D(new Basis(Vector3.Up, (float)k.yaw), p);
            }
            else d.frame.Visible = false;
        }
        // (Pieces gone from the world: their meshes freed.)
        if (_drawn.Count > 0)
        {
            List<string> gone = null;
            foreach (var id in _drawn.Keys) if (!_sim.kit.ContainsKey(id)) (gone ??= new()).Add(id);
            if (gone != null) foreach (var id in gone) { _drawn[id].frame.QueueFree(); _drawn.Remove(id); }
        }
    }

    /// <summary>Getting into her with an anchor in hand: it goes onto her floor.</summary>
    public void LetGo(string truck)
    {
        var held = Held();
        if (held != null) _say("kitStow", held.hand, held.id, null);
    }
}
