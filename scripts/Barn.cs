using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace DeadIron;

/// <summary>
/// THE BARN AND WORKSHOP (docs/BARN.md, stage B1): the web game's home base on every map, exported
/// whole from it (tools/export/barn.cjs: data/barn/barn.glb and barn.json, in the barn's own frame:
/// x across, +z to the back wall, the open front at -depth / 2, floor at y 0).
///
/// Drawn as the web game draws it: the building, its racks and their stock, the signs, the bench,
/// washer, board, radio, maps, photo wall, work stands, the battens and the overhead crane. All that
/// stands still is merged by material (scripts/TruckMerge.cs) into one mesh of a few surfaces; what
/// moves (the crane's bridge, trolley and hook; the lit tubes; the switch's rocker) stays apart.
///
/// Solid: its back and side walls are posts for the trucks (the web game's barnWalls, sim/terrain.ts)
/// and a wall for your feet (`KeepOut`); its front is open.
///
/// The lights (the web game's change set 386): one switch on the left wall by the open front, worked
/// on desktop with E or the left click looking at it, in VR with a trigger pulled with the hand on it.
/// Their light is four of Godot's omni lights under the roof, no shadows, and hidden while off (no cost
/// then). The web game lays its light into every shader to stay within one extra light; on Godot's
/// Mobile renderer a light is only worked out for what is within its range, so four short ones are
/// cheap. Numbers: data/stage1.json barn* keys.
/// </summary>
public partial class Barn : Node3D
{
    public const string Dir = "res://data/barn";
    public static bool Exported => Godot.FileAccess.FileExists($"{Dir}/barn.glb");

    /// <summary>The barn of the loaded place, or null (the trial ground has none).</summary>
    public static Barn I { get; private set; }

    JsonElement _plan;
    Place _place;
    float _hw, _hd;
    Transform3D _toWorld, _toBarn;
    readonly List<OmniLight3D> _lamps = new();
    MeshInstance3D _tubes, _rocker;
    StandardMaterial3D _tubeMat;
    Transform3D _rockerRest;
    Vector3 _switchAt, _rockerPin;
    bool _on;
    Player _p;
    float _reach, _grab;
    readonly bool[] _trigWas = new bool[2];

    /// <summary>The inspection pit, or null.</summary>
    public Sim.Pit Pit { get; private set; }

    /// <summary>The pit's mouth cut out of the ground's drawing and the soil patch's: you look down into it.</summary>
    public void CutGround(Terrain t, DeformPatch patch)
    {
        if (Pit == null) return;
        var at = new Vector4((float)Pit.bx, (float)Pit.bz, Mathf.Cos((float)Pit.yaw), Mathf.Sin((float)Pit.yaw));
        var rect = new Vector4((float)(Pit.x - Pit.half), (float)Pit.from, (float)(Pit.x + Pit.half), (float)Pit.to);
        t.SetPit(at, rect);
        patch?.SetPit(at, rect);
    }

    /// <summary>Your feet's ground (the pit's floor or steps where you stand over it), and you kept between its walls once down in it.</summary>
    public Vector3 Feet(Vector3 from, Vector3 p, float feetNow)
    {
        if (Pit == null) return p;
        double x = p.X, z = p.Z;
        if (Pit.In(from.X, from.Z, feetNow)) Pit.KeepIn(ref x, ref z);
        return new Vector3((float)x, p.Y, (float)z);
    }

    /// <summary>Whether the barn's lights are on.</summary>
    public bool LightsOn => _on;
    public void SetLights(bool on) => Switch(on);

    /// <summary>The barn's pose from the place's data (its middle on the survey's ground there, turned by its yaw), or false where it has none.</summary>
    public static bool PoseOf(Place p, out Transform3D t)
    {
        t = Transform3D.Identity;
        if (p == null || !p.Meta.TryGetProperty("barn", out var bn) || bn.ValueKind != JsonValueKind.Object) return false;
        float x = (float)bn.GetProperty("x").GetDouble() - p.Ox, z = (float)bn.GetProperty("z").GetDouble() - p.Oz;
        t = new Transform3D(new Basis(Vector3.Up, (float)bn.GetProperty("yaw").GetDouble()), new Vector3(x, p.HeightAt(x, z), z));
        return true;
    }

