using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// One truck alone under the clear sky, for pictures of how she is drawn (docs/TRUCK_LOOK.md): no place is loaded, so it
/// is quick. Godot res://scenes/look.tscn -- --out=DIR [--kind=ranger] [--age=0.85] [--livery=2] [--seed=7]
/// [--paint=ranger:#a53a2a] [--work] [--shots=name:x,y,z,tx,ty,tz;...] (design frame: x right, y up, -z ahead).
/// `--work`: her left door (or `--on=place`) in strips from the front, each as a tool leaves it: as found, ground, dulled, welded, filled, primed, painted.
/// `--film=N`: N pictures (12 to the second) from the first of the shots, of her left door ground, welded, primed and painted, with the tools' sparks, dust and mist.
/// </summary>
public partial class LookBench : Node3D
{
    static readonly CultureInfo I = CultureInfo.InvariantCulture;
    readonly Queue<(string name, Vector3 eye, Vector3 at)> _shots = new();
    Camera3D _cam;
    TruckState _t;
    OtherTrucks _others;
    Simulation _sim;
    string _out = ".";
    int _wait;
    string _now;

    static string A(string k, string d = null) => Args.User.FirstOrDefault(a => a.StartsWith("--" + k + "="))?[(k.Length + 3)..] ?? d;
    static double D(string k, double d) => A(k) is { } v ? double.Parse(v, I) : d;

    sealed class Level : Ground { public override double SurveyHeight(double x, double z) => 0; public override double Softness(double x, double z) => 0; public override int Surface(double x, double z) => 2; }

