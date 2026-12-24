using Godot;
using System;
using System.Collections.Generic;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// The tools and supplies in the player's hands (the web game's app/toolkit.ts, the part the engine
/// bay needs; the rules are sim/Items.cs). The things lie on a mat on the ground beside her nose:
///   spanner (her bleed screw), penetrating oil (her stop lever), the diesel, water and engine oil
///   cans (her open fillers), the booster pack and the charged batteries (her open battery locker).
/// VR: a grip near a thing on the mat takes it; let go, it goes back to the mat (the booster and the
/// batteries go ON if let go at her open locker). A can pours tipped past `tools.pourTilt` with its
/// spout over its open filler; the spanner and the oil can work with the trigger at their place.
/// Desktop: the hot bar (2 3 5 to 9, the web game's keys; 1 empties the hand; the wheel or a controller's RB / LB in turn) takes a thing (again, or Q, puts it back); a click at its place uses it
/// (held down, a can pours). With a thing in hand its place on her is ringed.
/// Nothing here says what is wrong with her: the ring is where the thing works, for any truck.
/// </summary>
public sealed class Toolkit
{
    /// <summary>The things, in the desktop keys' order, with their names.</summary>
    public static readonly (string kind, string name)[] KINDS =
    {
        ("spanner", "spanner"), ("oilcan", "penetrating oil"), ("jerry", "diesel can"), ("water", "water can"),
        ("engineOil", "engine oil can"), ("booster", "booster pack"), ("batteries", "charged batteries"),
    };

    readonly Simulation _sim;
    /// <summary>The engine bay of the truck you are at (Rebind).</summary>
    EngineBay _bay;
    readonly Action<string, double, string> _say;
    readonly Dictionary<string, Node3D> _models = new();
    readonly Dictionary<string, Transform3D> _home = new();
    readonly MeshInstance3D _ring;
    readonly string _me;
    /// <summary>VR: what each hand has (item id or null); desktop: hand 1.</summary>
    readonly string[] _held = new string[2];
    readonly bool[] _gripWas = new bool[2], _trigWas = new bool[2];
    /// <summary>Desktop: the left button held down with a thing in hand.</summary>
    bool _deskDown, _deskClick;
    /// <summary>Litres poured by the can now, for the readout.</summary>
    public double Pouring;
    /// <summary>Her parts that come off (step 3): the spanner turns their bolts.</summary>
    public PartHands Parts;
    /// <summary>The bolt the spanner is on now, and how long it has been held on it (s; below 0 until let go after a turn).</summary>
    PartHands.Bolt? _bolt;
    double _boltHeld;
    /// <summary>A tool for bolts or screws in hand.</summary>
    public bool Bolting => _held[0] is "spanner" or "screwdriver" or "impact" || _held[1] is "spanner" or "screwdriver" or "impact";
    static ToolsConfig TL => Data.Config.tools;

