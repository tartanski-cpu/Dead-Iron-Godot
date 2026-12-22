using Godot;
using System;
using System.Collections.Generic;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// THE RECOVERY KIT: the kinetic rope between two trucks (the web game's app/kitHands.ts, the rope's
/// part; the rules are sim/Rope.cs HookRope / Step and sim/Planks.cs Take / Lay / Stow). Her rope rides
/// coiled on her (her kind's `kitStow.rope`). Taken, it is carried; its first end goes on a tow hook (of
/// any truck), its second on a tow hook of another truck within the rope's length, and it is rigged:
/// a spring that only pulls, so a run-up with the rope slack snatches the stuck truck out.
///
///   Desktop: look at her coiled rope and click (E, a controller's A) to take it. Carried, look at a
///   tow hook within reach (the yellow ring) and click: an end goes on it. Click at the ground: put down
///   there (off any hook). Q (B): back on her if you are by her, else down at your feet. Look at a
///   rigged rope's end and click: that end comes off into your hand, the other stays on.
///   Headset: grip her coil (or an end, or a rope lying) to take it; carried while the grip is held.
///   The trigger by a tow hook puts an end on it; let go by her coil's place, back on her; anywhere
///   else, on the ground (off its hook).
/// Drawn: each rope a coil, or a line from its hook (sagging while slack, straight when it pulls): one
/// draw call a rope.
/// </summary>
public sealed class RopeHands
{
    readonly Simulation _sim;
    readonly string _me;
    readonly Func<string, Transform3D?> _designOf;
    readonly Func<float, float, float> _ground;
    readonly Action<string, double, string, double[]> _say;
    readonly Node _parent;
    readonly MeshInstance3D _ring;
    readonly Dictionary<string, MeshInstance3D> _drawn = new();
    readonly bool[] _gripWas = new bool[2], _trigWas = new bool[2];
    readonly Material _ropeMat;
    readonly Mesh _coil;
    readonly List<Vector3> _pts = new();

    const float REACH = 3.2f, CONE_DEG = 22, GRAB = 0.3f, HAND_STOW = 0.6f, THICK = 0.017f;

    /// <summary>Desktop: what a click would do now: a tow hook to put an end on, a rope (and which end) to take, the ground seen.</summary>
    string _aimedHook, _aimedPiece;
    int _aimedEnd;
    bool _groundSeen;
    string _line = "";