    public override void _Ready()
    {
        var s = Settings.Load("res://data/stage1.json");
        Cel.Begin(GetTree(), s);
        SkinLook.Begin(s);
        Drive.LoadData();
        _out = A("out", ".");
        var j = Json.ParseString(FileAccess.GetFileAsString("res://data/look.json")).AsGodotDictionary();
        Main.ClearSkyOn(this, j, true, 30);
        var ground = new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(400, 400) }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.36f, 0.34f, 0.27f), Roughness = 1 } };
        AddChild(ground);

        string kind = A("kind", "ranger");
        double age = D("age", 0.85);
        var decay = age > 0 ? new Decay { age = age, livery = (int)D("livery", 0), seed = D("seed", 7) } : null;
        _sim = new Simulation(new Level());
        _t = Vehicle.NewTruck(new Level(), "look", 0, 0, 0, "healthy", kind, 0, decay);
        _t.gone = new();
        foreach (var p in Data.Pack(kind).places) if (p.id == "snorkel" || p.addon) _t.gone.Add(p.id);
        foreach (var g in A("gone", "").Split(',')) if (g != "") _t.gone.Add(g);
        if (age > 0 && !Args.User.Contains("--sound")) _t.wreck = "project";
        if (A("paint") is { } paint) _t.paint = paint;
        if (Args.User.Contains("--open")) { _t.bonnet = new[] { true, true }; _t.doors[0] = true; }
        _sim.trucks[_t.id] = _t;
        for (int i = 0; i < 90; i++) _sim.Step(Array.Empty<Intent>(), 1 / 60.0);
        _others = new OtherTrucks();
        AddChild(_others);
        if (Args.User.Contains("--work")) Strips(kind, A("on", _t.spec == "laird" || _t.spec == "scout" ? "doorL" : "doorL"));
        if (A("film") is { } film) { _film = int.Parse(film, I); FilmFrom(kind, A("on", "doorL")); }
        _others.Sync(_sim, new HashSet<string>());
        _others.Draw(_sim, 1, 0);

        _cam = new Camera3D { Fov = (float)D("fov", 50), Near = 0.05f, Far = 500, Current = true };
        AddChild(_cam);
        string shots = A("shots", "whole:-3.9,1.9,-5.2,0,0.95,-0.2;near:-2.3,1.5,-2.6,-0.8,1.0,-1.3;rear:3.6,1.8,5.0,0,0.9,0.6");
        foreach (var f in shots.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = f.Split(':');
            var v = p[1].Split(',').Select(x => float.Parse(x, I)).ToArray();
            _shots.Enqueue((p[0], new Vector3(v[0], v[1], v[2]), new Vector3(v[3], v[4], v[5])));
        }
    }

    /// <summary>A panel's squares set in upright strips, each as a tool leaves it.</summary>
    void Strips(string kind, string place)
    {
        var S = Restore.SurfaceOf(kind, place);
        if (S == null) { GD.Print("no surface: ", place); foreach (var p in Data.Pack(kind).places) GD.Print(p.id); return; }
        int[] states = { 0, 1, 11, 4, 6, 2, 3 };
        var look = Loose.LookAt(_t, place);
        var open = Restore.HoleCells(kind, place, Restore.ConditionOf(look).holes);
        var map = new WorkMap();
        int axis = S.max[2] - S.min[2] >= S.max[0] - S.min[0] ? 2 : 0;
        foreach (int key in S.cells.Keys)
        {
            var (i, _, k) = Restore.Cell(key);
            int at = axis == 2 ? k : i, n = S.max[axis] - S.min[axis] + 1;
            int st = states[Math.Min(6, (at - S.min[axis]) * 7 / n)];
            if (st == 0) continue;
            bool hole = open.Contains(key);
            double t = st == 11 ? -Data.Config.restore.rerust * 0.55 : 0;
            if (st == 11) st = 1;
            if (hole && st == 1) st = 7;
            if (st is 4 or 6 && !hole) st = 1;
            map[key] = new WorkCell { s = st, t = t, c = st == 3 ? (int)D("colour", 0) : 0 };
        }
        (_t.work ??= new())[place] = map;
    }

    // ---- the film ----

    int _film, _frame = -1;
    WorkEffects _fx;
    WorkMap _map;
    HashSet<int> _open;
    List<(int key, Vector3 at)> _cells;
    static readonly string[] TOOLS = { "grinder", "welder", "primer", "paint" };

    void FilmFrom(string kind, string place)
    {
        var S = Restore.SurfaceOf(kind, place);
        _open = Restore.HoleCells(kind, place, Restore.ConditionOf(Loose.LookAt(_t, place)).holes).ToHashSet();
        _cells = S.cells.Keys.Select(key => { var (i, j, k) = Restore.Cell(key); return (key, new Vector3(i + 0.5f, j + 0.5f, k + 0.5f) * 0.04f); }).ToList();
        (_t.work ??= new())[place] = _map = new WorkMap();
        _fx = new WorkEffects(this, (_, _) => 0);
    }

    /// <summary>One picture's worth: the tool goes over the door in rows (the welder from hole to hole) and leaves its squares as it would.</summary>
    void Work(int frame)
    {
        int each = _film / 4, stage = Math.Min(3, frame / each);
        string tool = TOOLS[stage];
        float x0 = _cells.Min(c => c.at.X), y0 = _cells.Min(c => c.at.Y), y1 = _cells.Max(c => c.at.Y), z0 = _cells.Min(c => c.at.Z), z1 = _cells.Max(c => c.at.Z);
        y1 = Math.Min(y1, y0 + 0.75f);
        var holes = _cells.Where(c => _open.Contains(c.key)).OrderBy(c => MathF.Floor(c.at.Z / 0.2f)).ThenBy(c => c.at.Y).ToList();
        Vector3 at = default;
        const int FINE = 10, ROWS = 5;
        for (int i = 0; i < FINE; i++)
        {
            float u = Math.Min(1, (frame - stage * each + (i + 1f) / FINE) / (each * 0.92f));
            float row = u * ROWS - 0.0001f, along = row - MathF.Floor(row);
            at = new Vector3(x0, Mathf.Lerp(y1, y0, (MathF.Floor(row) + 0.5f) / ROWS), Mathf.Lerp(z0, z1, ((int)row & 1) == 0 ? along : 1 - along));
            if (tool == "welder") { if (holes.Count == 0) break; at = holes[Math.Min(holes.Count - 1, (int)(u * holes.Count))].at; }
            foreach (var (key, c) in _cells)
            {
                bool hole = _open.Contains(key);
                if (tool == "welder" ? !hole || c.DistanceTo(at) > 0.09f : MathF.Abs(c.Y - at.Y) > 0.1f || MathF.Abs(c.Z - at.Z) > 0.07f) continue;
                int st = stage switch { 0 => hole ? 7 : 1, 1 => 4, 2 => 2, _ => 3 };
                if (_map.TryGetValue(key, out var had) && had.s == st) continue;
                _map[key] = new WorkCell { s = st, t = 0, c = st == 3 ? (int)D("colour", 0) : 0 };
                _map.Touch(key);
            }
        }
        var d = _others.DesignOf(_t.id) ?? Transform3D.Identity;
        var jobs = new Toolkit.Job[2];
        var paint = Data.Config.decay.liveries[(int)D("livery", 0)];
        var coat = new Color(0.42f * (float)paint[0], 0.44f * (float)paint[1], 0.3f * (float)paint[2]);
        jobs[0] = new Toolkit.Job
        {
            Kind = tool, Act = "restore", On = frame - stage * each < each * 0.92f, Biting = true, Surface = stage == 0 ? "thin" : "bare",
            At = d * at, N = (d.Basis * Vector3.Left).Normalized(), From = d * (at + new Vector3(-0.2f, 0.02f, 0)), Colour = stage == 2 ? new Color(0.55f, 0.55f, 0.53f) : coat, Coat = coat,
        };
        _fx.Update(jobs, new bool[2], 1 / 12.0);
        _others.Draw(_sim, 1, 0);
    }

    void Film()
    {
        if (_frame >= 0 && _wait >= 1)
        {
            GetViewport().GetTexture().GetImage().SaveJpg($"{_out}/f{_frame:000}.jpg", 0.93f);
            _frame++;
        }
        if (_frame < 0) { if (_wait < 4) return; _frame = 0; }
        if (_frame >= _film) { GetTree().Quit(); return; }
        var (_, eye, at) = _shots.Peek();
        var d = _others.DesignOf(_t.id) ?? Transform3D.Identity;
        _cam.LookAtFromPosition(d * eye, d * at, Vector3.Up);
        if (_frame >= 8) Work(_frame - 8);
        _wait = 0;
    }

    public override void _Process(double dt)
    {
        _wait++;
        if (_film > 0) { Film(); return; }
        if (_wait < 4) return;
        if (_now != null)
        {
            GetViewport().GetTexture().GetImage().SavePng($"{_out}/{_now}.png");
            GD.Print($"saved {_now}: {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} draws, {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame)} triangles");
        }
        if (_shots.Count == 0) { GetTree().Quit(); return; }
        var (name, eye, at) = _shots.Dequeue();
        var d = _others.DesignOf(_t.id) ?? Transform3D.Identity;
        _cam.LookAtFromPosition(d * eye, d * at, Vector3.Up);
        (_now, _wait) = (name, 0);
    }
}