    public static JsonElement Plan() => JsonDocument.Parse(Godot.FileAccess.GetFileAsString($"{Dir}/barn.json")).RootElement;

    /// <summary>A place in the barn's frame (x, z; yaw from its own) as the world's: for the start, a bay.</summary>
    public static Vector3 ToWorld(Transform3D barn, float lx, float lz) => barn * new Vector3(lx, 0, lz);

    public void Build(Place place, Settings s)
    {
        if (!PoseOf(place, out _toWorld)) return;
        I = this;
        _place = place;
        DeformPatch.Sunk = Sunk;
        _toBarn = _toWorld.AffineInverse();
        Transform = _toWorld;
        _plan = Plan();
        var B = _plan.GetProperty("barn");
        _hw = (float)B.GetProperty("width").GetDouble() / 2;
        _hd = (float)B.GetProperty("depth").GetDouble() / 2;
        SkinLook.Roof(_toWorld, _hw, _hd);

        // The inspection pit (sim/Pit.cs): the ground the wheels and feet read drops into it.
        var P = _plan.GetProperty("pit");
        var PB = B.GetProperty("pit");
        if (P.ValueKind == JsonValueKind.Object)
        {
            double D(JsonElement e, string k) => e.GetProperty(k).GetDouble();
            Pit = new Sim.Pit
            {
                x = D(P, "x"), half = D(P, "half"), from = D(P, "from"), to = D(P, "to"), depth = D(P, "depth"),
                steps = P.GetProperty("steps").GetInt32(), run = D(P, "run"), rise = D(P, "rise"),
                deep = D(PB, "deep"), body = D(PB, "body"),
                bx = _toWorld.Origin.X, bz = _toWorld.Origin.Z, yaw = _toWorld.Basis.GetEuler().Y, floor = _toWorld.Origin.Y,
            }.Ready();
            place.Ground.Pit = Pit;
        }
        var src = GD.Load<PackedScene>($"{Dir}/barn.glb").Instantiate<Node3D>();
        // What stands still: one mesh, its pieces merged by material.
        // (But the lever of its radio on the back wall, drawn moving: scripts/BarnRadio.cs.)
        var lever = BarnRadio.FindLever(src);
        var still = TruckMerge.Merge(src, n => n.Name.ToString().StartsWith("static") && n != lever);
        if (lever != null) RadioLever = TruckMerge.Merge(src, n => n == lever);
        still.Name = "Still";
        still.VisibilityRangeEnd = s.F("barnRange", 900);
        // (The web game draws the barn's shapes from both sides, its scenery's material DoubleSide: some of its
        // faces, the floor's slab among them, face down. So here: both sides drawn, each lit from its own side.)
        for (int k = 0; k < still.Mesh.GetSurfaceCount(); k++)
            if (still.Mesh.SurfaceGetMaterial(k) is BaseMaterial3D bm) bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
        AddChild(still);
        Cel.Ink(still, near: false);
        // What moves (the crane, scripts/BarnCrane.cs), each its own mesh, kept as exported.
        foreach (var key in new[] { "gantryBridge", "gantryTrolley", "gantryHook", "gantryWires", "gantryPendant" })
        {
            var m = TruckMerge.Merge(src, n => n.Name.ToString().StartsWith(key));
            // (The wires are drawn afresh each frame, scripts/BarnCrane.cs: the exported one is left out.)
            if (m.Mesh.GetSurfaceCount() == 0 || key == "gantryWires") { m.Free(); continue; }
            m.Name = key;
            m.VisibilityRangeEnd = s.F("barnInsideRange", 120);
            AddChild(m);
            _moving[key] = m;
        }
        _rocker = TruckMerge.Merge(src, n => n.Name.ToString().StartsWith("rocker"));
        _rocker.Name = "Rocker";
        _rocker.VisibilityRangeEnd = s.F("barnInsideRange", 120);
        AddChild(_rocker);
        _rockerRest = _rocker.Transform;
        // The tubes: their own material, a dull grey while off, glowing while on.
        _tubes = TruckMerge.Merge(src, n => n.Name.ToString().StartsWith("tubes"));
        _tubes.Name = "Tubes";
        _tubeMat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.4f };
        for (int i = 0; i < _tubes.Mesh.GetSurfaceCount(); i++) _tubes.Mesh.SurfaceSetMaterial(i, _tubeMat);
        _tubes.VisibilityRangeEnd = s.F("barnRange", 900);
        AddChild(_tubes);
        src.Free();
        int surf = 0, tris = 0;
        foreach (var ch in GetChildren())
            if (ch is MeshInstance3D mi)
                for (int k = 0; k < mi.Mesh.GetSurfaceCount(); k++) { surf++; tris += ((ArrayMesh)mi.Mesh).SurfaceGetArrayIndexLen(k) / 3; }
        GD.Print($"barn: {surf} surfaces (draw calls when all in view), {tris} triangles");

