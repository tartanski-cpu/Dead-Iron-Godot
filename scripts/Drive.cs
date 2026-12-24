using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// Stage 2 on: the truck you are at, got into and driven (any free one: scripts/TruckRig.cs), on the web game's own vehicle model (sim/,
/// a plain C# library checked against the web game's golden traces). The model steps at its own
/// fixed 60 Hz; she is drawn between its last two steps, so she moves smoothly at 72 or 90 Hz.
///
/// Her body is one merged mesh; each wheel is its own, hung, steered and turned as the model
/// says. The other Rangers along the trail stand still, as solid posts to her.
///
/// Her cab's controls are worked by hand, as in the web game (scripts/Controls.cs, CabHands.cs):
/// the wheel, the gear stick, the range, front axle, diff lock, handbrake, hand throttle and
/// winch levers, the master and lamp switches, the starter and the stop knob.
///
/// Desktop: F gets in (by her) and out. In the seat the middle of the screen picks a control: a
/// click presses a switch (hold for the starter) or puts your hand on a lever or the wheel, and
/// the mouse (or W A S D, or a controller's left stick) then works it (right button held: look
/// round) until another click or Q. The keys and a controller are the web game's, action for
/// action (scripts/Keys.cs, Pad.cs; F1 shows them): W accelerator, S brake, A / D steer, E starter
/// (hold), I master switch, L lamps, Space handbrake, Shift / C gear up / down, R range, T
/// four-wheel drive, K diff lock, O stop knob, Z / X winch, [ / ] hand throttle, Tab look ahead.
/// Headset, as the web game: Y (or X) in, X (or Y) out; grip takes the wheel, stick or a lever,
/// trigger (or grip) presses a switch touched, or one pointed at with the trigger let go;
/// right trigger accelerator, left trigger brake (unless that hand is on a switch); right
/// stick steers (not while a hand is on the wheel); A handbrake; left stick aside turns you a
/// step in the seat, its click puts you back on her driver's eyes.
/// </summary>
public partial class Drive : Node3D
{
    /// <summary>The truck the game starts with (the one a save calls yours); `ID` is the one you are at (scripts/TruckRig.cs).</summary>
    const string FIRST = "truck-1", ME = "me";
    /// <summary>
    /// Trucks beside yours in the model (scripts/Main.cs: a second one in the barn's next bay): kind, where, which way.
    /// Ids `truck-2` on. Simulated as yours is, drawn by scripts/OtherTrucks.cs.
    /// </summary>
    public static readonly List<(string kind, Vector3 at, float yaw)> Others = new();
    OtherTrucks _others;
    const double DT = 1.0 / 60;

    Simulation _sim;
    Player _p;
    Hud _hud;
    /// <summary>Where her body is (for pictures).</summary>
    public Vector3 BodyAt => _body?.GlobalPosition ?? Vector3.Zero;
    double _acc;
    readonly List<Intent> _due = new();
    readonly Stopwatch _clock = new();
    double _simMs;
    double _steer;
    bool _seated;
    string _said = "", _footer;
    /// <summary>The view from behind her at the start (--chase; desktop V in the seat).</summary>
    public bool Chase { set => _seatBehind = value; }
    /// <summary>
    /// The views from outside (desktop; the web game's): in the seat, V the cab or from behind her
    /// (`_seatBehind`), a controller's View the cab, from behind, round her and a fly-past
    /// (`_cam`, scripts/SeatCamera.cs); on foot, V or View yourself from behind (`_footBehind`, kept).
    /// Only the picture is taken from there: your own eyes stay put for aiming and your ears.
    /// </summary>
    bool _seatBehind, _footBehind;
    float _behindZoom = 1;
    SeatCamera _cam;
    /// <summary>A view from outside her is the picture (her cab's controls are not aimed at then).</summary>
    bool Outside => _seatBehind || (_cam != null && _cam.View != SeatCamera.Views.Inside);
    /// <summary>For pictures (--camera=behind|orbit|flyby|foot): the view to start in.</summary>
    public string StartView;
    Label _note;
    double _noteUntil, _noteClock;
    /// <summary>Driven by itself along the trail (--autodrive: for pictures and a check without hands).</summary>
    public bool Auto;
    /// <summary>The view from behind and beside her, low, looking back along her wheels (--chase=side: for her ruts).</summary>
    public bool Side;
    /// <summary>--chase=front: the view from ahead of her right front, looking back at her (her bow wave).</summary>
    public bool Front;
    /// <summary>--autospeed=m/s: how fast the hands-off drive goes (over 3: third gear, low range; over 4.5: second, high range).</summary>
    public double AutoSpeed = 2.2;
    /// <summary>The view low beside her front right tyre, looking at its foot (--chase=wheel).</summary>
    public bool WheelView;
    DeformPatch _patch;
    public DeformPatch Patch => _patch;
    /// <summary>The world's model (the barn's crane is put into it: scripts/BarnCrane.cs).</summary>
    public Simulation Sim => _sim;
    /// <summary>Where each of the toolkit's things stands at home in the barn (world), or null: the mat by her nose (scripts/Barn.cs BenchHomes).</summary>
    public System.Collections.Generic.Dictionary<string, Transform3D> BenchHomes;
    /// <summary>An intent for something not hers (the barn's crane): said as her own are.</summary>
    public void SayWorld(string control, double value, double[] args) => Say(control, value, args);
    /// <summary>An intent for the recovery kit (scripts/BarnKit.cs): a piece by its id or kind, and where.</summary>
    /// <summary>A truck's design frame in the world as she is drawn now (her body, less the export's offset), or null.</summary>
    public Transform3D? DesignOf(string id)
    {
        if (id == null || !_rigs.TryGetValue(id, out var rig) || !rig.live) return _others?.DesignOf(id);
        rig.d2b ??= PartHands.D2B(ControlsPathOf(rig.t.spec));
        return rig.body.GlobalTransform * new Transform3D(Basis.Identity, rig.d2b.Value);
    }

    public void SayKit(string control, double value, string @ref, double[] args)
    {
        _due.Add(new Intent { playerId = ME, targetId = KitTarget(control, @ref), control = control, value = value, @ref = @ref, args = args });
        GD.Print($"[drive] {control} {value:0.##} {@ref}");
    }
    /// <summary>Whose an intent is: the truck you are at; but a strap or rope put away goes back on the truck it came off.</summary>
    string KitTarget(string control, string piece) =>
        control == "kitStow" && piece != null && _sim.kit.TryGetValue(piece, out var k) && k.kind is "strap" or "rope" && k.on != null && _sim.trucks.ContainsKey(k.on) ? k.on : ID;

    /// <summary>Places the hands-off drive goes through on its way (the test bogs beside the trail), in order.</summary>
    public List<Vector3> Via = new();
    /// <summary>The test pools laid on the trail (scripts/Water.cs LayPools), given before Setup: with the place's rivers and lakes, the model's water.</summary>
    public List<WaterMap.Pool> WaterPools = new();
    /// <summary>The water she throws and pushes (scripts/WaterSpray.cs).</summary>
    WaterSpray _spray;
    readonly List<Vector3> _feet = new();
    /// <summary>The model's ground (its water too).</summary>
    public Sim.Ground Ground => _sim?.ground;
    int _viaAt;
    Chunk _c;
    int _routeAt;
    // The water near you (for its sound): looked for a few times a second.
    double _nearAgain, _nearDist = -1, _nearCurrent;
    Vector3 _nearAt;

    /// <summary>
    /// What the water sound needs this frame (sound/WaterSound.cs): her wash, plunge and bow wave from the spray,
    /// and the nearest water's edge to your ears, found by looking out in 16 directions at widening rings
    /// (2 m to 60 m) four times a second; its current there tells a river from still water.
    /// </summary>
    Sound.WaterSound.Frame WaterHeard(double dt)
    {
        var f = _audio.WaterFrame();
        if (f == null) return null;
        var ears = _p.Eye.GlobalPosition;
        var map = _sim.ground.Water;
        _nearAgain -= dt;
        if (_nearAgain <= 0 && map != null)
        {
            _nearAgain = 0.25;
            _nearDist = -1;
            if (map.At(ears.X, ears.Z, out var s0, out _, out var c0x, out var c0z))
            { _nearDist = 0; _nearAt = new Vector3(ears.X, (float)s0, ears.Z); _nearCurrent = DeadIron.Sim.M.len2(c0x, c0z); }
            else
                foreach (double r in new[] { 2.0, 4, 7, 11, 16, 23, 32, 44, 60 })
                {
                    for (int k = 0; k < 16; k++)
                    {
                        double a = k * Math.PI / 8 + r * 0.37;
                        double x = ears.X + r * Math.Cos(a), z = ears.Z + r * Math.Sin(a);
                        if (!map.At(x, z, out var sf, out _, out var cx, out var cz)) continue;
                        _nearDist = r; _nearAt = new Vector3((float)x, (float)sf, (float)z); _nearCurrent = DeadIron.Sim.M.len2(cx, cz);
                        break;
                    }
                    if (_nearDist >= 0) break;
                }
        }
        f.x = _t.pos[0]; f.y = _t.pos[1]; f.z = _t.pos[2];
        f.swash = _spray.Swash; f.plunge = _spray.Plunge; f.bow = _spray.BowHeight; f.speed = _t.speed;
        f.wdist = _nearDist; f.wx = _nearAt.X; f.wy = _nearAt.Y; f.wz = _nearAt.Z; f.wcurrent = _nearCurrent;
        return f;
    }