    public RopeHands(Simulation sim, Node parent, string me, Func<string, Transform3D?> designOf, Func<float, float, float> ground, Action<string, double, string, double[]> say)
    {
        _sim = sim;
        _parent = parent;
        _me = me;
        _designOf = designOf;
        _ground = ground;
        _say = say;
        _ropeMat = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.3f, 0.75f), Roughness = 0.8f };
        _coil = new TorusMesh { InnerRadius = 0.12f, OuterRadius = 0.24f, Rings = 16, RingSegments = 6, Material = _ropeMat };
        _ring = new MeshInstance3D
        {
            Name = "RopeRing",
            Mesh = new TorusMesh { InnerRadius = 0.13f, OuterRadius = 0.17f, Rings = 16, RingSegments = 6 },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1f, 0.85f, 0.2f), NoDepthTest = true },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        parent.AddChild(_ring);
    }

    static Vector3 V(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);
    static RopeConfig R => Data.Config.kit.rope;

    KitPiece Held(int hand = -1)
    {
        foreach (var k in _sim.kit.Values) if (k.kind == "rope" && k.place == "held" && k.holder == _me && (hand < 0 || k.hand == hand)) return k;
        return null;
    }

    /// <summary>A rope in my hand.</summary>
    public bool Busy => Held() != null;
    public int Hand => Held()?.hand ?? -1;

    /// <summary>Where a truck carries her rope (world), or null.</summary>
    Vector3? StowOf(string truck)
    {
        if (!_sim.trucks.TryGetValue(truck ?? "", out var t)) return null;
        var D = _designOf(truck);
        var st = Data.SpecOf(t).kitStow;
        if (D == null || st == null || !st.TryGetValue("rope", out var s)) return null;
        return D.Value * V(s);
    }

    /// <summary>A tow hook's place now (world), or null.</summary>
    Vector3? HookAt(string @ref) => Vehicle.TowPointWorld(_sim.trucks, @ref) is Vehicle.Tow w ? V(w.at) : null;

    /// <summary>Where a piece is taken by (world), for each of its ends: its coil on her or where it lies (one), or its ends on their hooks.</summary>
    IEnumerable<(Vector3 at, int end)> WhereOf(KitPiece k)
    {
        if (k.place == "stowed") { if (StowOf(k.on) is Vector3 s) yield return (s, 0); }
        else if (k.place == "laid") yield return (new Vector3((float)k.at[0], _ground((float)k.at[0], (float)k.at[1]) + 0.05f, (float)k.at[1]), 0);
        else if (k.place == "rigged")
            for (int e = 0; e < 2; e++) if (HookAt(k.ends[e]) is Vector3 h) yield return (h, e);
    }

    /// <summary>Every tow hook a held rope's end could go on now (all trucks'; for the second end, another truck's within the rope's length).</summary>
    IEnumerable<(string id, Vector3 at)> Hooks(KitPiece held)
    {
        Vector3? first = held.ends[0] != null ? HookAt(held.ends[0]) : null;
        string firstTruck = held.ends[0]?.Split('/')[0];
        foreach (var t in _sim.trucks.Values)
        {
            if (t.id == firstTruck) continue;
            var pts = Data.SpecOf(t).towPoints;
            if (pts == null) continue;
            foreach (var name in pts.Keys)
            {
                string id = $"{t.id}/{name}";
                if (HookAt(id) is not Vector3 at) continue;
                if (first is Vector3 f && f.DistanceTo(at) > R.length + 0.3f) continue;
                yield return (id, at);
            }
        }
    }

    void ShowRing(Vector3? at)
    {
        _ring.Visible = at != null;
        if (at is Vector3 p) _ring.GlobalPosition = p;
    }

    // ---- desktop ----

    /// <summary>Each frame on foot (desktop). `free`: nothing else in hand.</summary>
    public void UpdateDesk(Vector3 eye, Vector3 look, bool on, bool free)
    {
        _aimedHook = _aimedPiece = null;
        _groundSeen = false;
        _line = "";
        bool InView(Vector3 p) => (p - eye).Length() < REACH && Mathf.RadToDeg(look.AngleTo(p - eye)) < CONE_DEG;
        var held = Held();
        if (held != null)
        {
            Vector3? ring = null;
            if (on)
            {
                float off = float.MaxValue;
                foreach (var (id, p) in Hooks(held))
                {
                    if (!InView(p)) continue;
                    float ang = look.AngleTo(p - eye);
                    if (ang < off) { off = ang; _aimedHook = id; ring = p; }
                }
                if (_aimedHook == null)
                    for (float d = 0.4f; d <= 4; d += 0.08f)
                    {
                        var p = eye + look * d;
                        if (p.Y <= _ground(p.X, p.Z)) { _groundSeen = true; break; }
                    }
            }
            ShowRing(ring);
            bool byHer = StowOf(held.on) is Vector3 s && s.DistanceTo(eye) < (float)Data.Config.kit.stowReach + 1.2f;
            string end = held.ends[0] == null ? "an end" : "its other end";
            _line = _aimedHook != null ? $"\nthe rope: click to put {end} on this tow hook"
                : _groundSeen ? "\nthe rope: click to put it down here" : held.ends[0] == null ? "\nthe rope: look at a tow hook and click" : "\nthe rope: one end is on; carry it to another truck's tow hook";
            _line += $" · {Keys.Names("putDown")}: {(byHer && held.ends[0] == null ? "back on her" : "put it down")}";
            return;
        }
        _ring.Visible = false;
        if (!on || !free) return;
        float best = float.MaxValue;
        foreach (var k in _sim.kit.Values)
        {
            if (k.kind != "rope" || k.place == "held") continue;
            foreach (var (p, e) in WhereOf(k))
            {
                if (!InView(p)) continue;
                float ang = look.AngleTo(p - eye);
                if (ang < best) { best = ang; _aimedPiece = k.id; _aimedEnd = e; }
            }
        }
        if (_aimedPiece != null)
        {
            var k = _sim.kit[_aimedPiece];
            _line = k.place == "rigged" ? "\nthe rope: click to take this end off its hook"
                : k.place == "stowed" ? "\nthe kinetic rope: click to take it" : "\nthe rope: click to take it up";
        }
    }

    /// <summary>Desktop: the left click. True if it was the rope's.</summary>
    public bool DeskClick()
    {
        var held = Held();
        if (held != null)
        {
            if (_aimedHook != null) _say("ropeEnd", 1, $"{held.id}|{_aimedHook}", null);
            else if (_groundSeen) PutDown(held);
            return true;
        }
        if (_aimedPiece == null) return false;
        Take(_aimedPiece, 1, _aimedEnd);
        return true;
    }

    void Take(string id, int hand, int end)
    {
        var feet = _feet();
        // (args[2] = 1: by its second end, the first stays on; else by its first, the second stays on: sim/Planks.cs Take.)
        _say("kitTake", hand, id, new double[] { feet.X, feet.Z, end == 1 ? 1 : 0 });
    }

    void PutDown(KitPiece held)
    {
        var p = _feet();
        _say("kitLay", held.hand, held.id, new double[] { p.X, p.Z, 0 });
    }

    Func<Vector3> _feet = () => Vector3.Zero;
    /// <summary>Where the player stands now (for putting a thing down at the feet).</summary>
    public void Feet(Func<Vector3> feet) => _feet = feet;

    /// <summary>Desktop Q (a controller's B): back on her by her (with no end on a hook), else down at your feet. True if it was the rope's.</summary>
    public bool DeskPutDown(Vector3 eye)
    {
        var held = Held();
        if (held == null) return false;
        if (held.ends[0] == null && StowOf(held.on) is Vector3 s && s.DistanceTo(eye) < (float)Data.Config.kit.stowReach + 1.2f) _say("kitStow", 1, held.id, null);
        else PutDown(held);
        _ring.Visible = false;
        return true;
    }

    // ---- headset ----

    /// <summary>Each frame on foot in the headset. Returns the hands the rope has.</summary>
    public bool[] UpdateXR(CabHands.Frame[] f)
    {
        var mine = new bool[2];
        Vector3? showAt = null;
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
                // The trigger by a tow hook: an end on it.
                string near = null;
                float bd = (float)R.hookReach;
                foreach (var (id, p) in Hooks(held))
                {
                    float d = p.DistanceTo(f[h].Grip);
                    if (d < bd) { bd = d; near = id; showAt = p; }
                }
                if (tp && near != null) { _say("ropeEnd", h, $"{held.id}|{near}", null); continue; }
                if (released)
                {
                    if (held.ends[0] == null && StowOf(held.on) is Vector3 s && s.DistanceTo(f[h].Grip) < HAND_STOW) _say("kitStow", h, held.id, null);
                    else _say("kitLay", h, held.id, new double[] { f[h].Grip.X, f[h].Grip.Z, 0 });
                }
                continue;
            }
            if (!f[h].Tracked || !gp) continue;
            bool took = false;
            foreach (var k in _sim.kit.Values)
            {
                if (k.kind != "rope" || k.place == "held") continue;
                foreach (var (p, e) in WhereOf(k))
                {
                    if (p.DistanceTo(f[h].Grip) > GRAB) continue;
                    Take(k.id, h, e);
                    mine[h] = took = true;
                    break;
                }
                if (took) break;
            }
        }
        ShowRing(showAt);
        return mine;
    }

    /// <summary>The readout's line (desktop).</summary>
    public string Line => _line;

    /// <summary>Getting into her with the rope in hand: back on her if no end is on a hook, else let go where you stand.</summary>
    public void LetGo()
    {
        var held = Held();
        if (held != null)
        {
            if (held.ends[0] == null) _say("kitStow", held.hand, held.id, null);
            else PutDown(held);
        }
        _ring.Visible = false;
    }

    // ---- drawing ----

    /// <summary>Each frame: every rope drawn where it is (coiled on her, in a hand or lying; or a line from its hook).</summary>
    public void Draw(Transform3D eye, bool xr, Vector3[] grips)
    {
        foreach (var k in _sim.kit.Values)
        {
            if (k.kind != "rope") continue;
            if (!_drawn.TryGetValue(k.id, out var m))
            {
                m = new MeshInstance3D { Mesh = _coil, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, TopLevel = true, Name = k.id };
                _parent.AddChild(m);
                _drawn[k.id] = m;
            }
            m.Visible = true;
            Vector3? hand = null;
            if (k.place == "held")
            {
                if (k.holder != _me) { m.Visible = false; continue; }
                if (xr) hand = grips[k.hand];
                else
                {
                    var flat = new Vector3(-eye.Basis.Z.X, 0, -eye.Basis.Z.Z).Normalized();
                    hand = eye.Origin + flat * 0.6f + new Vector3(-flat.Z, 0, flat.X) * 0.3f + Vector3.Down * 0.6f;
                }
            }
            Vector3? a = k.ends[0] != null ? HookAt(k.ends[0]) : null;
            Vector3? b = k.place == "rigged" && k.ends[1] != null ? HookAt(k.ends[1]) : null;
            if (a is Vector3 a0 && (b ?? hand) is Vector3 b0)
            {
                // A line from its hook to the other hook (or your hand): it sags while it is slack, straight once it pulls.
                m.Mesh = Tube(a0, b0, b != null ? (float)R.length : Math.Max(a0.DistanceTo(b0), (float)R.length * 0.5f));
                m.GlobalTransform = Transform3D.Identity;
                continue;
            }
            m.Mesh = _coil;
            if (k.place == "stowed")
            {
                var D = _designOf(k.on);
                if (D == null || StowOf(k.on) is not Vector3 s) { m.Visible = false; continue; }
                m.GlobalTransform = new Transform3D(D.Value.Basis * new Basis(Vector3.Forward, Mathf.Pi / 2), s);
            }
            else if (hand is Vector3 hp) m.GlobalTransform = new Transform3D(new Basis(Vector3.Right, Mathf.Pi / 2), hp);
            else if (k.place == "laid") m.GlobalTransform = new Transform3D(Basis.Identity, new Vector3((float)k.at[0], _ground((float)k.at[0], (float)k.at[1]) + 0.04f, (float)k.at[1]));
            else m.Visible = false;
        }
    }

    /// <summary>
    /// The rope between two points as a thin tube: hanging in a curve whose length is the rope's (a parabola deep
    /// enough for that length), kept above the ground; straight once the two are as far apart as it is long.
    /// </summary>
    ArrayMesh Tube(Vector3 a, Vector3 b, float length)
    {
        const int N = 16, SIDES = 5;
        float d = a.DistanceTo(b);
        // A shallow parabola's length is about d + 8 s^2 / (3 d): its sag for the rope's length.
        float sag = d < 1e-3f || length <= d ? 0 : Mathf.Sqrt(3 * d * (length - d) / 8);
        _pts.Clear();
        for (int i = 0; i <= N; i++)
        {
            float u = (float)i / N;
            var p = a.Lerp(b, u) + Vector3.Down * (4 * sag * u * (1 - u));
            float g = _ground(p.X, p.Z) + THICK;
            if (p.Y < g) p.Y = g;
            _pts.Add(p);
        }
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetMaterial(_ropeMat);
        for (int i = 0; i < N; i++)
        {
            var p0 = _pts[i];
            var p1 = _pts[i + 1];
            var dir = (p1 - p0).Normalized();
            if (!dir.IsFinite() || dir.LengthSquared() < 0.5f) continue;
            var side = Math.Abs(dir.Y) > 0.9f ? Vector3.Right : dir.Cross(Vector3.Up).Normalized();
            var up = side.Cross(dir);
            for (int s = 0; s < SIDES; s++)
            {
                float t0 = Mathf.Tau * s / SIDES, t1 = Mathf.Tau * (s + 1) / SIDES;
                var n0 = side * Mathf.Cos(t0) + up * Mathf.Sin(t0);
                var n1 = side * Mathf.Cos(t1) + up * Mathf.Sin(t1);
                st.SetNormal(n0); st.AddVertex(p0 + n0 * THICK);
                st.SetNormal(n1); st.AddVertex(p0 + n1 * THICK);
                st.SetNormal(n1); st.AddVertex(p1 + n1 * THICK);
                st.SetNormal(n0); st.AddVertex(p0 + n0 * THICK);
                st.SetNormal(n1); st.AddVertex(p1 + n1 * THICK);
                st.SetNormal(n0); st.AddVertex(p1 + n0 * THICK);
            }
        }
        return st.Commit();
    }
}