    public Toolkit(Simulation sim, EngineBay bay, string me, Node parent, Vector3 matAt, float matYaw, Action<string, double, string> say, Dictionary<string, Transform3D> homes = null)
    {
        _sim = sim;
        _bay = bay;
        _me = me;
        _say = say;
        // (In the barn the things stand where the web game keeps them, on the bench: `homes`. Else on a mat.)
        if (homes == null)
        {
            var mat = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.55f, 0.01f, 1.85f) }, MaterialOverride = Lit(new Color(0.16f, 0.15f, 0.13f)) };
            mat.Transform = new Transform3D(new Basis(Vector3.Up, matYaw), matAt + new Vector3(0, 0.005f, 0));
            parent.AddChild(mat);
        }
        for (int i = 0; i < KINDS.Length; i++)
        {
            var kind = KINDS[i].kind;
            var m = Model(kind);
            parent.AddChild(m);
            _models[kind] = m;
            // Laid in a row down the mat.
            var along = new Basis(Vector3.Up, matYaw) * new Vector3(0, 0, -0.8f + i * 0.265f);
            _home[kind] = homes != null && homes.TryGetValue(kind, out var h) ? h : new Transform3D(new Basis(Vector3.Up, matYaw), matAt + along + new Vector3(0, 0.012f, 0));
            m.Transform = _home[kind];
        }
        _ring = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = 0.035f, OuterRadius = 0.045f, Rings = 16, RingSegments = 6 },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0x6f / 255f, 0xe0 / 255f, 0xc8 / 255f), NoDepthTest = true, RenderPriority = 10 },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
        };
        parent.AddChild(_ring);
    }

    static StandardMaterial3D Lit(Color c) => new() { AlbedoColor = c, Roughness = 0.8f };

    // (Each thing is ONE mesh, its pieces' colours in its vertices: one draw call a thing.)
    static void Add(SurfaceTool st, PrimitiveMesh m, Transform3D at, Color c)
    {
        var a = m.GetMeshArrays();
        var v = a[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var n = a[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var idx = a[(int)Mesh.ArrayType.Index].AsInt32Array();
        foreach (int i in idx)
        {
            st.SetColor(c);
            st.SetNormal((at.Basis * n[i]).Normalized());
            st.AddVertex(at * v[i]);
        }
    }

    static void Box(SurfaceTool st, Vector3 size, Vector3 at, Color c) => Add(st, new BoxMesh { Size = size }, new Transform3D(Basis.Identity, at), c);

    static void Cyl(SurfaceTool st, float r, float h, Vector3 at, Color c, Vector3? tilt = null) =>
        Add(st, new CylinderMesh { TopRadius = r, BottomRadius = r, Height = h, RadialSegments = 10, Rings = 1 }, new Transform3D(tilt is Vector3 e ? Basis.FromEuler(e) : Basis.Identity, at), c);

    /// <summary>Where each can's spout is, in its own frame (origin at its foot; held, at the hand).</summary>
    static Vector3 SpoutOf(string kind) => kind switch
    {
        "jerry" => new Vector3(0, 0.33f, -0.11f),
        "water" => new Vector3(0, 0.27f, -0.12f),
        "engineOil" => new Vector3(0, 0.25f, -0.06f),
        "oilcan" => new Vector3(0, 0.2f, -0.07f),
        _ => new Vector3(0, 0.05f, -0.12f),
    };

    /// <summary>The things drawn from a few plain shapes (their own models from the web game are to come).</summary>
    static Node3D Model(string kind)
    {
        var n = new SurfaceTool();
        n.Begin(Mesh.PrimitiveType.Triangles);
        switch (kind)
        {
            case "spanner":
                Box(n, new Vector3(0.022f, 0.008f, 0.22f), new Vector3(0, 0.004f, 0), new Color(0.62f, 0.63f, 0.62f));
                Box(n, new Vector3(0.05f, 0.008f, 0.03f), new Vector3(0, 0.004f, -0.12f), new Color(0.62f, 0.63f, 0.62f));
                break;
            case "oilcan":
                Cyl(n, 0.032f, 0.16f, new Vector3(0, 0.08f, 0), new Color(0.15f, 0.35f, 0.65f));
                Cyl(n, 0.006f, 0.08f, new Vector3(0, 0.18f, -0.035f), new Color(0.2f, 0.2f, 0.2f), new Vector3(-0.6f, 0, 0));
                break;
            case "jerry":
                Box(n, new Vector3(0.16f, 0.3f, 0.24f), new Vector3(0, 0.15f, 0), new Color(0.55f, 0.12f, 0.08f));
                Cyl(n, 0.02f, 0.06f, new Vector3(0, 0.31f, -0.09f), new Color(0.3f, 0.3f, 0.28f), new Vector3(-0.5f, 0, 0));
                break;
            case "water":
                Box(n, new Vector3(0.14f, 0.24f, 0.2f), new Vector3(0, 0.12f, 0), new Color(0.75f, 0.76f, 0.7f));
                Cyl(n, 0.017f, 0.06f, new Vector3(0, 0.25f, -0.1f), new Color(0.3f, 0.45f, 0.6f), new Vector3(-0.5f, 0, 0));
                break;
            case "engineOil":
                Box(n, new Vector3(0.1f, 0.22f, 0.07f), new Vector3(0, 0.11f, 0), new Color(0.85f, 0.65f, 0.12f));
                Cyl(n, 0.015f, 0.04f, new Vector3(0, 0.235f, -0.04f), new Color(0.15f, 0.15f, 0.15f), new Vector3(-0.4f, 0, 0));
                break;
            case "booster":
                Box(n, new Vector3(0.16f, 0.2f, 0.12f), new Vector3(0, 0.1f, 0), new Color(0.85f, 0.7f, 0.1f));
                Box(n, new Vector3(0.03f, 0.03f, 0.05f), new Vector3(-0.045f, 0.21f, -0.04f), new Color(0.75f, 0.1f, 0.08f));
                Box(n, new Vector3(0.03f, 0.03f, 0.05f), new Vector3(0.045f, 0.21f, -0.04f), new Color(0.08f, 0.08f, 0.08f));
                break;
            case "batteries":
                Box(n, new Vector3(0.18f, 0.2f, 0.12f), new Vector3(-0.05f, 0.1f, 0), new Color(0.1f, 0.1f, 0.1f));
                Box(n, new Vector3(0.18f, 0.2f, 0.12f), new Vector3(0.14f, 0.1f, 0), new Color(0.1f, 0.1f, 0.1f));
                break;
        }
        return new MeshInstance3D { Name = kind, Mesh = n.Commit(), MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.8f } };
    }

    /// <summary>At another truck: the things in your hands work on her now.</summary>
    public void Rebind(EngineBay bay, PartHands parts)
    {
        _bay = bay;
        Parts = parts;
        _bolt = null;
        _boltHeld = 0;
    }

    /// <summary>Where a thing lies on the mat (world).</summary>
    public Vector3 HomeOf(string kind) => _home[kind].Origin;

    public static string NameOf(string kind) => Array.Find(KINDS, k => k.kind == kind).name ?? kind;

    /// <summary>What is in a hand (VR 0 left / 1 right; desktop 1), or null.</summary>
    public string Held(int hand) => _held[hand];
    public bool Holding => _held[0] != null || _held[1] != null;

    /// <summary>Where a thing of this kind works on her now (world), and whether it can work there (the cap off, the locker open...).</summary>
    (Vector3? at, bool open) Target(string kind, TruckState t)
    {
        switch (kind)
        {
            case "spanner": return _bolt is PartHands.Bolt b ? (b.at, true) : (_bay.Place("bleedScrew"), t.bonnet[0]);
            case "oilcan": return (_bay.Find("stopLever")?.GrabPoint(), t.bonnet[0]);
            case "jerry": return (_bay.Place("filler"), t.parts.fuelCap);
            case "water": return (_bay.Place("radiatorCap"), t.parts.radCap && !t.gone.Contains("radiator"));
            case "engineOil": return (_bay.Place("oilFiller"), t.parts.oilCap);
            case "booster":
            case "batteries": return (_bay.Find("locker")?.GrabPoint(), t.parts.locker);
        }
        return (null, false);
    }

    static double Reach(string kind) => kind switch
    {
        "spanner" => Math.Max(TL.spanner.reach, 0.12),
        "oilcan" => TL.sprayReach,
        "booster" or "batteries" => TL.fitReach,
        _ => TL.pourReach,
    };

    double PourRate(string kind) => kind switch { "jerry" => TL.cans.pour.jerry, "water" => TL.cans.pour.water, "engineOil" => TL.cans.pour.engineOil, _ => 0 };

    void Take(string id, int hand)
    {
        _held[hand] = id;
        if (_held[1 - hand] == id) _held[1 - hand] = null;
        _say("itemTake", hand, id);
    }

    void LetGo(int hand, bool fit)
    {
        var id = _held[hand];
        if (id == null) return;
        _held[hand] = null;
        _say("itemDrop", fit ? 1 : 0, id);
    }

    /// <summary>Everything in the hands back (getting in, the hands wanted for something else).</summary>
    public void LetGoAll() { LetGo(0, false); LetGo(1, false); }

    /// <summary>
    /// VR, each frame on foot: the grips take and let go, the triggers work the spanner and the oil
    /// can, a tipped can pours. Returns, per hand, whether the toolkit has it (the engine bay's hands
    /// leave that hand alone).
    /// </summary>
    public bool[] UpdateXR(CabHands.Frame[] frames, Basis[] hands, TruckState t, double dt)
    {
        var mine = new bool[2];
        Pouring = 0;
        for (int h = 0; h < 2; h++)
        {
            var f = frames[h];
            bool gripPressed = f.GripDown && !_gripWas[h], gripLet = !f.GripDown && _gripWas[h];
            bool trigPressed = f.TriggerDown && !_trigWas[h];
            _gripWas[h] = f.GripDown;
            _trigWas[h] = f.TriggerDown;
            if (!f.Tracked) continue;
            var id = _held[h];
            if (id == null)
            {
                if (!gripPressed) continue;
                // A grip near a thing on the mat (its middle) takes it.
                string best = null;
                double bestD = Math.Max(TL.reach, 0.16);
                foreach (var (kind, _) in KINDS)
                {
                    if (!_sim.items.TryGetValue(kind, out var it) || it.place == "held") continue;
                    if (it.place == "fitted" && kind == "batteries") continue;
                    double d = (_models[kind].GlobalPosition + new Vector3(0, 0.08f, 0)).DistanceTo(f.Grip);
                    if (d < bestD) { bestD = d; best = kind; }
                }
                if (best != null) { Take(best, h); mine[h] = true; }
                continue;
            }
            mine[h] = true;
            var (at, open) = Target(id, t);
            if (gripLet)
            {
                // Let go: home, or on at her open locker.
                bool fit = (id == "booster" || id == "batteries") && at is Vector3 l && open && l.DistanceTo(f.Grip) < TL.fitReach;
                LetGo(h, fit);
                continue;
            }
            var hold = new Transform3D(hands[h], f.Grip);
            var spout = hold * SpoutOf(id);
            if (id == "spanner" && Parts != null)
            {
                // Its jaws on a bolt of a part on her: the trigger held turns it out (or back in).
                _bolt = Parts.BoltFor("spanner", spout, null);
                if (_bolt is PartHands.Bolt b) { WorkBolt(b, f.TriggerDown, dt); continue; }
                _boltHeld = 0;
                (at, open) = Target(id, t);
            }
            if (at is not Vector3 p || !open) continue;
            if (id == "spanner" && trigPressed && spout.DistanceTo(p) < Reach(id)) _say("bleed", t.systems.bleedOpen ? 0 : 1, null);
            else if (id == "oilcan" && trigPressed && spout.DistanceTo(p) < Reach(id)) _say("stopOil", 1, null);
            else if (PourRate(id) > 0)
            {
                // Tipped past pourTilt, with the spout over the filler (within pourReach, and above it).
                double tilt = Mathf.RadToDeg(hands[h].Y.AngleTo(Vector3.Up));
                var off = spout - p;
                if (tilt > TL.pourTilt && off.Y > -0.05f && new Vector2(off.X, off.Z).Length() < Reach(id) && off.Y < 0.4f) Pour(id, dt);
            }
        }
        return mine;
    }

    /// <summary>The spanner held on a bolt: after `parts.boltTime` s it has turned; let go and on again for the next.</summary>
    void WorkBolt(PartHands.Bolt b, bool down, double dt)
    {
        if (!down) { _boltHeld = 0; return; }
        if (_boltHeld < 0) return;
        _boltHeld += dt;
        if (_boltHeld >= Loose.BoltTime(_lastT)) { Parts.Turn(b); _boltHeld = -1; }
    }

    void Pour(string id, double dt)
    {
        if (!_sim.items.TryGetValue(id, out var it) || it.amount <= 0) return;
        double l = PourRate(id) * dt;
        Pouring = l / dt;
        _say("pour", l, id);
    }

    /// <summary>
    /// Desktop: the web game's hot bar. 1 empties your hands; 2 3 5 6 7 8 9 take the things on the
    /// mat in turn (again, or Q, puts it back). True if it was one of them.
    /// </summary>
    public bool DeskKey(InputEvent e)
    {
        if (Keys.Hit(e, "putDown") && _held[1] != null) { LetGo(1, false); return true; }
        if (Keys.Hit(e, "emptyHands")) { if (_held[1] != null) LetGo(1, false); return true; }
        int i = Keys.ToolSlot(e);
        if (i < 0 || i >= KINDS.Length) return false;
        TakeSlot(i);
        return true;
    }

    /// <summary>Desktop: put back what the hand holds (a controller's B). True if it held something.</summary>
    public bool PutBack()
    {
        if (_held[1] == null) return false;
        LetGo(1, false);
        return true;
    }

    void TakeSlot(int i)
    {
        var kind = KINDS[i].kind;
        if (_held[1] == kind) LetGo(1, false);
        else if (_sim.items.TryGetValue(kind, out var it) && !(kind == "batteries" && it.place == "fitted")) Take(kind, 1);
    }

    /// <summary>Desktop: the mouse wheel or a controller's RB / LB: the next or last thing from the mat, with empty hands between the last and the first.</summary>
    public void Step(int dir)
    {
        var free = new List<int>();
        for (int k = 0; k < KINDS.Length; k++)
            if (_held[1] == KINDS[k].kind || (_sim.items.TryGetValue(KINDS[k].kind, out var it) && !(KINDS[k].kind == "batteries" && it.place == "fitted"))) free.Add(k);
        int at = _held[1] == null ? -1 : free.FindIndex(k => KINDS[k].kind == _held[1]);
        int n = free.Count + 1;
        int next = ((at + 1 + dir) % n + n) % n - 1;
        if (next < 0) { if (_held[1] != null) LetGo(1, false); }
        else { if (_held[1] != null) LetGo(1, false); TakeSlot(free[next]); }
    }

    /// <summary>Desktop: the left button with a thing in hand. True if the toolkit took it.</summary>
    public bool DeskButton(bool down)
    {
        if (_held[1] == null) { _deskDown = false; return false; }
        if (down && !_deskDown) _deskClick = true;
        _deskDown = down;
        return true;
    }

    /// <summary>The place under the look, if the thing in hand works there and it is within an arm and a half.</summary>
    bool Aimed(Vector3 eye, Vector3 dir, Vector3 p, string kind)
    {
        var to = p - eye;
        float along = to.Dot(dir);
        if (along < 0.2f || along > 2.2f) return false;
        return (eye + dir * along).DistanceTo(p) < Math.Max(0.1, Reach(kind) * 0.6);
    }

    /// <summary>Desktop, each frame on foot: the held thing before the eyes, and used where you look.</summary>
    public void UpdateDesk(Vector3 eye, Basis look, TruckState t, double dt)
    {
        Pouring = 0;
        var id = _held[1];
        bool click = _deskClick;
        _deskClick = false;
        if (id == null) { _bolt = null; return; }
        var dir = -look.Z;
        _bolt = id == "spanner" ? Parts?.BoltFor("spanner", eye, dir) : null;
        if (_bolt is PartHands.Bolt b) { WorkBolt(b, _deskDown, dt); return; }
        _boltHeld = 0;
        var (at, open) = Target(id, t);
        bool aimed = at is Vector3 p && Aimed(eye, dir, p, id);
        if (aimed && open && click)
        {
            if (id == "spanner") _say("bleed", t.systems.bleedOpen ? 0 : 1, null);
            else if (id == "oilcan") _say("stopOil", 1, null);
            else if (id == "booster" || id == "batteries") LetGo(1, true);
        }
        if (aimed && open && _deskDown && PourRate(id) > 0) Pour(id, dt);
        _tipped = Pouring > 0;
    }

    bool _tipped;

    /// <summary>Each frame: every thing where it is (mat, hand, on her), and the ring at the held thing's place.</summary>
    TruckState _lastT;

    public void Draw(TruckState t, Camera3D eye, bool xr, Basis[] hands, Vector3[] grips)
    {
        _lastT = t;
        if (_held[0] != "spanner" && _held[1] != "spanner") _bolt = null;
        foreach (var (kind, _) in KINDS)
        {
            var m = _models[kind];
            _sim.items.TryGetValue(kind, out var it);
            int hand = _held[0] == kind ? 0 : _held[1] == kind ? 1 : -1;
            m.Visible = true;
            if (hand >= 0 && xr) m.GlobalTransform = new Transform3D(hands[hand], grips[hand]) * new Transform3D(Basis.Identity, new Vector3(0, -0.05f, 0.03f));
            else if (hand >= 0)
            {
                // Desktop: low and to the right before the eyes, tipped while it pours.
                var b = eye.GlobalBasis;
                var hold = new Transform3D(b, eye.GlobalPosition + b * new Vector3(0.3f, -0.36f, -0.6f));
                if (_tipped) hold.Basis *= new Basis(Vector3.Right, -1.2f);
                m.GlobalTransform = hold;
            }
            else if (it?.place == "fitted" && kind == "booster" && (it.on ?? t.id) == t.id && Target(kind, t).at is Vector3 l) m.GlobalTransform = new Transform3D(_bay.Body.GlobalBasis, l + new Vector3(0, -0.1f, 0));
            else if (it?.place == "fitted") m.Visible = false;
            else m.GlobalTransform = _home[kind];
        }
        var held = _held[1] ?? _held[0];
        var (at, open) = held != null ? Target(held, t) : (null, false);
        _ring.Visible = at != null;
        if (at is Vector3 p)
        {
            float d = Math.Max(0.5f, eye.GlobalPosition.DistanceTo(p));
            var face = (eye.GlobalPosition - p).Normalized();
            var up = Math.Abs(face.Dot(Vector3.Up)) > 0.95f ? Vector3.Forward : Vector3.Up;
            var basis = Basis.LookingAt(face, up) * new Basis(Vector3.Right, Mathf.Pi / 2);
            float pulse = 1 + 0.25f * Mathf.Sin((float)(Time.GetTicksMsec() / 1000.0) * Mathf.Tau / 0.8f);
            _ring.GlobalTransform = new Transform3D(basis.Scaled(Vector3.One * d / 1.5f * pulse), p);
            ((StandardMaterial3D)_ring.MaterialOverride).AlbedoColor = new Color(0x6f / 255f, 0xe0 / 255f, 0xc8 / 255f, open ? 1f : 0.4f);
            ((StandardMaterial3D)_ring.MaterialOverride).Transparency = open ? BaseMaterial3D.TransparencyEnum.Disabled : BaseMaterial3D.TransparencyEnum.Alpha;
        }
    }

    /// <summary>The readout's line: what is in hand, how full, and what to do with it.</summary>
    public string Line(bool xr)
    {
        var id = _held[1] ?? _held[0];
        if (id == null) return xr ? "" : Pad.I?.InUse == true ? "\nRB / LB: take a thing from the mat (spanner, oil, diesel, water, engine oil, booster, batteries)" : "\n2 spanner · 3 penetrating oil · 5 diesel · 6 water · 7 engine oil · 8 booster · 9 batteries · wheel: in turn";
        _sim.items.TryGetValue(id, out var it);
        string amount = it != null && Items.FullOf(id) > 0 ? $" ({it.amount:0.0} L)" : "";
        if (id == "spanner" && _bolt is PartHands.Bolt b && Parts != null)
            return $"\n {(xr ? "hold the trigger" : Pad.I?.InUse == true ? "hold A" : "hold the click")} on the ringed bolt: {(b.@out ? "put it in" : "undo it")}{(_boltHeld > 0 ? $" ({_boltHeld / Loose.BoltTime(_lastT) * 100:0} %)" : "")}";
        string what = id switch
        {
            "spanner" => "on the ringed bleed screw, or a bolt: open or shut it, undo or do up",
            "oilcan" => "on the ringed stop lever: wet it",
            "booster" or "batteries" => "at the ringed battery locker, open: put it on",
            _ => Pouring > 0 ? $"pouring {Pouring:0.0} L/s" : "over the ringed filler, cap off: pour",
        };
        if (Pouring > 0) return $"\n{NameOf(id)}{amount}: {what}";
        return xr ? $"\n{NameOf(id)}{amount}: {what} · let go: back to the mat"
            : $"\n{NameOf(id)}{amount}: {(Pad.I?.InUse == true ? (Items.FullOf(id) > 0 ? "hold A" : "A") : Items.FullOf(id) > 0 ? "hold the click" : "click")} {what} · {(Pad.I?.InUse == true ? "B" : "Q or its key")}: put back";
    }
}