    Settings _s;
    /// <summary>Who last moved the wheel: the keys (they let it come back), the stick (the same), or a hand (it stays).</summary>
    enum SteerBy { Keys, Stick, Hand }
    SteerBy _steerBy = SteerBy.Keys;
    bool _keyStarter, _stickSteered;
    Control _deskWas;
    Label _reticle;
    public double Time => _sim?.time ?? 0;
    /// <summary>The condition she is found in (--fault=stop|fuel|water|batteries|abandoned; the model's Faults.cs): healthy unless asked.</summary>
    public static string StartCondition;
    /// <summary>
    /// What is wrong with her at the start (data/stage1.json `startFault`): "none" (sound), one of the
    /// web game's conditions (batteries, fuel, stop, water, abandoned), or "random": one of the three the
    /// web game deals a new game (flat batteries, the fuel run dry, the stop lever seized).
    /// </summary>
    static string StartFault(string f) => f == "random" ? new[] { "batteries", "fuel", "stop" }[(int)(GD.Randi() % 3)] : f == "none" ? "healthy" : f;
    /// <summary>Desktop on foot, for pictures: the eye in her own frame (x, y, z m from her centre of mass, yaw and pitch in degrees).</summary>
    public float[] BayView;
    /// <summary>Things on her opened (or worked) at the start: each an intent at 1 (--open=...; `name:value` for another value).</summary>
    public void OpenAtStart(string[] what)
    {
        foreach (var w in what)
        {
            // (control:value, or control:value@seconds for one sent that far into the run: pictures of a crane at work.)
            var at = w.Split('@');
            var kv = at[0].Split(':');
            double v = kv.Length > 1 ? double.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture) : 1;
            if (kv[0] == "board" && at.Length == 1) { Board(); continue; }
            if (at.Length > 1) _later.Add((double.Parse(at[1], System.Globalization.CultureInfo.InvariantCulture), kv[0], v));
            else Say(kv[0], v);
        }
    }
    readonly List<(double at, string control, double value)> _later = new();

    /// <summary>
    /// Which kind of truck you drive (port goal 7: a vehicle is data + model, no code of her own). Her kind's
    /// files are all named by it: data/sim/vehicles/&lt;kind&gt;.json (the model's numbers), data/&lt;kind&gt;.glb (her
    /// shape) and data/&lt;kind&gt;.controls.json (her controls), each exported from the web game by
    /// tools/export/truck.cjs &lt;kind&gt;. Set by --truck=&lt;kind&gt;, else data/stage1.json's `truck`.
    /// </summary>
    public static string Kind = "ranger";
    /// <summary>Her shape, exported from the web game (tools/export/truck.cjs).</summary>
    public static string ModelPath(string kind) => $"res://data/{kind}.glb";
    /// <summary>Whether a kind has been exported (her shape and controls are in data/).</summary>
    public static bool Exported(string kind) => ResourceLoader.Exists(ModelPath(kind)) && Godot.FileAccess.FileExists(ControlsPathOf(kind));

    /// <summary>The kinds you can drive (exported: data/&lt;kind&gt;.glb), each with her name from her pack (the start menu's choice).</summary>
    public static List<(string kind, string name)> Trucks()
    {
        var list = new List<(string, string)>();
        foreach (var kind in KindsIn())
        {
            if (!Exported(kind)) continue;
            string name = kind;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(Godot.FileAccess.GetFileAsString($"res://data/sim/vehicles/{kind}.json"));
                if (doc.RootElement.GetProperty("spec").TryGetProperty("name", out var n)) name = n.GetString();
            }
            catch (Exception) { }
            list.Add((kind, name));
        }
        // (The Ranger first: the game's own truck.)
        list.Sort((a, b) => a.Item1 == "ranger" ? -1 : b.Item1 == "ranger" ? 1 : string.CompareOrdinal(a.Item2, b.Item2));
        return list;
    }

    /// <summary>The model's numbers and every kind's pack, from res://data/sim (once, before anything asks for them).</summary>
    public static void LoadData() => Data.Load("res://data/sim", path => Godot.FileAccess.GetFileAsString(path), KindsIn(), Refits(), path => Godot.FileAccess.FileExists(path) ? Godot.FileAccess.GetFileAsBytes(path) : null);
    /// <summary>What a kind is refitted with over the web game's pack (data/sim/refits: the Drover a rotator, docs/ROTATOR.md), by kind.</summary>
    static Dictionary<string, string> Refits()
    {
        var all = new Dictionary<string, string>();
        foreach (var f in DirAccess.GetFilesAt("res://data/sim/refits"))
            if (f.EndsWith(".json")) all[f[..^5]] = Godot.FileAccess.GetFileAsString("res://data/sim/refits/" + f);
        return all;
    }
    /// <summary>The kinds whose packs are in data/sim/vehicles (read from the folder, so an exported pck finds them too).</summary>
    public static IEnumerable<string> KindsIn()
    {
        var kinds = new List<string>();
        foreach (var f in DirAccess.GetFilesAt("res://data/sim/vehicles"))
            if (f.EndsWith(".json")) kinds.Add(f.Substring(0, f.Length - 5));
        return kinds.Count > 0 ? kinds : new List<string> { "ranger" };
    }

    /// <summary>The model's ground from the place's near square: heights, softness, surfaces, trees.</summary>
    public static Ground LoadGround(Chunk c)
    {
        Ground g;
        // A whole place (data/places/): its own ground, everywhere (scripts/Place.cs).
        if (c.Place != null) g = c.Place.Ground;
        else
        {
            int n = c.NearN;
            var soft = new byte[n * n];
            var surf = new byte[n * n];
            for (int i = 0; i < n * n; i++) { soft[i] = c.Ground[2 * i]; surf[i] = c.Ground[2 * i + 1]; }
            g = new GridGround(c.NearH, n, n, c.NearStep, soft, surf, n, n, c.NearStep);
        }
        // Every grown tree is solid and an anchor (the web game's plant-<n>): trunks by size.
        var sc = Data.Config.scenery;
        for (int k = 0; k < c.Trees.Count; k++)
        {
            var t = c.Trees[k];
            if (t[3] < sc.plantAnchorSize) continue;
            g.AddObstacle(new Obstacle { x = t[0], z = t[2], r = sc.plantTrunk * t[3] });
            g.Anchors[$"plant-{k}"] = new Anchor { id = $"plant-{k}", kind = "tree", x = t[0], z = t[2] };
        }
        return g;
    }

    static readonly Dictionary<string, List<ControlData>> _controlData = new();
    /// <summary>A kind's cab controls as exported with her model (data/&lt;kind&gt;.controls.json).</summary>
    public static string ControlsPathOf(string kind) => $"res://data/{kind}.controls.json";
    /// <summary>The first truck's (Kind).</summary>
    public static string ControlsPath => ControlsPathOf(Kind);
    public static List<ControlData> ControlsData(string kind)
    {
        if (!_controlData.TryGetValue(kind, out var d)) _controlData[kind] = d = ControlData.Load(ControlsPathOf(kind));
        return d;
    }
    Toolkit _tools;
    PartHands _partHands;
    StrapHands _strap;
    RopeHands _rope;
    AnchorHands _anchor;
    ShovelHands _shovel;
    BagHands _bag;
    MechanicCard _mechanic;
    /// <summary>Your paper map and hand compass (scripts/MapHands.cs).</summary>
    MapHands _maps;
    public MapHands Maps => _maps;
    /// <summary>Your map rolled out as a table (scripts/MapTable.cs).</summary>
    MapTable _table;
    public MapTable Table => _table;
    /// <summary>--showtable: lay your map table out this many frames in (for pictures).</summary>
    public int LayTableIn, LayTableZoom;
    int LayTableZoomSoon;
    /// <summary>--mechanic: his card asked for 1.5 s in (pictures, checks).</summary>
    public bool AskMechanic;

    /// <summary>Her state from a saved game (scripts/GameSave.cs), taken in Setup; null for a new one.</summary>
    public TruckState Resumed;
    /// <summary>The same for the radio's rumours and the wrecks come near.</summary>
    public RumourState ResumedRumours;
    public List<TruckState> ResumedWrecks;
    /// <summary>The rumoured wrecks, the radios and your notebook (scripts/RumourWorld.cs), or null: a place with none.</summary>
    /// <summary>The recovery jobs as saved, and whether this game has them (scripts/Main.cs: not in the other checks).</summary>
    public JobState ResumedJobs;
    public static bool WithJobs = true;
    public double PlaceOx => _c.Place?.Ox ?? 0;
    public double PlaceOz => _c.Place?.Oz ?? 0;
    RumourWorld _rumours;
    public RumourWorld Rumours => _rumours;
    /// <summary>The truck the game started with, as the save keeps her.</summary>
    public TruckState Truck => _sim?.trucks.GetValueOrDefault(FIRST);
    /// <summary>Your other trucks from a saved game, by id (their places in the barn are the new game's); null for a new one.</summary>
    public List<TruckState> ResumedOthers;
    public bool Seated => _seated;
    /// <summary>Into a truck's seat (a saved game left in her); null: the first truck's.</summary>
    public void BoardNow(string id = null) { if (id != null) FocusOn(id); Board(); }

    public void Setup(Chunk c, Player p, Hud hud, PackedScene model, IReadOnlyList<Transform3D> parked, Settings s, Terrain terrain, System.Text.Json.JsonElement deform)
    {
        TruckSkin.Clear();
        _s = s;
        _p = p;
        _p.ConfigureRide(s);
        _hud = hud;
        _c = c;
        // Where along the route she starts (the autodrive looks a little way on from there).
        float bestR = float.MaxValue;
        for (int k = 0; k < c.Route.Count; k++)
        {
            float d = new Vector2(c.Route[k].X - c.Start.X, c.Route[k].Z - c.Start.Z).Length();
            if (d < bestR) { bestR = d; _routeAt = k; }
        }
        // What the ground remembers of her wheels (data/deform.json "model"): the soil map, or the web game's dig map.
        var ground = LoadGround(c);
        // The place's water, rivers, lakes and the test pools (sim/Water.cs): the wheels, her body's buoyancy and her air intake read it.
        ground.Water = Water.Load(ground, Water.Dir, WaterPools);
        IDig dig = deform.GetProperty("model").GetString() == "dig"
            ? new DigMap()
            : new SoilMap(ground, SoilConfig.FromJson(deform.GetProperty("soil").GetRawText()));
        _sim = new Simulation(ground, dig) { CarryKit = true };
        _patch = new DeformPatch { Name = "Soil" };
        AddChild(_patch);
        _patch.Setup(dig, ground, terrain, c, deform.GetProperty("patch"), terrain.Detail);
        var first = _sim.Add(FIRST, c.Start.X, c.Start.Z, c.StartYaw, StartCondition ?? StartFault(_s.S("startFault", "none")), Kind);
        // A saved game (scripts/GameSave.cs): her own state as she was left, in place of the new one.
        if (Resumed != null && Resumed.spec == first.spec && Resumed.wheels.Count == first.wheels.Count)
        {
            Resumed.id = FIRST;
            _sim.trucks[FIRST] = first = GameSave.Settled(Resumed);
        }
        for (int k = 0; k < Others.Count; k++)
        {
            var o = Others[k];
            if (!Exported(o.kind)) continue;
            _sim.Add($"truck-{k + 2}", o.at.X, o.at.Z, o.yaw, "healthy", o.kind);
        }
        // (Your other trucks as they were left; one the barn no longer starts with is put back too.)
        foreach (var o in ResumedOthers ?? new())
            if (Exported(o.spec) && o.id != FIRST)
            {
                if (!_sim.trucks.TryGetValue(o.id, out var had) || had.spec != o.spec) _sim.Add(o.id, o.pos[0], o.pos[2], 0, "healthy", o.spec);
                _sim.trucks[o.id] = GameSave.Settled(o);
            }
        var T = Data.SpecOf(first);
        if (WithRumours) _rumours = RumourWorld.Make(this, c.Place, _sim, ResumedRumours, ResumedWrecks);
        if (_rumours != null && WithJobs) _rumours.Jobs = JobWorld.Make(this, c.Place, _sim, _rumours.R, ResumedJobs, ResumedWrecks);
        if (_rumours?.Jobs != null) _rumours.Jobs.Tell = Note;
        // The trucks standing along the trail are solid to her: three posts along each.
        foreach (var x in parked)
            foreach (var z in T.body.posts)
            {
                var at = x * new Vector3((float)-T.com[0], (float)(1 - T.com[1]), (float)(z - T.com[2]));
                _sim.ground.AddObstacle(new Obstacle { x = at.X, z = at.Z, r = T.body.postRadius });
            }
        FocusOn(FIRST);
        BuildHands();
        _tools.Rebind(_bay, _partHands);
        _others = new OtherTrucks { Name = "OtherTrucks" };
        AddChild(_others);
        if (_rumours != null)
        {
            _others.WreckRange = _rumours.R.C.drawWithin;
            _maps.TakeMarks();
            _table.TakeMarks();
            _rumours.MarkOn(_maps.Marks);
            _rumours.MarkOn(_table.Marks);
            if (_gps != null) _gps.Tips = _rumours.Told;
        }
        var made = Stopwatch.StartNew();
        _others.Sync(_sim, _shown);
        if (_rumours != null) GD.Print($"rumours: the other trucks' shapes made in {made.ElapsedMilliseconds} ms");
        // (Every truck made ready while the place loads, not as you walk up to her: a fifth of a second each on a PC, a
        // hitch in a headset. About 10 MB of picture memory a truck; nothing is drawn of her till she is needed whole.)
        if (!OneTruck) foreach (var id in new List<string>(_sim.trucks.Keys)) RigOf(id);
        _spray = new WaterSpray { Name = "WaterSpray", Visible = Water.On("spray") };
        AddChild(_spray);
        var sun = GetTree().Root.FindChild("Sun", true, false) as Node3D;
        _spray.Setup(ground, c, sun != null ? sun.GlobalBasis.Z : new Vector3(0.4f, 0.7f, 0.5f).Normalized());
    }

    /// <summary>Her wheels' places at rest in her model's frame (her centre of mass): for a parked truck's merge.</summary>
    public static void RestWheels(Node3D src, VehicleSpec T)
    {
        var K = Kit.Of(T);
        foreach (var n in src.FindChildren("wheel*", "", true, false))
        {
            if (n is not Node3D w || !int.TryParse(w.Name.ToString().Substring(5).Split('_')[0], out int i) || i >= K.MOUNTS.Count) continue;
            var m = K.MOUNTS[i].p;
            w.Position = new Vector3((float)m.x, (float)(m.y - Kit.RestLength(T, K.MOUNTS[i].front)), (float)m.z);
            w.Rotation = new Vector3(0, i % 2 == 0 ? Mathf.Pi : 0, 0);
        }
    }

    public static int WheelIndex(Node n)
    {
        var name = n.Name.ToString();
        if (!name.StartsWith("wheel")) return -1;
        return int.TryParse(name.Substring(5).Split('_')[0], out int i) ? i : -1;
    }

    void BuildView(PackedScene model)
    {
        string path = ControlsPathOf(_t.spec);
        var src = model.Instantiate<Node3D>();
        _r.body = new Node3D { Name = char.ToUpper(_t.spec[0]) + _t.spec.Substring(1) };
        _r.root.AddChild(_r.body);
        // (Her body is all that stands still on her: not her wheels, controls, or the moving parts of scripts/TruckParts.cs.)
        var extras = TruckParts.Read(path);
        TruckParts.PlaceStill(src, extras, false);
        RotatorRig.Dress(src, _T, extras.DesignToBody);   // (her boom, legs and tail winch, if she is a rotator)
        // (Her dash compass's drum is left out of her merged body and drawn turning: scripts/CabCompass.cs.)
        var drum = CabCompass.Find(src);
        var gpsScreen = GpsUnit.ExportedScreen(src);
        var body = TruckMerge.Merge(src, n => WheelIndex(n) < 0 && TruckParts.InBody(n, extras));
        body.Name = "Body";
        _body.AddChild(body);
        // Her skin: every panel and part of her in one mesh, drawn as she lacks, wears and shows it (scripts/TruckSkin.cs).
        _r.skin = TruckSkin.Of(_t);
        _r.skin?.Node(_body);
        // One wheel's shape (all four are alike), drawn at each corner.
        var wheel = TruckMerge.Merge(src, n => WheelIndex(n) == 0);
        src.Free();
        // Its tyre drawn with a foot that squashes under load (shaders/tyre.gdshader), set per wheel.
        var wm = (ArrayMesh)wheel.Mesh;
        for (int s = 0; s < wm.GetSurfaceCount(); s++) wm.SurfaceSetMaterial(s, TyreLook.Of(_t.spec, _T));
        // A tracked kind (her running gear: scripts/TrackGear.cs): road wheels and track plates drawn as
        // instances; her wheels' holders below are kept, unseen, for where each road wheel is.
        bool tracked = _T.track != null && TrackGear.Exported(_t.spec);
        if (tracked)
        {
            _r.track = new TrackGear(_t.spec, _T);
            _body.AddChild(_track.Root);
        }
        // Parts of her that turn as her state says (a spade anchor: scripts/Movers.cs).
        if (Movers.Any(path)) _r.movers = new Movers(model, path, _body);
        for (int i = 0; i < _t.wheels.Count; i++)
        {
            var holder = new Node3D { Name = $"Wheel{i}" };
            var tyre = new MeshInstance3D { Mesh = wheel.Mesh, Name = "Tyre", Visible = !tracked };
            holder.AddChild(tyre);
            _body.AddChild(holder);
            _holders.Add(holder);
            _tyres.Add(tyre);
            _r.looks.Add(tracked ? null : new TyreLook(tyre, wheel.Mesh, i));
            _spin.Add(0);
            _squash.Add(1 - _t.wheels[i].pressure);
            _footLoad.Add(0);
        }
        wheel.Free();
        BuildControls(model);
        // What moves on her beyond these: a cab that tips, a crane, the hook; her dials; her cab light.
        _r.parts = new TruckParts(model, _body, path, _T);
        _parts.TakeIntoCab(_controls);
        _r.dials = new Dials(model, _parts, _T);
        // Her dash GPS (scripts/GpsUnit.cs), on a whole place with its chart: in her cab at her works' place.
        if (_c.Place != null && Godot.FileAccess.FileExists($"res://data/places/{_c.Place.Id}/gps.json") && _T.trailer == null)
        {
            var w = System.Text.Json.JsonDocument.Parse(Godot.FileAccess.GetFileAsString($"res://data/sim/vehicles/{_t.spec}.json")).RootElement.GetProperty("works").GetProperty("cab");
            var mp = w.GetProperty("map");
            float lettering = w.TryGetProperty("lettering", out var lt) ? (float)lt.GetDouble() : 1;
            var dtb = TruckParts.Read(path).DesignToBody;
            var parent = _parts.Cab ?? _body;
            _r.gps = new GpsUnit(_c.Place, parent, _parts.InCabFrame(Transform3D.Identity), new Vector3((float)mp[0].GetDouble(), (float)mp[1].GetDouble(), (float)mp[2].GetDouble()), lettering, dtb, gpsScreen, FromControl);
            _controls.AddRange(_gps.Buttons);
        }
        // Her CB set (scripts/CabRadio.cs).
        if (_T.trailer == null)
        {
            using var doc = System.Text.Json.JsonDocument.Parse(Godot.FileAccess.GetFileAsString($"res://data/sim/vehicles/{_t.spec}.json"));
            _r.cb = new CabRadio(doc.RootElement.GetProperty("works").GetProperty("cab"), _T.driverEye, TruckParts.Read(path).DesignToBody, _parts.Cab ?? _body, _parts.InCabFrame, _controls, FromControl);
            _controls.AddRange(_cb.Keys);
        }
        if (drum is { } d)
        {
            // (A tipping cab's pieces come out in her cab's own frame, as the drum's middle is then.)
            var at = new Transform3D(Basis.Identity, d.at);
            _r.compass = d.inCab && _parts.Cab != null ? new CabCompass(_parts.Cab, at, d.radius, d.height) : new CabCompass(_body, at, d.radius, d.height);
        }
        _r.cabLamp = new CabLamp(_parts, _controls.Find(c => c.Id == "dome")?.Mesh ?? "");
        Draw(1, 0);
    }

    /// <summary>Her cab's controls: each one's moving part merged into one mesh of its own (one draw call each), on her body.</summary>
    void BuildControls(PackedScene model)
    {
        var src = model.Instantiate<Node3D>();
        foreach (var d in ControlsData(_t.spec))
        {
            string pre = $"{d.mesh}_";
            var mesh = TruckMerge.Merge(src, n => n.Name.ToString().StartsWith(pre));
            mesh.Name = "mesh";
            if (mesh.Mesh is ArrayMesh am && am.GetSurfaceCount() == 0) { mesh.Free(); mesh = null; }
            var c = Control.Make(d, _body, mesh);
            if (c == null) continue;
            c.Emit = FromControl;
            _controls.Add(c);
        }
        src.Free();
        _r.hands = new CabHands(_controls, _r.root, _s);
        _hands.Pulse = (h, i, sec) => { if (h >= 0 && _p.Xr) (h == 0 ? _p.Left : _p.Right).TriggerHapticPulse("haptic", 0, i, sec, 0); };
        _r.bay = new EngineBay(model, _body, ControlsPathOf(_t.spec), _r.root, _s, FromControl);
        _bay.Hands.Pulse = _hands.Pulse;
        _r.hook = new HookHands(_sim, _t, _r.root, ME, (x, z) => _c.HeightAt(x, z), SayLine);
        if (RotatorRig.For(_T) && _bay.Controls.Find(c => c.Channel == "legsOut") is Control legs) _r.remote = new RotatorRemote(_sim, _t, _body, legs.Root.Position, _p, SayLine);
    }

    /// <summary>What your own hands have, whichever truck you are at: the tools, the kit, his card, your maps; and the marks on the screen.</summary>
    void BuildHands()
    {
        // The tools and supplies on a mat on the ground at her left, by her nose (in the barn: on its bench, BenchHomes).
        var matAt = W(Vehicle.DesignToWorld(_t, new[] { -1.75, 0, -2.2 }));
        matAt.Y = _c.HeightAt(matAt.X, matAt.Z);
        var fwd = W(Vehicle.DesignToWorld(_t, new[] { 0.0, 0, -1 })) - W(Vehicle.DesignToWorld(_t, new[] { 0.0, 0, 0 }));
        // Every part that comes off her, in your hands (scripts/PartHands.cs); their bolts are worked by the toolkit's spanner.
        _partHands = new PartHands(_sim, this, ME, (x, z) => _c.HeightAt(x, z), DesignOf, SayPart) { Leave = at => _bay.Controls.Exists(c => c.Kind == Control.Kinds.Grab && c.Enabled && c.DistanceTo(at) < 0.09) };
        _partHands.At(_t);
        _tools = new Toolkit(_sim, _bay, ME, this, matAt, MathF.Atan2(-fwd.X, -fwd.Z), SayPart, DesignOf, (x, z) => _c.HeightAt(x, z), BenchHomes) { Parts = _partHands, Pulse = (h, i, s) => _hands.Pulse(h, i, s) };
        _strap = new StrapHands(_sim, FIRST, this, ME, DesignOf, (x, z) => _c.HeightAt(x, z), SayAll);
        _strap.Feet(() => _p.Eye.GlobalPosition);
        _rope = new RopeHands(_sim, this, ME, DesignOf, (x, z) => _c.HeightAt(x, z), SayAll);
        _rope.Feet(() => _p.Eye.GlobalPosition);
        _anchor = new AnchorHands(_sim, this, ME, DesignOf, (x, z) => _c.HeightAt(x, z), SayAll);
        _anchor.Feet(() => _p.Eye.GlobalPosition);
        _shovel = new ShovelHands(_sim, this, ME, DesignOf, (x, z) => _c.HeightAt(x, z), SayAll);
        _shovel.Feet(() => _p.Eye.GlobalPosition);
        _bag = new BagHands(_sim, this, ME, DesignOf, (x, z) => _c.HeightAt(x, z), SayAll);
        _bag.Feet(() => _p.Eye.GlobalPosition);
        // The old mechanic's opinion, asked for (step 4: sim/Hints.cs).
        _mechanic = new MechanicCard(this);
        // Your paper map and hand compass: M and K, or a grip over the shoulder and at the belt.
        _maps = new MapHands(this, _c.Place);
        _table = new MapTable(this, _maps, (x, z) => _c.HeightAt(x, z));
        if (!_p.Xr)
        {
            // A small ring in the middle of the screen, in the seat: what it is on lights up.
            var layer = new CanvasLayer();
            AddChild(layer);
            _reticle = new Label { Text = "◦", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visible = false };
            _reticle.AddThemeFontSizeOverride("font_size", 26);
            _reticle.AddThemeColorOverride("font_outline_color", Colors.Black);
            _reticle.AddThemeConstantOverride("outline_size", 4);
            _reticle.SetAnchorsPreset(Godot.Control.LayoutPreset.FullRect);
            layer.AddChild(_reticle);
            // A line for a moment at the top: which view you are in (the web game's `say`).
            _note = new Label { HorizontalAlignment = HorizontalAlignment.Center, Visible = false };
            _note.AddThemeFontSizeOverride("font_size", 18);
            _note.AddThemeColorOverride("font_outline_color", Colors.Black);
            _note.AddThemeConstantOverride("outline_size", 5);
            _note.SetAnchorsPreset(Godot.Control.LayoutPreset.TopWide);
            _note.OffsetTop = 70;
            layer.AddChild(_note);
            _footBehind = LoadFootBehind();
        }
        _cam = new SeatCamera((x, z) => _c.HeightAt(x, z), _s);
    }

    /// <summary>A control's value, as an intent (the wheel's also becomes where the keys and stick start from).</summary>
    void FromControl(string channel, double value)
    {
        // (The GPS's zoom buttons work your own unit, not her: scripts/GpsUnit.cs.)
        if (channel is "gpsIn" or "gpsOut") { if (value > 0) _gps?.Zoom(channel == "gpsIn" ? 1 : -1); return; }
        if (channel == "steer") { _steer = value; _steerBy = SteerBy.Hand; _steerTouched = false; }
        Say(channel, value);
    }

    // ---- controls ----

    void Say(string control, double value, double[] args = null)
    {
        _due.Add(new Intent { playerId = ME, targetId = ID, control = control, value = value, args = args });
        if (control != "steer" && control != "throttle" && control != "brake") GD.Print($"[drive] {control} {value:0.##}");
    }

    void SayAll(string control, double value, string @ref, double[] args)
    {
        _due.Add(new Intent { playerId = ME, targetId = KitTarget(control, @ref), control = control, value = value, @ref = @ref, args = args });
        GD.Print($"[drive] {control} {value:0.##} {@ref}{(args != null ? " " + string.Join(",", System.Linq.Enumerable.Select(args, a => a.ToString("0.##"))) : "")}");
    }

    /// <summary>An intent for a part: a part loaded on a truck (`part@truck`) is said to that truck; what is said every frame is not logged.</summary>
    void SayPart(string control, double value, string @ref, double[] args)
    {
        string to = ID;
        if (control == "partStow" && @ref.LastIndexOf('@') is int cut and > 0) (to, @ref) = (@ref[(cut + 1)..], @ref[..cut]);
        _due.Add(new Intent { playerId = ME, targetId = to, control = control, value = value, @ref = @ref, args = args });
        if (control is not ("standTurn" or "guide" or "wash" or "rebuild" or "restore" or "pour" or "jack" or "inflate" or "deflate" or "ether" or "cleanPoints")) GD.Print($"[drive] {control} {value:0.##} {@ref}{(args != null ? " " + string.Join(",", System.Linq.Enumerable.Select(args, a => a.ToString("0.##"))) : "")}");
    }

    /// <summary>For one of a rotator's lines (0 her first winch, as any truck's).</summary>
    void SayLine(string control, double value, string @ref, double[] args, int line)
    {
        _due.Add(new Intent { playerId = ME, targetId = ID, control = control, value = value, @ref = @ref, args = args, line = line });
        if (control != "hookAt") GD.Print($"[drive] {control} {value:0.##} {@ref}{(line > 0 ? $" line {line}" : "")}");
    }


    Vector3 W(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);

    /// <summary>Where her driver's door is (world), to get in by.</summary>
    Vector3 DoorAt() => W(Vehicle.DesignToWorld(_t, new[] { -1.4, 0, _T.driverEye[2] }));

    bool NearDoor()
    {
        var head = _p.Eye.GlobalPosition;
        var d = DoorAt();
        return new Vector2(head.X - d.X, head.Z - d.Z).Length() < 3.0f;
    }

    void Board()
    {
        if (_seated) return;
        // (Not into a seat taken, a trailer, or a cab tipped forward off her engine: the model would not take it.)
        if (SeatRefusal() is string no) { Note(no); return; }
        _seated = true;
        _bay.Hands.ReleaseAll();
        _tools.LetGoAll();
        _partHands.LetGoAll(_p.Eye.GlobalPosition, _p.Eye.GlobalBasis);
        _hook.LetGo();
        _remote?.PutBack();
        _strap.LetGo();
        _rope.LetGo();
        _anchor.LetGo(ID);
        _shovel.LetGo();
        _bag.LetGo();
        Say("board", 1);
    }

    void Leave()
    {
        if (!_seated) return;
        _seated = false;
        _hands.ReleaseAll();
        _p.MouseOnControl = false;
        Say("leave", 1);
        var at = W(Vehicle.DesignToWorld(_t, new[] { -2.0, 0, _T.driverEye[2] }));
        var f = W(Vehicle.DesignToWorld(_t, new[] { 0.0, 0, -1 })) - W(Vehicle.DesignToWorld(_t, new[] { 0.0, 0, 0 }));
        _p.StandAt(at, MathF.Atan2(-f.X, -f.Z));
    }

    /// <summary>Desktop, in the seat: the mouse on her controls (before the look and the walk see it).</summary>
    public override void _Input(InputEvent e)
    {
        if (!_p.Xr && !_seated && Input.MouseMode == Input.MouseModeEnum.Captured) { FootInput(e); return; }
        if (!_p.Xr && _seated && Input.MouseMode == Input.MouseModeEnum.Captured && e is InputEventMouseButton wz && wz.Pressed && (wz.ButtonIndex == MouseButton.WheelUp || wz.ButtonIndex == MouseButton.WheelDown))
        {
            // The mouse wheel in the seat: the view from behind nearer or further; round her and the fly-past, their zoom.
            float sign = wz.ButtonIndex == MouseButton.WheelDown ? 1 : -1;
            if (_seatBehind) ZoomBehind(sign * 0.12f);
            else if (_cam.View != SeatCamera.Views.Inside) _cam.ZoomBy(-sign, _s.F("seatCamWheel", 0.15f));
            GetViewport().SetInputAsHandled();
            return;
        }
        if (_p.Xr || !_seated || Outside || Input.MouseMode != Input.MouseModeEnum.Captured) return;
        if (e is InputEventMouseMotion mm && _hands.DeskHeld != null && !Input.IsMouseButtonPressed(MouseButton.Right))
        {
            _hands.DeskNudge(mm.Relative.X, mm.Relative.Y);
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left) SeatClick(mb.Pressed);
        else if (Keys.Hit(e, "putDown"))
        {
            _hands.DeskLetGo();
            _p.MouseOnControl = false;
        }
        // (A key's press as a step for the control in hand, from its own event, so a quick tap still counts.)
        if (Keys.Hit(e, "forward")) _keyStep.Y++;
        if (Keys.Hit(e, "back")) _keyStep.Y--;
        if (Keys.Hit(e, "right")) _keyStep.X++;
        if (Keys.Hit(e, "left")) _keyStep.X--;
    }
    Vector2I _keyStep;

    /// <summary>Desktop, in the seat: the left click (or a controller's A) on what the ring is on.</summary>
    void SeatClick(bool down)
    {
        if (down) _hands.DeskDown(); else _hands.DeskUp();
        _p.MouseOnControl = _hands.DeskHeld != null;
    }

    /// <summary>Desktop, on foot: the left click, E or a controller's A. True if something took it.</summary>
    bool FootClick(bool down)
    {
        // (A thing in hand is used where you look; else the hand goes on what the ring is on.)
        // (A plank carried is laid where you look; empty-handed, the rack or a laid plank looked at: scripts/BarnKit.cs.)
        // (The winch hook carried takes the click: round a tree, or down: scripts/HookHands.cs.)
        if (_hook.Busy) { if (down) _hook.DeskClick(); return true; }
        // (Your map table's buttons looked at: scripts/MapTable.cs.)
        if (down && _table.DeskClick(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z)) return true;
        // (The strap carried: round a tree, or down: scripts/StrapHands.cs.)
        if (_strap.Busy) { if (down) _strap.DeskClick(); return true; }
        // (The kinetic rope carried: an end on a tow hook, or down: scripts/RopeHands.cs.)
        if (_rope.Busy) { if (down) _rope.DeskClick(); return true; }
        // (The ground anchor carried: laid where you look: scripts/AnchorHands.cs.)
        if (_anchor.Busy) { if (down) _anchor.DeskClick(); return true; }
        // (The shovel carried: a spadeful out where you look, or thrown there: scripts/ShovelHands.cs.)
        if (_shovel.Busy) { if (down) _shovel.DeskClick(); return true; }
        // (The lifting bag carried, or its hose: scripts/BagHands.cs.)
        if (_bag.Busy) { if (down) _bag.DeskClick(); return true; }
        // (A part in hand, or a loose one looked straight at, before the kit that hangs about it.)
        if (down && !_tools.Holding && Barn.I?.Carrying != true && (_partHands.Holding || _partHands.DeskAimed) && _partHands.DeskClick(_p.Eye.GlobalPosition, _p.Eye.GlobalBasis)) return true;
        if (down && Barn.I != null && (Barn.I.Carrying || !_tools.Holding) && Barn.I.KitClick()) return true;
        if (Barn.I != null && Barn.I.Carrying) return true;
        if (_tools.DeskButton(down)) return true;
        // (A part in hand goes on or down; a loose part looked at is taken: scripts/PartHands.cs.)
        if (down && _partHands.DeskClick(_p.Eye.GlobalPosition, _p.Eye.GlobalBasis)) return true;
        // (The barn's light switch, looked at within reach: scripts/Barn.cs.)
        if (down && Barn.I != null && Barn.I.DeskUse()) return true;
        // (The barn's radio looked at: switched: scripts/BarnRadio.cs.)
        if (down && _rumours?.Barn?.Aimed == true) { _rumours.SwitchBarn(); return true; }
        // (Her winch hook looked at: taken in hand. Her strap, or one rigged or lying: taken.)
        if (down && _remote?.DeskClick() == true) return true;
        if (down && _hook.DeskClick()) return true;
        if (down && _strap.DeskClick()) return true;
        if (down && _rope.DeskClick()) return true;
        if (down && _anchor.DeskClick()) return true;
        if (down && _shovel.DeskClick()) return true;
        if (down && _bag.DeskClick()) return true;
        if (down) return _bay.Hands.DeskDown();
        _partHands.DeskUp();
        _bay.Hands.DeskUp();
        return false;
    }

    /// <summary>Desktop, on foot: a click on what is under the ring in her engine bay (a panel, a cap, the tap pressed; a hand put on a lever or the dipstick, which then works by itself until another click or Q).</summary>
    void FootInput(InputEvent e)
    {
        var h = _bay.Hands;
        if (e is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Left)
        {
            if (FootClick(mb.Pressed)) GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventMouseButton w && w.Pressed && (w.ButtonIndex == MouseButton.WheelUp || w.ButtonIndex == MouseButton.WheelDown))
        {
            // The mouse wheel: the view from behind nearer or further; else each thing from the mat in turn (the web game's hot bar).
            if (_footBehind) ZoomBehind(w.ButtonIndex == MouseButton.WheelDown ? 0.12f : -0.12f);
            // (Looking at your map table: it zooms about where you look.)
            else if (_table.DeskWheel(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z, w.ButtonIndex == MouseButton.WheelUp ? 1 : -1)) { }
            else _tools.Step(w.ButtonIndex == MouseButton.WheelDown ? 1 : -1);
            GetViewport().SetInputAsHandled();
        }
        else if (e is InputEventKey k && !k.Echo)
        {
            // E: use, as the left click (held: pour).
            if (Keys.Hit(e, "use")) { FootClick(true); GetViewport().SetInputAsHandled(); return; }
            if (e.IsActionReleased("k_use")) { FootClick(false); GetViewport().SetInputAsHandled(); return; }
            if (!k.Pressed) return;
            if (Keys.Hit(e, "turnPart") && _partHands.DeskTurn(k.ShiftPressed)) { GetViewport().SetInputAsHandled(); return; }
            if (_tools.DeskKey(e, _p.Eye)) { GetViewport().SetInputAsHandled(); return; }
            if (Keys.Hit(e, "hint")) { _mechanic.Toggle(_p.Eye); GetViewport().SetInputAsHandled(); return; }
            if (Keys.Hit(e, "putDown")) { if (_hook.DeskPutDown() || _strap.DeskPutDown(_p.Eye.GlobalPosition) || _rope.DeskPutDown(_p.Eye.GlobalPosition) || _anchor.DeskPutDown(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z) || _shovel.DeskPutDown(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z) || _bag.DeskPutDown(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z)) return; if (_partHands.DeskPutDown(_p.Eye.GlobalPosition, _p.Eye.GlobalBasis)) return; if (Barn.I != null && (Barn.I.CraneLetGo() || Barn.I.KitLetGo())) return; if (_remote?.PutBack() == true) return; h.DeskLetGo(); }
        }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (_p.Xr || e is not InputEventKey k || !k.Pressed || k.Echo) return;
        if (Keys.Hit(e, "map")) { if (!_maps.ToggleMap()) Note("This map has no printed sheet yet"); return; }
        if (Keys.Hit(e, "notebook")) { if (_rumours != null) _rumours.Book.Toggle(); else Note("No word of old trucks on this map"); return; }
        if (!_seated && Keys.Hit(e, "compass")) { _maps.ToggleCompass(); return; }
        if (!_seated && Keys.Hit(e, "plan")) { if (_table.Out) _table.RollUp(); else if (_table.Lay(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z)) _maps.PutAwayMap(); else Note("This map has no printed sheet yet"); return; }
        if (Keys.Hit(e, "board")) { if (_seated) { _hands.ReleaseAll(); Leave(); } else if (NearDoor()) Board(); return; }
        if (!_seated) { if (Keys.Hit(e, "view")) FootView(); return; }
        foreach (var a in SEAT_KEYS) if (Keys.Hit(e, a)) SeatDo(a);
    }

    /// <summary>The one-key shortcuts for the cab (each is also a lever or switch you can click), the web game's.</summary>
    static readonly string[] SEAT_KEYS = { "master", "handbrake", "gearUp", "gearDown", "range", "fourWD", "diffLock", "stop", "lights", "handThrottleUp", "handThrottleDown", "lookAhead", "view" };

    /// <summary>A shortcut for the cab, from a key or a controller's button.</summary>
    void SeatDo(string action)
    {
        switch (action)
        {
            case "master": Say("master", _t.master ? 0 : 1); break;
            case "handbrake": Say("handbrake", _t.handbrake ? 0 : 1); break;
            case "gearUp": case "gearDown":
            {
                // R, N, then her own box's gears.
                int n = _T.gearbox.gears.Length;
                var order = new List<int> { -1 };
                for (int i = 0; i < n - 1; i++) order.Add(i);
                int at = order.IndexOf(_t.gear);
                int g = order[Math.Clamp((at < 0 ? 1 : at) + (action == "gearUp" ? 1 : -1), 0, order.Count - 1)];
                if (g != _t.gear) Say("gear", g);
                break;
            }
            case "range": Say("range", _t.range >= 1 ? 0 : 1); break;
            case "fourWD": Say("fourWD", _t.fourWD ? 0 : 1); break;
            case "diffLock": Say("diffLock", _t.diffLock ? 0 : 1); break;
            case "stop": Say("stop", _t.stop ? 0 : 1); break;
            case "lights": Say("lights", _t.lights ? 0 : 1); break;
            case "handThrottleUp": Say("handThrottle", Math.Min(1, _t.handThrottle + 0.25)); break;
            case "handThrottleDown": Say("handThrottle", Math.Max(0, _t.handThrottle - 0.25)); break;
            case "lookAhead": if (_cam.View == SeatCamera.Views.Inside) _p.LookAhead(); break;
            case "view":
                // V in the seat: the cab or from behind her (a controller's View goes round all four: SeatView).
                _seatBehind = !_seatBehind;
                _cam.Reset();
                Note(_seatBehind ? "The view from behind (V: back to the cab; mouse wheel: nearer, further)" : "In the cab");
                break;
        }
    }

    readonly Dictionary<string, bool> _was = new();

    /// <summary>A headset button pressed this frame (not held from before).</summary>
    bool Pressed(XRController3D c, string button)
    {
        string key = c.Name + button;
        bool down = FakeButtons != null ? FakeButtons.Contains(key) : c.IsButtonPressed(button);
        bool was = _was.TryGetValue(key, out var w) && w;
        _was[key] = down;
        return down && !was;
    }

    void Controls(double dt)
    {
        double throttle = 0, brake = 0;
        if (BoardCheck) RunBoardCheck();
        if (Auto) { AutoDrive(); return; }
        if (HandCheck) { RunHandCheck(); return; }
        if (DeskCheck) RunDeskCheck();
        if (FootCheck) { RunFootCheck(); FootAim(dt); return; }
        if (HookCheck) { RunHookCheck(); FootAim(dt); return; }
        if (KitCheck) { RunKitCheck(); FootAim(dt); return; }
        if (StrapCheck) { RunStrapCheck(); FootAim(dt); return; }
        if (AnchorCheck) { RunAnchorCheck(); FootAim(dt); return; }
        if (RopeCheck) { RunRopeCheck(); FootAim(dt); return; }
        if (ShovelCheck) { RunShovelCheck(); FootAim(dt); return; }
        if (BagCheck) { RunBagCheck(); FootAim(dt); return; }
        if (RumourCheck) { RunRumourCheck(); if (!_seated) FootAim(dt); else DeskAim(); return; }
        if (JobCheck) { RunJobCheck(); if (!_seated) FootAim(dt); else DeskAim(); return; }
        if (RotatorCheck) { RunRotatorCheck(); FootAim(dt); return; }
        if (CraneCheck) { RunCraneCheck(); FootAim(dt); return; }
        if (ToolCheck) { RunToolCheck(dt); FootAim(dt); return; }
        if (PartCheck) { RunPartCheck(dt); if (_sim.time >= 12.9) FootAim(dt); return; }
        if (RestoreCheck != null) RunRestoreCheck();
        if (InputCheck) RunInputCheck();
        if (SeatCheck) RunSeatCheck();
        if (_p.Xr)
        {
            // Y or X: in by her door, out from the seat.
            // (Not while the in-game menu is up: its board takes Y as "back".)
            // (X not while the left hand holds a control whose thumb button it is: a car handbrake's release.)
            bool xFree = _hands?.HeldBy(0)?.UsesThumb != true;
            bool inOut = (Pressed(_p.Left, "by_button") | (Pressed(_p.Left, "ax_button") && xFree)) && (Barn.I?.PendantHand ?? -1) != 0 && _remote?.Hand != 0 && !MenuReturn.Open;
            if (inOut) { if (_seated) Leave(); else if (NearDoor()) Board(); }
            // Right B: ask the old mechanic (again: put his card away).
            if (Pressed(_p.Right, "by_button") && (Barn.I?.PendantHand ?? -1) != 1 && _remote?.Hand != 1) _mechanic.Toggle(_p.Eye);   // (not while that hand works the crane's pendant: its B winds up)
            var frames = new CabHands.Frame[2];
            for (int h = 0; h < 2; h++)
            {
                var aim = h == 0 ? _p.Left : _p.Right;
                frames[h] = new CabHands.Frame
                {
                    Tracked = aim.GetIsActive() && !MenuReturn.Open,   // (the in-game menu takes the hands while it is up)
                    Grip = _p.GripAt(h),
                    RayOrigin = aim.GlobalPosition,
                    RayDir = -aim.GlobalBasis.Z.Normalized(),
                    GripDown = aim.GetFloat("grip") > 0.6f,
                    Trigger = aim.GetFloat("trigger"),
                    TriggerDown = aim.GetFloat("trigger") > 0.6f,
                    Thumb = aim.IsButtonPressed("ax_button"),
                };
            }
            // A grip over the shoulder takes your map, at the belt your compass: that hand is theirs while held.
            {
                // (In the seat, not by a hand on or near her controls: her handbrake and gear stick sit by your belt.)
                var grips = new[] { _p.GripAt(0), _p.GripAt(1) };
                var beltBlocked = new bool[2];
                if (_seated) for (int h = 0; h < 2; h++) beltBlocked[h] = _hands.HeldBy(h) != null || _hands.InReach(grips[h]);
                var mh = _maps.UpdateXR(_p.Eye, grips, new[] { frames[0].Tracked && frames[0].GripDown, frames[1].Tracked && frames[1].GripDown }, beltBlocked);
                for (int h = 0; h < 2; h++) if (mh[h]) frames[h] = new CabHands.Frame { Tracked = false };
                // (At the breast pocket, your notebook; a trigger at the barn radio's lever: scripts/RumourWorld.cs.)
                if (_rumours != null)
                {
                    var nb = _rumours.Book.UpdateXR(_p.Eye, new[] { _p.GripAt(0), _p.GripAt(1) }, new[] { frames[0].Tracked && frames[0].GripDown, frames[1].Tracked && frames[1].GripDown }, new[] { frames[0].TriggerDown, frames[1].TriggerDown });
                    for (int h = 0; h < 2; h++) if (nb[h]) frames[h] = new CabHands.Frame { Tracked = false };
                    if (!_seated && _rumours.Barn != null)
                        for (int h = 0; h < 2; h++) if (_rumours.Barn.Hand(h, _p.GripAt(h), frames[h].Tracked && frames[h].TriggerDown)) _rumours.SwitchBarn();
                }
                // (The map in hand laid out as a table by its trigger; the table's buttons and its sheet dragged: scripts/MapTable.cs.)
                if (!_seated)
                {
                    bool L = _p.Left.GetIsActive() && !MenuReturn.Open, R = _p.Right.GetIsActive() && !MenuReturn.Open;
                    var tb = _table.UpdateXR(_p.Eye, new[] { _p.GripAt(0), _p.GripAt(1) }, new[] { L, R },
                        new[] { _p.Left.GetFloat("grip") > 0.6f, _p.Right.GetFloat("grip") > 0.6f },
                        new[] { _p.Left.GetFloat("trigger") > 0.6f, _p.Right.GetFloat("trigger") > 0.6f });
                    for (int h = 0; h < 2; h++) if (tb[h]) frames[h] = new CabHands.Frame { Tracked = false };
                }
            }
            // On foot: her engine bay's hands (the stick walks, as before).
            if (!_seated)
            {
                // A hand with a tool or a can in it is the toolkit's; the other works her engine bay.
                // (A hand holding the crane's pendant is the crane's: scripts/BarnCrane.cs.)
                int pend = Barn.I?.PendantHand ?? -1;
                if (pend is 0 or 1) frames[pend] = new CabHands.Frame { Tracked = false };
                // (A plank off the barn's rack, carried or laid: scripts/BarnKit.cs. Not by a hand holding a tool.)
                if (Barn.I != null)
                {
                    var kf = (CabHands.Frame[])frames.Clone();
                    for (int h = 0; h < 2; h++) if (_tools.Held(h) != null) kf[h] = new CabHands.Frame { Tracked = false };
                    var kit = Barn.I.UpdateKitXR(kf, HandBases());
                    for (int h = 0; h < 2; h++) if (kit[h]) frames[h] = new CabHands.Frame { Tracked = false };
                }
                // (Her winch hook, taken by a grip or trigger by it, carried while held: scripts/HookHands.cs. Not by a hand holding a tool.)
                {
                    var hf = (CabHands.Frame[])frames.Clone();
                    for (int h = 0; h < 2; h++) if (_tools.Held(h) != null) hf[h] = new CabHands.Frame { Tracked = false };
                    if (_remote != null)
                    {
                        var rm = _remote.UpdateXR(hf);
                        for (int h = 0; h < 2; h++) if (rm[h]) { frames[h] = new CabHands.Frame { Tracked = false }; hf[h] = frames[h]; }
                    }
                    var hk = _hook.UpdateXR(hf);
                    for (int h = 0; h < 2; h++) if (hk[h]) { frames[h] = new CabHands.Frame { Tracked = false }; hf[h] = frames[h]; }
                    var st = _strap.UpdateXR(hf);
                    for (int h = 0; h < 2; h++) if (st[h]) { frames[h] = new CabHands.Frame { Tracked = false }; hf[h] = frames[h]; }
                    var rp = _rope.UpdateXR(hf);
                    for (int h = 0; h < 2; h++) if (rp[h]) { frames[h] = new CabHands.Frame { Tracked = false }; hf[h] = frames[h]; }
                    var an = _anchor.UpdateXR(hf, _p.Eye.GlobalPosition);
                    for (int h = 0; h < 2; h++) if (an[h]) { frames[h] = new CabHands.Frame { Tracked = false }; hf[h] = frames[h]; }
                    var sv = _shovel.UpdateXR(hf, HandBases());
                    for (int h = 0; h < 2; h++) if (sv[h]) { frames[h] = new CabHands.Frame { Tracked = false }; hf[h] = frames[h]; }
                    var bg = _bag.UpdateXR(hf);
                    for (int h = 0; h < 2; h++) if (bg[h]) frames[h] = new CabHands.Frame { Tracked = false };
                }
                var mine = _tools.UpdateXR(frames, HandBases(), _t, dt, _p.Eye, Pressed(_p.Right, "ax_button") && (Barn.I?.PendantHand ?? -1) != 1 && _remote?.Hand != 1);
                for (int h = 0; h < 2; h++) if (mine[h]) frames[h] = new CabHands.Frame { Tracked = false };
                // (An empty hand on a loose part of hers, or one lying, is the parts'.)
                var parts = _partHands.UpdateXR(frames, HandBases());
                for (int h = 0; h < 2; h++) if (parts[h]) frames[h] = new CabHands.Frame { Tracked = false };
                _bay.Hands.UpdateXR(frames);
                // The seat's own buttons are read on foot too, so each press is seen once. (They were
                // forgotten here every frame, so Y still held a moment after getting out counted as a
                // new press and put you straight back in: you could not get out.)
                Pressed(_p.Left, "primary_click");
                return;
            }
            // The pointer is for a truck standing or crawling: under way the triggers are only pedals.
            _hands.RayOn = Math.Abs(_t.speed) < _s.F("raySeatSpeed", 1.5f);
            _hands.UpdateXR(frames);
            // The triggers are the pedals (right accelerates, left brakes), unless that hand is on a switch or button.
            double Pedal(int h) => frames[h].Tracked && _hands.OnControl(h)?.Kind != Control.Kinds.Press && frames[h].Trigger >= 0.05f ? frames[h].Trigger : 0;
            throttle = Pedal(1);
            brake = Pedal(0);
            // The right stick steers, where it is held is where the wheel is; let go, it comes back. Not while a hand is on the wheel.
            bool wheelInHand = _hands.HeldBy(0) is SteeringWheel || _hands.HeldBy(1) is SteeringWheel;
            float sx = wheelInHand ? 0 : _p.Right.GetVector2("primary").X;
            float dead = _s.F("stickDeadzone", 0.15f);
            if (Math.Abs(sx) > dead)
            {
                _steer = Math.Sign(sx) * Math.Pow((Math.Abs(sx) - dead) / (1 - dead), _s.F("stickSteerCurve", 1.7f));
                _steerBy = SteerBy.Stick;
                _stickSteered = true;
            }
            else if (_stickSteered) { _steer = 0; _stickSteered = false; }
            // The left stick aside turns you a step in the seat; its click puts you back on her driver's eyes.
            float lx = _p.Left.GetVector2("primary").X;
            if (Math.Abs(lx) < 0.3f) _snapReady = true;
            else if (_snapReady && Math.Abs(lx) > 0.6f) { _snapReady = false; _p.SeatSnap(Math.Sign(lx)); }
            if (Pressed(_p.Left, "primary_click")) _p.Recentre();
            // A: the handbrake, the lever most reached for.
            // (Not while that hand holds a control whose thumb button it is: a car handbrake's release.)
            if (Pressed(_p.Right, "ax_button") && _hands.HeldBy(1)?.UsesThumb != true) Say("handbrake", _t.handbrake ? 0 : 1);
            if (throttle != _t.throttle) Say("throttle", throttle);
            if (brake != _t.brake) Say("brake", brake);
            if (_steerBy != SteerBy.Hand && Math.Abs(_steer - _t.steer) > 0.002) Say("steer", _steer);
            Feel(dt);
            LogButtons();
            return;
        }
        else
        {
            if (!_seated) { FootPad(); FootAim(dt); return; }
            DeskDrive(dt);
        }
    }

    // ---- desktop: keys and a controller, as the web game (App.driveFromSeat, core/keybindings.ts, player/gamepad.ts) ----

    /// <summary>Desktop driving: the accelerator as ramped by W (or RT), the brake, the wheel as the keys or the stick have it.</summary>
    double _deskThrottle;
    /// <summary>The keys or the stick have the wheel (it eases back when they let go); else it is where a hand or the model left it.</summary>
    bool _steerTouched;
    int _keyWinch;
    /// <summary>When a controller's Y went down to get out of a moving truck (s; -1 none).</summary>
    double _padExitAt = -1;
    double _clockS;

    void DeskDrive(double dt)
    {
        _clockS += dt;
        var pad = Pad.I;
        bool padOn = pad != null && pad.Active;
        var held = _hands.DeskHeld;
        var taken = held?.KeyAxes ?? (false, false);
        float Ax(string pos, string neg) => (Keys.Down(pos) ? 1 : 0) - (Keys.Down(neg) ? 1 : 0);
        var move = new Vector2(Ax("right", "left"), Ax("forward", "back"));
        // (A hand put on a lever with the controller's A: the left stick then works the lever, as W A S D do.)
        if (held != null && padOn) move = (move + pad.Stick(true)).Clamp(-Vector2.One, Vector2.One);
        held?.KeyWork(move, _keyStep, dt);
        _keyStep = Vector2I.Zero;

        // The wheel: A / D turn it at a rate, and it eases back when let go; the stick is the wheel itself.
        double steerKeys = taken.x ? 0 : move.X;
        double stick = taken.x || !padOn ? 0 : pad.Stick(true).X;
        if (stick != 0)
        {
            _steerTouched = true;
            _steer = Math.Sign(stick) * Math.Pow(Math.Abs(stick), _s.F("padSteerCurve", 1.7f));
        }
        else if (steerKeys != 0)
        {
            _steerTouched = true;
            _steer = Math.Clamp(_steer + steerKeys * _s.F("keySteerRate", 1.1f) * dt, -1, 1);
        }
        else if (_steerTouched && !taken.x)
        {
            _steer += (0 - _steer) * Math.Min(1, dt * 2.5);
            if (Math.Abs(_steer) < 0.005) { _steer = 0; Say("steer", 0); _steerTouched = false; }
        }
        if (_steerTouched) _steerBy = SteerBy.Keys;
        // The pedals: W ramps the accelerator down, S is the foot brake; the controller's triggers are the pedals themselves.
        bool go = !taken.y && move.Y > 0, stopping = !taken.y && move.Y < 0;
        _deskThrottle = go ? Math.Min(1, _deskThrottle + _s.F("pedalRate", 2.5f) * dt) : 0;
        float dead = _s.F("padTriggerDead", 0.06f);
        // (While the right stick is held in, in a view from outside, the triggers zoom its camera.)
        bool zooming = padOn && _cam.View != SeatCamera.Views.Inside && pad.Down(Pad.Btn.Rs);
        double Trig(Pad.Btn b) => padOn && !zooming && pad.Value(b) > dead ? pad.Value(b) : 0;
        double throttle = Math.Max(_deskThrottle, Trig(Pad.Btn.Rt));
        double brake = Math.Max(stopping ? 1 : 0, Trig(Pad.Btn.Lt));
        if (throttle != _t.throttle) Say("throttle", throttle);
        if (brake != _t.brake) Say("brake", brake);
        if (_steerTouched && Math.Abs(_steer - _t.steer) > 0.002) Say("steer", _steer);

        if (padOn)
        {
            // The driving games' layout (the web game's PAD_SEAT): B handbrake, RB / LB tap the gears,
            // the D-pad the transfer box's levers, View the camera, RS click look ahead, Menu this help.
            if (pad.Pressed(Pad.Btn.B)) SeatDo("handbrake");
            if (pad.Pressed(Pad.Btn.Rb)) SeatDo("gearUp");
            if (pad.Pressed(Pad.Btn.Lb)) SeatDo("gearDown");
            if (pad.Pressed(Pad.Btn.Up)) SeatDo("range");
            if (pad.Pressed(Pad.Btn.Left)) SeatDo("fourWD");
            if (pad.Pressed(Pad.Btn.Right)) SeatDo("diffLock");
            if (pad.Pressed(Pad.Btn.Rs)) SeatDo("lookAhead");
            if (pad.Pressed(Pad.Btn.Back)) SeatView();
            if (pad.Pressed(Pad.Btn.Start) && !pad.Down(Pad.Btn.Back)) Help.I?.Toggle();
            // LB held, the second set: the master switch, the lamps, the stop knob, the hand throttle.
            if (pad.Combo(Pad.Btn.B)) SeatDo("master");
            if (pad.Combo(Pad.Btn.X)) SeatDo("lights");
            if (pad.Combo(Pad.Btn.Y)) SeatDo("stop");
            if (pad.Combo(Pad.Btn.Up)) SeatDo("handThrottleUp");
            if (pad.Combo(Pad.Btn.Down)) SeatDo("handThrottleDown");
            // A: press what the ring is on, as the left click.
            if (pad.Pressed(Pad.Btn.A)) SeatClick(true);
            if (pad.Released(Pad.Btn.A)) SeatClick(false);
            // Y: let go of a lever first, then out; moving, held for a moment (a brushed Y threw him out: web, owner 28 Nov 2026).
            if (pad.Pressed(Pad.Btn.Y))
            {
                if (_hands.DeskHeld != null) { _hands.DeskLetGo(); _p.MouseOnControl = false; _padExitAt = -1; }
                else if (Math.Abs(_t.speed) < _s.F("padExitSpeed", 1.5f)) { Leave(); return; }
                else _padExitAt = _clockS;
            }
            if (_padExitAt >= 0 && !pad.Down(Pad.Btn.Y)) _padExitAt = -1;
            if (_padExitAt >= 0 && _clockS - _padExitAt >= _s.F("padExitHold", 0.5f)) { _padExitAt = -1; Leave(); return; }
        }
        // Held: the starter (E, or LB + A), the winch (Z / X, or X / D-pad down).
        bool starter = Keys.Down("starter") || (padOn && pad.ComboDown(Pad.Btn.A));
        if (starter != _keyStarter) { _keyStarter = starter; Say("starter", starter ? 1 : 0); }
        int winch = ((Keys.Down("winchIn") || (padOn && pad.Down(Pad.Btn.X))) ? 1 : 0) - ((Keys.Down("winchOut") || (padOn && pad.Down(Pad.Btn.Down))) ? 1 : 0);
        if (winch != _keyWinch) { _keyWinch = winch; Say("winch", winch); }
        DeskAim();
    }

    /// <summary>Desktop on foot, a controller (the web game's): A use, Y in, B put back, RB / LB the mat's things in turn, D-pad up this help.</summary>
    void FootPad()
    {
        var pad = Pad.I;
        if (pad == null || !pad.Active || Input.MouseMode != Input.MouseModeEnum.Captured) return;
        if (pad.Pressed(Pad.Btn.A)) FootClick(true);
        if (pad.Released(Pad.Btn.A)) FootClick(false);
        if (pad.Pressed(Pad.Btn.Y) && NearDoor()) Board();
        if (pad.Pressed(Pad.Btn.B)) { if (!_hook.DeskPutDown() && !_strap.DeskPutDown(_p.Eye.GlobalPosition) && !_rope.DeskPutDown(_p.Eye.GlobalPosition) && !_anchor.DeskPutDown(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z) && !_shovel.DeskPutDown(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z) && !_bag.DeskPutDown(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z) && !_tools.PutBack() && !_partHands.DeskPutDown(_p.Eye.GlobalPosition, _p.Eye.GlobalBasis) && _remote?.PutBack() != true) _bay.Hands.DeskLetGo(); }
        int step = (pad.Pressed(Pad.Btn.Rb) ? 1 : 0) - (pad.Pressed(Pad.Btn.Lb) ? 1 : 0);
        if (step != 0) _tools.Step(step);
        bool remote = _remote?.Held == true;   // (its D-pad is then the boom's)
        if (pad.Pressed(Pad.Btn.Up) && !remote) Help.I?.Toggle();
        if (pad.Pressed(Pad.Btn.Down) && !remote) _mechanic.Toggle(_p.Eye);
        if (pad.Pressed(Pad.Btn.Back)) FootView();
    }

    bool _snapReady = true;

    /// <summary>The headset's hands' turns (their grips), for a thing held in them.</summary>
    Basis[] HandBases() => _p.Xr && _p.LeftGrip != null ? new[] { _p.LeftGrip.GlobalBasis, _p.RightGrip.GlobalBasis } : new[] { Basis.Identity, Basis.Identity };

    /// <summary>Desktop, on foot: what in her engine bay the middle of the screen is on, the ring that shows it, and a lever worked by the hand on it.</summary>
    void FootAim(double dt)
    {
        bool on = Input.MouseMode == Input.MouseModeEnum.Captured;
        var h = _bay.Hands;
        // (With a thing in hand, the ring follows its place on her, not her controls.)
        bool kitFree = !_tools.Holding && !_partHands.Holding && Barn.I?.Carrying != true;
        bool kitBusy = _hook.Busy || _strap.Busy || _rope.Busy || _anchor.Busy || _shovel.Busy || _bag.Busy;
        _remote?.UpdateDesk(on);
        // (A button on her right under the ring has the click, not a hook that hangs somewhere behind it.)
        bool button = false;
        if (on && kitFree && !kitBusy) { h.UpdateDesk(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z); button = h.DeskHover is PushButton; }
        _hook.UpdateDesk(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z, on, kitFree && !button && (_hook.Busy || !kitBusy), kitFree && !kitBusy ? h.DeskHover?.GrabPoint() : null);
        _strap.UpdateDesk(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z, on, kitFree && (_strap.Busy || !kitBusy));
        _rope.UpdateDesk(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z, on, kitFree && (_rope.Busy || !kitBusy));
        _anchor.UpdateDesk(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z, on, kitFree && (_anchor.Busy || !kitBusy));
        _shovel.UpdateDesk(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z, on, kitFree && (_shovel.Busy || !kitBusy));
        _bag.UpdateDesk(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z, on, kitFree && (_bag.Busy || !kitBusy));
        _partHands.UpdateDesk(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z, on && !_tools.Holding && !_tools.DeskOnFitted && !_tools.Panel.Shown && !kitBusy);
        if (on && !_tools.Holding && !_partHands.Holding && !_partHands.DeskAimed && !kitBusy) h.UpdateDesk(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z);
        else h.UpdateDesk(Vector3.Zero, Vector3.Up * 1e-3f);
        h.DeskTick(dt);
        _tools.UpdateDesk(_p.Eye.GlobalPosition, _p.Eye.GlobalBasis, _t, dt, on && kitFree && !kitBusy && h.DeskHover == null && h.DeskHeld == null);
        if (_reticle != null)
        {
            _reticle.Visible = on;
            _reticle.Modulate = (h.DeskHeld ?? h.DeskHover) != null ? new Color(0.6f, 1f, 0.6f) : Colors.White;
        }
    }

    /// <summary>Desktop, in the seat: what the middle of the screen is on, and the ring that shows it.</summary>
    void DeskAim()
    {
        bool on = !Outside && Input.MouseMode == Input.MouseModeEnum.Captured;
        if (on) _hands.UpdateDesk(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z);
        else { _hands.UpdateDesk(Vector3.Zero, Vector3.Up * 1e-3f); }
        if (_reticle != null) _reticle.Visible = on;
        var c = _hands.DeskHeld ?? _hands.DeskHover;
        if (_reticle != null) _reticle.Modulate = c != null ? new Color(0.6f, 1f, 0.6f) : Colors.White;
        if (c != _deskWas) { _deskWas = c; _said = ""; }
    }

    /// <summary>
    /// Hands off: in, master on, started, low range and four-wheel drive, second, and along the
    /// trail at a walking throttle, steering for a point on it 10 m ahead.
    /// </summary>
    void AutoDrive()
    {
        double s = _sim.time;
        if (!_seated) { Board(); Say("master", 1); Say("starter", 1); return; }
        if (s > 2.5 && _t.starter) Say("starter", 0);
        if (s < 4) return;
        if (_t.handbrake) { if (AutoSpeed <= 4.5) Say("range", 0); Say("fourWD", 1); Say("handbrake", 0); Say("gear", AutoSpeed > 3 && AutoSpeed <= 4.5 ? 3 : 2); }
        var pos = W(_t.pos);
        float best = float.MaxValue;
        for (int i = Math.Max(0, _routeAt - 5); i < Math.Min(_c.Route.Count, _routeAt + 40); i++)
        {
            float d = new Vector2(_c.Route[i].X - pos.X, _c.Route[i].Z - pos.Z).Length();
            if (d < best) { best = d; _routeAt = i; }
        }
        int k = _routeAt;
        while (k < _c.Route.Count - 1 && new Vector2(_c.Route[k].X - pos.X, _c.Route[k].Z - pos.Z).Length() < 10) k++;
        var to = _c.Route[k] - pos;
        // Off the trail through the next test bog, then back onto it.
        if (_viaAt < Via.Count)
        {
            var v = Via[_viaAt] - pos;
            if (new Vector2(v.X, v.Z).Length() < 4) _viaAt++;
            else to = v;
        }
        var f = _body.GlobalBasis.Z * -1;
        double ang = Math.Atan2(f.X * to.Z - f.Z * to.X, f.X * to.X + f.Z * to.Z);
        double steer = Math.Clamp(ang * 1.6, -1, 1);
        if (Math.Abs(steer - _t.steer) > 0.01) Say("steer", steer);
        double throttle = Math.Abs(_t.speed) < AutoSpeed ? (AutoSpeed > 4.5 ? 1 : 0.6) : 0.25;
        if (Math.Abs(throttle - _t.throttle) > 0.01) Say("throttle", throttle);
    }

    /// <summary>--handcheck: her controls worked by made-up headset hands, to check the hands' code without a headset.</summary>
    public bool HandCheck;
    double _logAt;

    Control C(string id) => _controls.Find(c => c.Id == id);

    /// <summary>
    /// The made-up hands, by the model's time: the right hand flips the master switch on with the
    /// trigger, holds the starter, then takes the gear stick and pushes it forward into first;
    /// the left hand takes the handbrake and pushes it off, then takes the wheel at its knob and
    /// turns it a quarter clockwise.
    /// </summary>
    void RunHandCheck()
    {
        double s = _sim.time;
        if (!_seated) { Board(); return; }
        var f = new CabHands.Frame[2];
        // Both hands rest in the lap, open, unless the script has them on something.
        for (int h = 0; h < 2; h++)
        {
            var lap = _body.GlobalTransform * new Vector3((float)(_T.driverEye[0] - _T.com[0]) + (h == 0 ? -0.25f : 0.25f), (float)(_T.driverEye[1] - _T.com[1]) - 0.6f, (float)(_T.driverEye[2] - _T.com[2]) - 0.2f);
            f[h] = new CabHands.Frame { Tracked = true, Grip = lap, RayOrigin = lap, RayDir = Vector3.Down };
        }
        Vector3 Fwd(Control c) => (c.Root.GlobalBasis * Vector3.Forward).Normalized();
        void On(int h, Vector3 at, bool grip, bool trigger) { f[h].Grip = at; f[h].RayOrigin = at + Vector3.Up * 0.3f; f[h].GripDown = grip; f[h].TriggerDown = trigger; f[h].Trigger = trigger ? 1 : 0; }
        if (s > 0.5 && s < 0.9) On(1, C("master").GrabPoint(), false, s > 0.7);
        else if (s > 1.0 && s < 3.4) On(1, C("starter").GrabPoint(), false, s > 1.2 && s < 3.2);
        else if (s > 4.2 && s < 5.6)
        {
            // (Where the knob was when taken, then pushed forward 16 cm.)
            _gripAt ??= C("gear").GrabPoint();
            float k = (float)Math.Clamp((s - 4.5) / 0.6, 0, 1);
            On(1, _gripAt.Value + Fwd(C("gear")) * 0.16f * k, s > 4.4, false);
        }
        else _gripAt = null;
        if (s > 3.5 && s < 4.4)
        {
            _gripL ??= C("handbrake").GrabPoint();
            float k = (float)Math.Clamp((s - 3.7) / 0.4, 0, 1);
            // (A car's handbrake goes down, its button in under the thumb; a lever pushes forward.)
            bool car = C("handbrake") is CarHandbrake;
            var way = car ? -(C("handbrake").Root.GlobalBasis * Vector3.Up).Normalized() * 0.15f : Fwd(C("handbrake")) * 0.25f;
            On(0, _gripL.Value + way * k, s > 3.6, false);
            f[0].Thumb = car && s > 3.65;
        }
        else if (s > 5.8 && s < 7.4)
        {
            // Round the wheel's hub from its knob, a quarter turn clockwise as the driver sees it.
            var w = C("wheel");
            _wheelGrip ??= w.Root.GlobalTransform.AffineInverse() * w.GrabPoint();
            float a = -(float)Math.Clamp((s - 6.1) / 1.0, 0, 1) * Mathf.Pi / 2;
            On(0, w.Root.GlobalTransform * (new Basis(Vector3.Back, a) * _wheelGrip.Value), s > 6.0, false);
        }
        else { _gripL = null; _wheelGrip = null; }
        _hands.RayOn = true;
        _hands.UpdateXR(f);
        if (s >= _logAt)
        {
            _logAt = Math.Floor(s * 2 + 1) / 2;
            GD.Print($"[handcheck] {s:0.0} s: master {_t.master} starter {_t.starter} engine {(_t.engine.running ? "running" : _t.engine.cranking ? "cranking" : "stopped")} handbrake {_t.handbrake} gear {_t.gear} steer {_t.steer:0.00} | left on {_hands.OnControl(0)?.Id ?? "-"} right on {_hands.OnControl(1)?.Id ?? "-"}");
        }
    }

    Vector3? _gripAt, _gripL, _wheelGrip;

    /// <summary>--deskcheck: the desktop's mouse on her controls, by made-up clicks and drags (what a player's mouse would send).</summary>
    public bool DeskCheck;
    int _deskStep;

    void RunDeskCheck()
    {
        double s = _sim.time;
        if (!_seated) { Board(); Input.MouseMode = Input.MouseModeEnum.Captured; return; }
        // Look at a control from her driver's eyes.
        void Aim(string id)
        {
            var eye = _body.GlobalTransform * new Vector3((float)(_T.driverEye[0] - _T.com[0]), (float)(_T.driverEye[1] - _T.com[1]), (float)(_T.driverEye[2] - _T.com[2]));
            var d = (_body.GlobalBasis.Inverse() * (C(id).GrabPoint() - eye)).Normalized();
            _p.SeatLook(MathF.Atan2(-d.X, -d.Z), MathF.Asin(d.Y));
        }
        void Click(bool down) => Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down });
        void Drag(float dx, float dy) => Input.ParseInputEvent(new InputEventMouseMotion { Relative = new Vector2(dx, dy) });
        (double at, Action act)[] steps =
        {
            (0.4, () => Aim("master")), (0.6, () => { Click(true); Click(false); }),
            (1.0, () => Aim("starter")), (1.2, () => Click(true)), (3.0, () => Click(false)),
            (3.3, () => Aim("handbrake")), (3.5, () => { Click(true); Click(false); }), (3.7, () => Drag(0, C("handbrake") is CarHandbrake ? 200 : -60)), (3.9, () => { Click(true); Click(false); }),
            (4.2, () => Aim("gear")), (4.4, () => { Click(true); Click(false); }), (4.6, () => Drag(0, -50)), (4.7, () => Drag(0, -60)), (4.9, () => Input.ParseInputEvent(new InputEventKey { Keycode = Key.Q, PhysicalKeycode = Key.Q, Pressed = true })),
            (5.2, () => Aim("wheel")), (5.4, () => { Click(true); Click(false); }), (5.6, () => Drag(60, 0)), (5.8, () => Drag(60, 0)),
        };
        while (_deskStep < steps.Length && s >= steps[_deskStep].at) steps[_deskStep++].act();
        if (s >= _logAt)
        {
            _logAt = Math.Floor(s * 2 + 1) / 2;
            GD.Print($"[deskcheck] {s:0.0} s: master {_t.master} starter {_t.starter} engine {(_t.engine.running ? "running" : _t.engine.cranking ? "cranking" : "stopped")} handbrake {_t.handbrake} gear {_t.gear} steer {_t.steer:0.00} | aimed {_hands.DeskHover?.Id ?? "-"} held {_hands.DeskHeld?.Id ?? "-"}");
        }
    }
    double _buzz;
    string _buttons = "";

    /// <summary>
    /// Her engine felt through the hands while there is no sound yet (stage 3): the starter
    /// cranking as a strong rattle in the left hand, her running as a light hum in both, stronger
    /// with revs.
    /// </summary>
    void Feel(double dt)
    {
        _buzz -= dt;
        if (_buzz > 0) return;
        _buzz = 0.1;
        var e = _t.engine;
        if (e.cranking) _p.Left.TriggerHapticPulse("haptic", 60, 0.6, 0.12, 0);
        else if (e.running)
        {
            double amp = 0.08 + 0.25 * Math.Clamp(e.rpm / _T.engine.maxRpm, 0, 1);
            _p.Left.TriggerHapticPulse("haptic", e.rpm / 60 * _T.engine.cylinders / 2, amp, 0.12, 0);
            _p.Right.TriggerHapticPulse("haptic", e.rpm / 60 * _T.engine.cylinders / 2, amp, 0.12, 0);
        }
    }

    /// <summary>Every change of the headset's buttons in the seat, with what the truck did, to the log (adb logcat -s godot): for finding what a press did.</summary>
    void LogButtons()
    {
        string b = "";
        foreach (var (c, side) in new[] { (_p.Left, "L"), (_p.Right, "R") })
            foreach (var name in new[] { "ax_button", "by_button", "grip_click", "primary_click", "menu_button" })
                if (c.IsButtonPressed(name)) b += $"{side}.{name} ";
        if (b == _buttons) return;
        _buttons = b;
        GD.Print($"[drive] buttons: {(b.Length > 0 ? b : "none")}| master {_t.master} starter {_t.starter} engine {(_t.engine.running ? "running" : _t.engine.cranking ? "cranking" : "stopped")} {_t.engine.rpm:0} rpm gear {_t.gear} volts {_t.systems.volts:0.0}");
    }

    // ---- the model and her drawing ----

    public override void _Process(double delta)
    {
        if (_sim == null) return;
        Controls(delta);
        ChooseFocus();
        Live();
        if (!_seated && _reticle != null && (_p.Xr || Input.MouseMode != Input.MouseModeEnum.Captured)) _reticle.Visible = false;
        _acc += Math.Min(delta, 0.1);
        _clock.Restart();
        int ticks = 0;
        while (_acc >= DT && ticks < 6)
        {
            foreach (var rig in _rigs.Values)
                if (rig.live) { Array.Copy(rig.t.pos, rig.prevPos, 3); Array.Copy(rig.t.quat, rig.prevQuat, 4); }
            _others.Sync(_sim, _shown);
            for (int k = _later.Count - 1; k >= 0; k--)
                if (_later[k].at <= _sim.time) { Say(_later[k].control, _later[k].value); _later.RemoveAt(k); }
            _sim.Step(_due, DT);
            _rumours?.Tick(_p.Eye.GlobalPosition, _seated ? _t : null);
            _due.Clear();
            _acc -= DT;
            ticks++;
        }
        if (ticks > 0) _simMs = _simMs * 0.9 + _clock.Elapsed.TotalMilliseconds / ticks * 0.1;
        foreach (var rig in _rigs.Values)
        {
            if (!rig.live) continue;
            foreach (var c in rig.controls) c.Sync(rig.t);
            rig.bay.Sync(rig.t, delta);
            if (rig == _focus) continue;
            rig.cb?.Screen.Show(DeadIron.Sim.Rumours.Live(rig.t), rig.t.cb ?? 16, false);
            As(rig, () => Draw(_acc / DT, delta));
        }
        _tools.Draw(_t, _p.Eye, _p.Xr, HandBases(), new[] { _p.Xr ? _p.GripAt(0) : Vector3.Zero, _p.Xr ? _p.GripAt(1) : Vector3.Zero }, delta);
        if (AskMechanic && _sim.time > 1.5) { AskMechanic = false; _mechanic.Toggle(_p.Eye); }
        _mechanic.Update(_t, _sim.items, _p.Xr);
        if (LayTableIn > 0 && --LayTableIn == 0) { _table.Lay(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z); if (!_p.Xr && !_seated) _p.Pitch(-0.75f); LayTableZoomSoon = LayTableZoom; }
        { var fw = -_p.Eye.GlobalBasis.Z; var o = _maps.Origin; _table.Mark(_p.Eye.GlobalPosition.X + o.X, _p.Eye.GlobalPosition.Z + o.Y, MathF.Atan2(-fw.X, -fw.Z)); }
        if (LayTableZoomSoon > 0 && LayTableIn == 0) { _table.Zoom(1); LayTableZoomSoon--; }
        _maps.Draw(_p.Eye, _p.Xr, new[] { _p.Xr ? _p.GripAt(0) : Vector3.Zero, _p.Xr ? _p.GripAt(1) : Vector3.Zero }, HandBases(), delta);
        _strap.Draw(_p.Eye.GlobalTransform, _p.Xr, new[] { _p.Xr ? _p.GripAt(0) : Vector3.Zero, _p.Xr ? _p.GripAt(1) : Vector3.Zero });
        _rope.Draw(_p.Eye.GlobalTransform, _p.Xr, new[] { _p.Xr ? _p.GripAt(0) : Vector3.Zero, _p.Xr ? _p.GripAt(1) : Vector3.Zero });
        _anchor.Draw(_p.Eye.GlobalTransform, _p.Xr, new[] { _p.Xr ? _p.GripAt(0) : Vector3.Zero, _p.Xr ? _p.GripAt(1) : Vector3.Zero });
        _bag.Draw(_p.Eye.GlobalTransform, _p.Xr, new[] { _p.Xr ? _p.GripAt(0) : Vector3.Zero, _p.Xr ? _p.GripAt(1) : Vector3.Zero });
        _shovel.Draw(_p.Eye.GlobalTransform, _p.Xr, new[] { _p.Xr ? _p.GripAt(0) : Vector3.Zero, _p.Xr ? _p.GripAt(1) : Vector3.Zero }, HandBases());
        if (BayView != null && !_seated && !_p.Xr)
        {
            var at = _body.GlobalTransform * new Vector3(BayView[0], BayView[1], BayView[2]);
            var fw = -_body.GlobalBasis.Z;
            _p.Look(new Vector3(at.X, at.Y - _c.HeightAt(at.X, at.Z), at.Z), MathF.Atan2(-fw.X, -fw.Z) + Mathf.DegToRad(BayView[3]), Mathf.DegToRad(BayView[4]));
        }
        Draw(_acc / DT, delta);
        _others.Eye = _p.Eye.GlobalPosition;
        _others.Draw(_sim, _acc / DT, delta);
        // (After every truck is placed: parts lie on their load floors.)
        _partHands.Draw(_p.Eye, _p.Xr, !_seated && _tools.Bolting);
        if (_rumours != null)
        {
            if (!_p.Xr && !_seated && !_tools.Holding && !_partHands.Holding) _rumours.Barn?.Aim(_p.Eye.GlobalPosition, -_p.Eye.GlobalBasis.Z); else _rumours.Barn?.NotAimed();
            _rumours.Frame(_p.Eye, _p.Xr, new[] { _p.Xr ? _p.GripAt(0) : Vector3.Zero, _p.Xr ? _p.GripAt(1) : Vector3.Zero }, _cb, _t);
        }
        else _cb?.Screen.Show(DeadIron.Sim.Rumours.Live(_t), _t.cb ?? 16, false);
        _patch.Follow(_body.GlobalPosition, delta);
        // Dust off her tyres, by the ground each is on (drawing only).
        var vel = W(_t.vel);
        for (int i = 0; i < _holders.Count; i++)
        {
            var w = _t.wheels[i];
            if (!w.contact) continue;
            var at = _holders[i].GlobalPosition - _body.GlobalBasis.Y * (float)_kit.R;
            _patch.Wheel(at, vel, (float)Math.Abs(w.omega * _kit.R - _t.speed), (float)delta);
        }
        // Water thrown by her wheels, her bow wave and wake (drawing only).
        _feet.Clear();
        for (int i = 0; i < _holders.Count; i++) _feet.Add(_holders[i].GlobalPosition - _body.GlobalBasis.Y * (float)_kit.R);
        if (_spray.Visible) _spray.Truck(ID, _t, _T, _body.GlobalTransform, new Vector3((float)_T.com[0], (float)_T.com[1], (float)_T.com[2]), _feet, _wheelWet, _kit.R, delta);
        if (_spray.Visible) _spray.Step(delta);
        // Her sound, from the model as it now stands and your ears where they now are (her gear lever's clunk from
        // the model's `gear` event: softer into neutral, as the web game's).
        double clunk = 0;
        foreach (var ev in _sim.events) if (ev.kind == "gear" && ev.truck == ID) clunk = _t.gear == 0 ? 0.4 : 1;
        _sim.events.Clear();
        _audio.Post(_t, _sim.time, _p.Eye.GlobalTransform, clunk, _sim.ground.Surface(_t.pos[0], _t.pos[2]), _seated && !Outside ? 1 : 0, WaterHeard(delta), _body.GlobalTransform * EngineHeard());
        // (Another left running, or rolling with her hook out, is heard from where she is.)
        foreach (var rig in _rigs.Values)
            if (rig.live && rig != _focus)
                As(rig, () => _audio.Post(_t, _sim.time, _p.Eye.GlobalTransform, 0, _sim.ground.Surface(_t.pos[0], _t.pos[2]), 0, _audio.NoWater(), _body.GlobalTransform * EngineHeard()));
        ShowView(delta);
        Readout();
    }

    /// <summary>
    /// Where her engine's sound comes from, in her body's frame (from her centre of mass): her engine block, half way
    /// between her fan and her oil filler. (The web game hears it from her centre of mass 1 m up: in her cab that
    /// is just behind your head and to one side, so an ear-to-ear pan held it in one ear whichever way you looked.)
    /// </summary>
    Vector3 EngineHeard()
    {
        if (_r.engineHeard is Vector3 v) return v;
        var w = Data.Pack(_t.spec).works?.engine;
        var c = _T.com;
        Vector3 at = w?.fan != null && w.oilFiller != null
            ? (W(w.fan) + W(w.oilFiller)) * 0.5f
            : new Vector3((float)c[0], (float)c[1] + 1, (float)c[2]);
        return (_r.engineHeard = at - W(c)).Value;
    }

    void Draw(double alpha, double dt)
    {
        float a = (float)Math.Clamp(alpha, 0, 1);
        var p0 = W(_prevPos);
        var p1 = W(_t.pos);
        var q0 = new Quaternion((float)_prevQuat[0], (float)_prevQuat[1], (float)_prevQuat[2], (float)_prevQuat[3]);
        var q1 = new Quaternion((float)_t.quat[0], (float)_t.quat[1], (float)_t.quat[2], (float)_t.quat[3]);
        _body.GlobalTransform = new Transform3D(new Basis(q0.Slerp(q1, a).Normalized()), p0.Lerp(p1, a));
        if (_parts != null)
        {
            _parts.Update(_t, dt, _sim.Fairlead(_t), _t.winch.hook == "home" ? _sim.HookHome(_t) : _t.winch.hookPos, _sim);
            _remote?.Draw();
            _dials.Update(_t, dt);
            _compass?.Update(dt);
            if (_gps != null)
            {
                var fw = -_body.GlobalBasis.Z;
                _gps.Update(dt, _body.GlobalPosition, MathF.Atan2(-fw.X, -fw.Z), _p.Eye.GlobalPosition);
            }
            _cabLamp.Update(_t);
        }
        for (int i = 0; i < _holders.Count; i++)
        {
            var w = _t.wheels[i];
            var m = _kit.MOUNTS[i].p;
            bool left = i % 2 == 0;
            _spin[i] += Math.Clamp(w.omega * dt, -1.2, 1.2);
            _holders[i].Position = new Vector3((float)m.x, (float)(m.y - w.length), (float)m.z);
            _holders[i].Rotation = new Vector3(0, (float)(-w.steer + (left ? Math.PI : 0)), 0);
            _tyres[i].Rotation = new Vector3((float)(left ? _spin[i] : -_spin[i]), 0, 0);
            // Its foot (the web game's TruckView, change sets 378 and 453): let down, pressed flat by as
            // much as the model has her hub lower; under its load, bulging and pressed flat at the ground.
            double want = 1 - w.pressure;
            _squash[i] += (want - _squash[i]) * Math.Min(1, dt * 4);
            var SQ = Data.Config.tyres.squash;
            double foot = !w.contact ? 0 : Math.Min(SQ.most, SQ.foot * Math.Min(3, w.load * _t.wheels.Count / (_T.mass * 9.81)) / Math.Max(SQ.low, w.pressure)) * _T.wheel.radius;
            _footLoad[i] += (foot - _footLoad[i]) * Math.Min(1, dt * SQ.ease);
            _r.looks[i]?.Update(_t, _sim.time);
            _r.looks[i]?.Foot((float)(_T.tyre.flatDrop * _squash[i]), (float)_footLoad[i], _tyres[i].Rotation.X);
        }
        _track?.Update(_holders, _spin, _t.wheels[0].omega, _t.wheels[1].omega, dt);
        _movers?.Update(_t, _T);
        _r.skin?.Update(_t, _sim.time, _r == _focus && _seated && !Outside, dt);
        if (_r != _focus) return;
        if (_seated && _seatBehind && Front)
        {
            var fw0 = -_body.GlobalBasis.Z;
            float yaw0 = MathF.Atan2(-fw0.X, -fw0.Z);
            var b0 = new Basis(Vector3.Up, yaw0 + Mathf.Pi - 0.55f) * new Basis(Vector3.Right, -0.2f);
            var at0 = _body.GlobalPosition + new Basis(Vector3.Up, yaw0) * new Vector3(4.5f, 2.6f, -8.5f);
            _p.SitAt(new Transform3D(b0, at0));
        }
        else if (_seated && _seatBehind && WheelView)
        {
            // Out to her right, a little ahead of her front right wheel, low, looking back at it.
            var wb = _holders[1].GlobalPosition;
            var fw = -_body.GlobalBasis.Z;
            float yaw = MathF.Atan2(-fw.X, -fw.Z);
            var at = wb + new Basis(Vector3.Up, yaw) * new Vector3(1.6f, 0.15f, -1.2f);
            _p.SitAt(new Transform3D(Basis.LookingAt(wb - at, Vector3.Up), at));
        }
        else if (_seated && _seatBehind && Side)
        {
            // Above and behind her right side, looking down past her at the ground her wheels leave.
            var fw = -_body.GlobalBasis.Z;
            float yaw = MathF.Atan2(-fw.X, -fw.Z);
            var b = new Basis(Vector3.Up, yaw + 0.22f) * new Basis(Vector3.Right, -0.5f);
            var at = _body.GlobalPosition + new Basis(Vector3.Up, yaw) * new Vector3(3.4f, 7.0f, 10.0f);
            _p.SitAt(new Transform3D(b, at));
        }
        else if (_seated)
        {
            var eye = _body.GlobalTransform * new Vector3((float)(_T.driverEye[0] - _T.com[0]), (float)(_T.driverEye[1] - _T.com[1]), (float)(_T.driverEye[2] - _T.com[2]));
            _p.SitAt(new Transform3D(_body.GlobalBasis, eye), steady: true);
        }
    }

    /// <summary>A controller's View in the seat: the cab, from behind, round her, a fly-past, and the cab again.</summary>
    void SeatView()
    {
        if (_cam.View == SeatCamera.Views.Inside && !_seatBehind) _seatBehind = true;
        else
        {
            _seatBehind = false;
            _cam.Cycle();
        }
        var v = _cam.View;
        Note(v == SeatCamera.Views.Orbit ? "Camera: round her · right stick swings it · hold the right stick in and push it up / down to zoom (or RT / LT)"
            : v == SeatCamera.Views.Flyby ? "Camera: fly-past (she passes it) · hold the right stick in, RT / LT zoom"
            : _seatBehind ? "Camera: from behind · hold the right stick in, RT / LT nearer, further" : "Camera: in the cab");
    }

    /// <summary>V or a controller's View on foot: yourself from behind, or your own eyes (kept for next time).</summary>
    void FootView()
    {
        _footBehind = !_footBehind;
        Note(_footBehind ? "The view from behind (V: back to your own eyes; mouse wheel: nearer, further)" : "Your own eyes");
        var cf = new ConfigFile();
        cf.Load(VIEW_FILE);
        cf.SetValue("view", "behind", _footBehind);
        cf.Save(VIEW_FILE);
    }
    const string VIEW_FILE = "user://view.cfg";
    static bool LoadFootBehind()
    {
        var cf = new ConfigFile();
        return cf.Load(VIEW_FILE) == Error.Ok && (bool)cf.GetValue("view", "behind", false);
    }

    /// <summary>The view from behind nearer (less than 0) or further (more than 0), as a share of where it is.</summary>
    void ZoomBehind(float by) => _behindZoom = Math.Clamp(_behindZoom * MathF.Exp(by * _s.F("behindZoomRate", 1.2f)), _s.F("behindZoomNear", 0.35f), _s.F("behindZoomFar", 3f));

    void Note(string text)
    {
        if (_note == null) return;
        _note.Text = text;
        _note.Visible = true;
        _noteUntil = _noteClock + 4;
    }

    /// <summary>
    /// Desktop, each frame after you and she are placed: where the picture is taken from. Round her and
    /// the fly-past from the seat camera; from behind, back along your own look (the web game's
    /// CONFIG.thirdPerson: in the seat `seatBack` m back and `seatUp` up, on foot `back` back, `side`
    /// to the right and `up` up, all times the zoom, never under the ground); else your own eyes.
    /// </summary>
    void ShowView(double delta)
    {
        if (_p.Xr || _cam == null) return;
        float dt = (float)delta;
        _noteClock += delta;
        if (_note != null && _note.Visible && _noteClock > _noteUntil) _note.Visible = false;
        if (_p.Driven) { _p.ShowOwn(); return; }
        if (StartView == "foot") { _footBehind = true; StartView = null; }
        else if (StartView != null && _seated)
        {
            if (StartView == "behind") _seatBehind = true;
            else { _cam.Cycle(); if (StartView == "flyby") _cam.Cycle(); }
            StartView = null;
        }
        if (!_seated) _cam.Reset();
        var pad = Pad.I;
        bool padOn = pad != null && pad.Active && Input.MouseMode == Input.MouseModeEnum.Captured;
        bool camOut = _seated && _cam.View != SeatCamera.Views.Inside;
        _p.StickTaken = camOut;
        // Side and WheelView (--chase=side|wheel) are pictures' own views, placed by Draw.
        bool test = _seated && _seatBehind && (Side || WheelView || Front);
        if (camOut)
        {
            // The right stick swings the orbit; held in, its up and down zoom; held in, RT / LT zoom either view.
            var stick = Vector2.Zero;
            if (padOn)
            {
                var rs = pad.Stick(false);
                bool stickZoom = _cam.View == SeatCamera.Views.Orbit && pad.Down(Pad.Btn.Rs);
                stick = new Vector2(rs.X, stickZoom ? 0 : rs.Y);
                if (stickZoom) _cam.ZoomBy(rs.Y, dt);
                float zoomIn = (pad.Value(Pad.Btn.Rt) > 0.1f ? 1 : 0) - (pad.Value(Pad.Btn.Lt) > 0.1f ? 1 : 0);
                if (pad.Down(Pad.Btn.Rs)) _cam.ZoomBy(zoomIn, dt);
            }
            var ends = _T.body.rub.ends;
            float length = (float)(ends[1] - ends[0]);
            if (_cam.Update(dt, stick, _body.GlobalPosition, _body.GlobalBasis, length, W(_t.vel), out var at))
            {
                _p.ShowFrom(at, _cam.View == SeatCamera.Views.Flyby ? _cam.FovScale : 1);
                return;
            }
        }
        bool behind = !test && (_seated ? _seatBehind : _footBehind);
        if (behind)
        {
            if (_seated && padOn && pad.Down(Pad.Btn.Rs))
            {
                float zoomIn = (pad.Value(Pad.Btn.Rt) > 0.1f ? 1 : 0) - (pad.Value(Pad.Btn.Lt) > 0.1f ? 1 : 0);
                ZoomBehind(-zoomIn * dt);
            }
            var eye = _p.Eye.GlobalTransform;
            var look = -eye.Basis.Z;
            var right = look.Cross(Vector3.Up).Normalized();
            float z = _behindZoom;
            var at = eye.Origin - look * (_seated ? _s.F("seatBack", 10f) : _s.F("behindBack", 3.4f)) * z;
            if (!_seated) at += right * _s.F("behindSide", 0.55f) * Math.Min(1, z);
            at.Y = Math.Max(at.Y + (_seated ? _s.F("seatUp", 2.2f) : _s.F("behindUp", 0.35f)) * z, _c.HeightAt(at.X, at.Z) + _s.F("behindClear", 0.5f));
            _p.ShowFrom(new Transform3D(eye.Basis, at));
            return;
        }
        _p.ShowOwn();
    }

    string SoilLine()
    {
        string wheels = $" · sunk {_t.wheels[0].sink * 100:0}/{_t.wheels[1].sink * 100:0}/{_t.wheels[2].sink * 100:0}/{_t.wheels[3].sink * 100:0} cm";
        if (_sim.dig is not SoilMap s) return $" · dig map{wheels}";
        return $" · soil: {s.Moved:0.00} m³ moved, {s.Flung:0.00} flung, {s.Size} tiles, picture {_patch.UploadMs:0.0} ms, move {_patch.PlaceMs:0.0} ms{wheels}";
    }

    /// <summary>In water: how deep her air intake is under it (with her bow wave), whether her engine has drunk any, and what the spray is drawing.</summary>
    string WaterLine()
    {
        double drowned = Parts.FaultIn(_t, "engine", "water");
        if (_spray.LiveDrops + _spray.LiveFoam + _spray.LiveWaves == 0 && (_t.wading ?? 0) <= 0 && drowned <= 0) return "";
        return $"\nwater: intake {(_t.wading ?? 0) * 100:0} cm under{(drowned > 0 ? $" · engine {drowned * 100:0} % drowned" : "")} · drawn {_spray.LiveDrops} drops, {_spray.LiveFoam} foam, {_spray.LiveWaves} bow wave";
    }

    void Readout()
    {
        var e = _t.engine;
        string engine = e.running ? $"running {e.rpm:0} rpm" : e.cranking ? $"cranking {e.rpm:0} rpm" : "stopped";
        string gear = _t.gear < 0 ? "R" : _t.gear == 0 ? "N" : _t.gear.ToString();
        string text = $"{_T.name ?? _t.spec}: engine {engine} · gear {gear} {(_t.range == 0 ? "low" : "high")}{(_t.fourWD ? " 4WD" : "")}{(_t.diffLock ? " lock" : "")} · {Math.Abs(_t.speed) * 3.6:0} km/h"
            + $"{(_t.handbrake ? " · handbrake" : "")}{(_t.master ? "" : " · master off")}{(_t.stop ? " · stop pulled" : "")}" + WaterLine() + $"\nmodel {_simMs:0.00} ms a tick · sound {_audio.MsPerSecond / 10:0.0} % of a core" + SoilLine();
        if (!_seated)
        {
            bool padIn = !_p.Xr && Pad.I?.InUse == true;
            text += !NearDoor() ? "" : SeatRefusal() != null ? $" · {SeatRefusal().ToLowerInvariant()}" : _p.Xr || padIn ? " · Y: get in" : " · F: get in";
            var c = _p.Xr ? (_bay.Hands.OnControl(0) ?? _bay.Hands.OnControl(1)) : (_bay.Hands.DeskHeld ?? _bay.Hands.DeskHover);
            if (c != null) text += _p.Xr ? $"\n{c.Label}" : _bay.Hands.DeskHeld != null ? $"\n{c.Label}: working it · {(padIn ? "A or B" : "click or Q")}: let go" : $"\n{c.Label}: {(padIn ? "A" : "click")}";
            text += _tools.Line(_p.Xr);
            text += _partHands.Line(_p.Xr, _p.Eye);
            text += _remote?.Line(_p.Xr, padIn) ?? "";
            text += _hook.Line(_p.Xr, padIn);
            if (!_p.Xr) text += _strap.Line + _rope.Line + _anchor.Line + _shovel.Line + _bag.Line;
            text += Barn.I?.CraneLine ?? "";
            text += Barn.I?.KitLine ?? "";
            if (_rumours?.Barn?.Aimed == true) text += $"\n{(padIn ? "A" : "click")}: switch the barn's radio {(_rumours.R.S.barnRadio ? "off" : "on (channel 16: word of old trucks)")}";
        }
        else if (_p.Xr) text += "\nhands on her controls: grip takes the wheel, stick, levers · trigger presses a switch\ntriggers pedals · right stick steers · A handbrake · X out";
        else
        {
            var c = _hands.DeskHeld ?? _hands.DeskHover;
            bool padIn = Pad.I?.InUse == true;
            text += c == null ? (padIn ? "\nY out · View camera · A a control · LB+B master · LB+A start · triggers pedals · RB/LB gears · B handbrake · D-pad range, 4WD, lock · Menu: all"
                    : "\nF out · V view · click a control · I master · E start · W/S/A/D · Shift/C gears · Space handbrake · R/T/K range, 4WD, lock · L lamps · F1: all")
                : _hands.DeskHeld != null ? (padIn ? $"\n{c.Label}: the left stick works it · A or Y: let go" : $"\n{c.Label}: the mouse or W A S D works it (right button: look) · click or Q: let go")
                : $"\n{c.Label}: {(padIn ? "A" : "click")} {(c.Kind == Control.Kinds.Grab ? "to take hold" : c.Id == "starter" ? "and hold" : "")}";
        }
        if (text != _said) { _hud.Extra = text; _said = text; }
        // (The walking help is off while you sit in her.)
        _footer ??= _hud.Footer;
        _hud.Footer = _seated ? "" : !_p.Xr && Pad.I?.InUse == true
            ? "left stick walk (right over: run) · right stick look · X jump · RS crouch · A use · Y get in · RB/LB things from the mat · D-pad up: all the controls"
            : _footer;
    }
}