        // The lamps' light: one omni light over each half of each row of battens, hidden while off.
        var L = _plan.GetProperty("lights");
        float y = (float)L.GetProperty("y").GetDouble() - 0.15f;
        var colour = Hex(L.GetProperty("colour").GetInt32());
        foreach (var rz in L.GetProperty("rows").EnumerateArray())
            foreach (var x in (s.Has("barnLampX") ? s.Floats("barnLampX") : new[] { -6.5f, 6.5f }))
            {
                var lamp = new OmniLight3D
                {
                    Name = "Lamp",
                    Position = new Vector3(x, y, (float)rz.GetDouble()),
                    LightColor = colour,
                    LightEnergy = s.F("barnLampEnergy", 2.2f),
                    OmniRange = s.F("barnLampRange", 15),
                    OmniAttenuation = s.F("barnLampFall", 0.9f),
                    ShadowEnabled = false,
                    LightSpecular = 0.2f,
                    Visible = false,
                };
                _lamps.Add(lamp);
                AddChild(lamp);
            }
        var SW = L.GetProperty("switch");
        // (Where the web game draws it, view/barnLights.ts: on the side wall's blocks, the rocker 4 cm out.)
        _rockerPin = new Vector3(-_hw + 0.1f + 0.04f, (float)SW.GetProperty("y").GetDouble() - 0.01f, (float)SW.GetProperty("z").GetDouble());
        _switchAt = _rockerPin;
        _reach = (float)L.GetProperty("reach").GetDouble();
        _grab = (float)L.GetProperty("grab").GetDouble();
        Switch(s.B("barnLightsOn", false), quiet: true);
    }

    /// <summary>Its back and side walls as posts, 0.5 m apart, for the trucks (the web game's barnWalls); the front is open.</summary>
    public void AddWalls(Sim.Ground g)
    {
        void At(float lx, float lz) { var w = _toWorld * new Vector3(lx, 0, lz); g.AddObstacle(new Sim.Obstacle { x = w.X, z = w.Z, r = 0.3 }); }
        for (float x = -_hw; x <= _hw + 1e-4f; x += 0.5f) At(x, _hd);
        for (float z = -_hd; z <= _hd + 1e-4f; z += 0.5f) { At(-_hw, z); At(_hw, z); }
    }

    /// <summary>
    /// Your feet kept out of its walls (`body` m off each face; the web game keeps you out of them by
    /// the same posts): from where you were to where you would be, in the world; returns where you may be.
    /// </summary>
    public Vector3 KeepOut(Vector3 from, Vector3 to, float body = 0.3f)
    {
        var a = _toBarn * from;
        var b = _toBarn * to;
        float ya = b.Y;
        // (Each wall a line in the barn's frame: the back at z = hd for |x| <= hw, the sides at x = +-hw for |z| <= hd.)
        if (Mathf.Abs(b.X) <= _hw + body && Mathf.Abs(b.Z - _hd) < body) b.Z = a.Z < _hd ? _hd - body : _hd + body;
        foreach (var sx in new[] { -1f, 1f })
            if (b.Z <= _hd + body && b.Z >= -_hd - body && Mathf.Abs(b.X - sx * _hw) < body) b.X = sx * (a.X * sx < _hw ? _hw - body : _hw + body);
        b.Y = ya;
        return _toWorld * b;
    }

    public void Bind(Player p) => _p = p;

    /// <summary>The radio's lever as exported (off), for scripts/BarnRadio.cs; null if the export has none.</summary>
    public MeshInstance3D RadioLever;

    /// <summary>
    /// Where the toolkit's things stand at home in the barn (world; scripts/Toolkit.cs): the cans, the booster pack and
    /// the batteries on the bench where the web game stands them (barn.json `homes`, its foot), turned with their spouts
    /// to the front; the spanner and the penetrating oil (the web game's backpack tools) at the bench's two ends.
    /// </summary>
    public Dictionary<string, Transform3D> BenchHomes()
    {
        var at = new Dictionary<string, Transform3D>();
        void Put(string kind, float x, float y, float z) => at[kind] = _toWorld * new Transform3D(Basis.Identity, new Vector3(x, y + 0.002f, z));
        if (_plan.TryGetProperty("homes", out var H))
            foreach (var h in H.EnumerateObject())
                Put(h.Name, (float)h.Value.GetProperty("x").GetDouble(), (float)h.Value.GetProperty("y").GetDouble(), (float)h.Value.GetProperty("z").GetDouble());
        float top = at.TryGetValue("jerry", out var j) ? (_toBarn * j.Origin).Y : 0.86f;
        Put("spanner", -2.75f, top, 6.35f);
        Put("oilcan", -0.5f, top, 6.35f);
        Put("spray", -0.25f, top, 6.35f);
        Put("jack", 0.55f, 0, 6.3f);
        Put("drainPan", 1.35f, 0, 6.3f);
        return at;
    }

    public override void _ExitTree() { if (I == this) { I = null; DeformPatch.Sunk = null; } }

    /// <summary>The soil patch's drawing let down 0.2 m under the slab (it was drawn through it): within the barn's walls.</summary>
    float Sunk(double x, double z)
    {
        var l = _toBarn * new Vector3((float)x, 0, (float)z);
        return Mathf.Abs(l.X) < _hw - 0.1f && Mathf.Abs(l.Z) < _hd - 0.1f ? 0.2f : 0;
    }

    /// <summary>Desktop: a click or E looking at the switch, within reach. True if it took it.</summary>
    public bool DeskUse()
    {
        if (_p == null) return false;
        // (The crane's pendant: taken, or its latch while held.)
        if (CraneClick()) return true;
        var eye = _p.Eye.GlobalTransform;
        var at = _toWorld * _switchAt;
        var to = at - eye.Origin;
        if (to.Length() > _reach) return false;
        var look = -eye.Basis.Z;
        // (Within a hand's width of the look's line where it passes the switch.)
        float along = to.Dot(look);
        if (along <= 0 || (to - look * along).Length() > 0.12f) return false;
        Switch(!_on);
        return true;
    }

    public override void _Process(double delta)
    {
        if (_p == null) return;
        UpdateCrane(delta);
        UpdateKit();
        if (!_p.Xr || _p.Seated) return;
        // VR: a trigger pulled with that hand on the switch.
        var at = _toWorld * _switchAt;
        var hands = new[] { _p.Left, _p.Right };
        for (int i = 0; i < 2; i++)
        {
            var h = hands[i];
            if (h == null || PendantHand == i) continue;
            bool down = h.GetFloat("trigger") > 0.6f;
            if (down && !_trigWas[i] && h.GlobalPosition.DistanceTo(at) < _grab) Switch(!_on);
            _trigWas[i] = down;
        }
    }

    void Switch(bool on, bool quiet = false)
    {
        _on = on;
        foreach (var l in _lamps) l.Visible = on;
        var L = _plan.GetProperty("lights");
        // (The web game's: the tubes white and glowing, else its dead grey; the indicator with them.)
        _tubeMat.AlbedoColor = on ? Colors.White : Hex(L.GetProperty("dead").GetInt32());
        _tubeMat.EmissionEnabled = on;
        _tubeMat.Emission = Hex(L.GetProperty("tube").GetInt32());
        _tubeMat.EmissionEnergyMultiplier = 2.5f;
        // The rocker tips on its pin, top in for on (exported off: -0.25 about the barn's z at its place).
        var pivot = _rockerPin;
        var turn = new Transform3D(new Basis(Vector3.Back, on ? 0.5f : 0f), Vector3.Zero);
        _rocker.Transform = new Transform3D(Basis.Identity, pivot) * turn * new Transform3D(Basis.Identity, -pivot) * _rockerRest;
        if (!quiet) GD.Print($"barn lights {(on ? "on" : "off")}");
    }

    /// <summary>--barncheck: the walls stop your feet (back and both sides, from in and out), the open front does not, and the switch works by the look.</summary>
    public bool Check()
    {
        bool ok = true;
        void Expect(string what, bool good) { GD.Print($"barn check: {what}: {(good ? "ok" : "FAILED")}"); ok &= good; }
        Vector3 W(float x, float z) => _toWorld * new Vector3(x, 0, z);
        Vector3 L(Vector3 w) => _toBarn * w;
        Expect("back wall from inside", L(KeepOut(W(0, _hd - 0.5f), W(0, _hd + 0.2f))).Z <= _hd - 0.29f);
        Expect("back wall from outside", L(KeepOut(W(0, _hd + 0.5f), W(0, _hd - 0.2f))).Z >= _hd + 0.29f);
        Expect("left wall from inside", L(KeepOut(W(-_hw + 0.5f, 0), W(-_hw - 0.2f, 0))).X >= -_hw + 0.29f);
        Expect("right wall from outside", L(KeepOut(W(_hw + 0.5f, 2), W(_hw - 0.1f, 2))).X >= _hw + 0.29f);
        Expect("open front", L(KeepOut(W(0, -_hd + 0.3f), W(0, -_hd - 0.3f))).Z < -_hd - 0.29f);
        Expect("walking along inside the back wall", Mathf.Abs(L(KeepOut(W(-3, _hd - 0.6f), W(3, _hd - 0.6f))).X - 3) < 1e-3f);
        // The switch: stand a metre off it and look at it.
        var at = _toWorld * _switchAt;
        var eye = at + _toWorld.Basis * new Vector3(1.0f, 0.5f, 0);
        _p.Eye.GlobalTransform = new Transform3D(Basis.LookingAt(at - eye, Vector3.Up), eye);
        bool was = _on;
        Expect("switch by the look", DeskUse() && _on != was);
        _p.Eye.GlobalTransform = new Transform3D(Basis.LookingAt(at - eye + new Vector3(0, 1, 0), Vector3.Up), eye);
        Expect("not looking at it", !DeskUse());
        if (Pit != null)
        {
            var g = _place.Ground;
            float floor = _toWorld.Origin.Y;
            var mid = W((float)Pit.x, -1);
            Expect("pit floor 1.65 m down", Mathf.Abs((float)g.Height(mid.X, mid.Z) - (floor - 1.65f)) < 0.005f);
            var top = W((float)Pit.x, (float)Pit.to - 0.15f);
            Expect("top tread one rise down", Mathf.Abs((float)g.Height(top.X, top.Z) - (floor - (float)Pit.rise)) < 0.005f);
            var off = W((float)Pit.x + 1, -1);
            Expect("beside it the floor", Mathf.Abs((float)g.Height(off.X, off.Z) - floor) < 0.005f);
            Expect("survey (drawing) unchanged over it", Mathf.Abs((float)g.SurveyHeight(mid.X, mid.Z) - floor) < 0.005f);
            // Down in it, a step sideways into its wall is held off the wall.
            var kept = L(Feet(mid, W((float)Pit.x + 0.6f, -1), floor - 1.65f));
            Expect("kept between its walls", Mathf.Abs(kept.X - (float)(Pit.x + Pit.half - Pit.body)) < 0.01f);
            var free = L(Feet(mid, W((float)Pit.x + 0.6f, -1), floor));
            Expect("not held up on the floor", Mathf.Abs(free.X - (float)(Pit.x + 0.6f)) < 0.01f);
        }
        GD.Print(ok ? "BARN CHECK PASS" : "BARN CHECK FAILED");
        return ok;
    }

    static Color Hex(int c) => new Color(((c >> 16) & 255) / 255f, ((c >> 8) & 255) / 255f, (c & 255) / 255f);
}
