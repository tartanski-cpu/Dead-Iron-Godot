using System;
using System.Linq;
using Godot;

namespace DeadIron;

/// <summary>
/// A square of the Rubicon with its trees and a row of merged Rangers along the trail (stage 1,
/// "prove the Quest"), and at the start one Ranger to drive on the web game's own vehicle model
/// (stage 2: scripts/Drive.cs), with a frame readout and a bench drive. The scene is built from data (data/stage1.json and the exported place); nothing
/// in it is placed by hand in the editor.
///
/// Command line (after --): --bench runs the drive at once and quits with its result;
/// --shot=path.png saves a picture after a few frames and quits (for checks without a screen);
/// --view=x,y,z,yaw,pitch puts the desktop camera there first (scripts/capture.sh);
/// --autodrive drives the truck along the trail by itself, --handcheck works her cab's controls with
/// made-up headset hands (scripts/Drive.cs RunHandCheck), --deskcheck with made-up mouse clicks and drags, --chase views her from behind (--chase=side: from above her right rear quarter, for her ruts),
/// --shot-at=s takes the picture once her model has run s seconds; --place=id plays that whole place
/// (data/places/id, one of the web game's maps: scripts/Place.cs) in place of data/stage1.json's `map`;
/// --place=chunk the stage 1 square alone; --inputcheck presses the web game's keys and controller buttons and checks each (scripts/InputCheck.cs).
/// </summary>
public partial class Main : Node3D
{
    Settings _s;
    Chunk _c;
    Terrain _terrain;
    Player _player;
    Hud _hud;
    Bench _bench;
    Drive _drive;
    string _shot;
    bool _showMap, _showCompass, _showTable;
    int _tableZoom;
    /// <summary>--bayview=x,y,z,yawDeg,pitchDeg: the desktop's eye on foot in her own frame (for pictures of her engine bay); --open=bonnetLeft,fuelCap,...: what is opened on her at the start.</summary>
    float[] _bayView;
    string[] _open;
    /// <summary>--view=x,y,z,yawDeg,pitchDeg: a desktop camera put there for a picture (y is above the ground).</summary>
    float[] _view;
    /// <summary>--camera=behind|orbit|flyby|foot: the desktop view to start in (for pictures).</summary>
    string _startView;
    /// <summary>--along=m: the trucks start that far along the route from the start (to test a place's far parts without driving there).</summary>
    float _along = -1;
    string _startAt;
    bool _barnLights, _barnCheck, _gantryDemo;
    string _plankDemo;
    float[] _barnView;
    string _boardShots;
    string _rumourShots;
    bool _rumourWrecks, _rumourCab;
    bool _restorecheck, _rotatorcheck, _jobcheck, _cranecheck, _hookcheck, _kitcheck, _strapcheck, _anchorcheck, _ropecheck, _shovelcheck, _bagcheck, _rumourcheck, _footcheck, _toolcheck, _partcheck, _mechanic, _inputcheck, _seatcheck, _boardcheck, _showHelp, _benchThenQuit, _autodrive, _chase, _handcheck, _deskcheck, _side, _wheelView;
    /// <summary>--seatlook=yawDeg,pitchDeg: where the desktop looks from the seat, for pictures.</summary>
    float[] _seatLook;
    /// <summary>--shot-at=seconds: the picture taken once the truck's model has run this long (with --autodrive).</summary>
    double _shotAt = -1;
    int _frame;
    bool _front;
    double _autoSpeed = 2.2;
    /// <summary>--watercheck: the model's water against the web game's own answers at the same points, then quit.</summary>
    bool _waterCheck;
    /// <summary>--frames=dir,from,to: a picture every frame while the model's time is between from and to (s), then quit (for clips; the model steps at most 0.1 s a frame, so a slow machine makes them 10 a second of her time).</summary>
    string _framesDir;
    double _framesFrom, _framesTo;
    int _framesSaved;
    /// <summary>Which place to play (data/places/&lt;id&gt;), if not data/stage1.json's `map` (the start menu sets it, or --place=).</summary>
    public static string PlaceId;
    /// <summary>Which kind of truck to drive (data/&lt;kind&gt;.glb), if not data/stage1.json's `truck` (the start menu may set it, or --truck=).</summary>
    public static string TruckKind;
    /// <summary>The map whose saved game this one keeps (scripts/GameSave.cs), or null (the checks and test drives keep none).</summary>
    string _saveMap;
    bool _resume, _keepSave;
    double _sinceSave;
    GroundClutter _clutter;
    GrassField _grass;
    TreeField _trees;

    public override async void _Ready()
    {
        MenuPrefs.ApplyGlobal();
        Diag.ReadArgs();
        _s = Settings.Load("res://data/stage1.json");
        // The web game's keys and controller (scripts/Keys.cs, Pad.cs; F1 shows them).
        Keys.Register();
        var pad = new Pad { Name = "Pad" };
        AddChild(pad);
        pad.Configure(_s);
        foreach (var a in Args.User)
        {
            if (a == "--bench") _benchThenQuit = true;
            if (a.StartsWith("--shot=")) _shot = a.Substring(7);
            if (a == "--autodrive") _autodrive = true;
            if (a == "--handcheck") _handcheck = true;
            if (a == "--deskcheck") _deskcheck = true;
            if (a == "--footcheck") _footcheck = true;
            if (a == "--hookcheck") _hookcheck = true;
            if (a == "--kitcheck") _kitcheck = true;
            if (a == "--strapcheck") _strapcheck = true;
            if (a == "--anchorcheck") _anchorcheck = true;
            if (a == "--ropecheck") _ropecheck = true;
            if (a == "--shovelcheck") _shovelcheck = true;
            if (a == "--bagcheck") _bagcheck = true;
            // (--rumourcheck[=dir]: the radio's tips and the wrecks, with pictures; --rumourseed=N: that game's wrecks.)
            if (a == "--rumourcheck" || a.StartsWith("--rumourcheck=")) { _rumourcheck = true; if (a.Length > 14) _rumourShots = a.Substring(14); }
            // (--jobcheck[=dir]: a recovery job played through, with pictures; --jobseed=N: that game's jobs.)
            if (a == "--jobcheck" || a.StartsWith("--jobcheck=")) { _jobcheck = true; Drive.JobShots = a.Contains('=') ? a[(a.IndexOf('=') + 1)..] : null; }
            if (a.StartsWith("--jobseed=")) JobWorld.Seed = double.Parse(a.Substring(10), System.Globalization.CultureInfo.InvariantCulture);
            if (a == "--rumourwrecks") _rumourWrecks = true;
            if (a == "--rumourcab") _rumourCab = true;
            if (a.StartsWith("--rumourseed=")) RumourWorld.Seed = double.Parse(a.Substring(13), System.Globalization.CultureInfo.InvariantCulture);
            if (a == "--rotatorcheck" || a.StartsWith("--rotatorcheck=")) { _rotatorcheck = true; Drive.RotatorShots = a.Contains('=') ? a[(a.IndexOf('=') + 1)..] : null; }
            if (a == "--rotatorlift") Drive.RotatorLift = true;
            if (a == "--rotatorright") Drive.RotatorHalf = true;
            if (a == "--cranecheck") _cranecheck = true;
            if (a == "--toolcheck") _toolcheck = true;
            if (a == "--partcheck") _partcheck = true;
            if (a == "--mechanic") _mechanic = true;
            // (--showmap, --showcompass: your paper map and hand compass out from the start, for pictures.)
            if (a == "--showmap") _showMap = true;
            if (a == "--showcompass") _showCompass = true;
            if (a == "--showtable") _showTable = true;
            if (a.StartsWith("--tablezoom=")) _tableZoom = int.Parse(a.Substring(12));
            if (a == "--inputcheck") _inputcheck = true;
            if (a == "--seatcheck") _seatcheck = true;
            if (a == "--boardcheck" || a.StartsWith("--boardcheck=")) { _boardcheck = true; if (a.Contains('=')) _boardShots = a.Substring(13); }
            if (a == "--blind") Drive.RestoreBlind = true;
            if (a.StartsWith("--places=")) Drive.RestoreOnly = a.Substring(9).Split(',');
            if (a.StartsWith("--restorecheck=")) { var f = a.Substring(15).Split(','); _restorecheck = true; Drive.RestoreCheck = f[0]; Drive.RestoreShots = f.Length > 1 ? f[1] : null; }
            if (a == "--showhelp") _showHelp = true;
            if (a.StartsWith("--fault=")) Drive.StartCondition = a.Substring(8);
            if (a.StartsWith("--seatlook=")) _seatLook = Array.ConvertAll(a.Substring(11).Split(','), float.Parse);
            if (a.StartsWith("--camera=")) _startView = a.Substring(9);
            if (a == "--chase") _chase = true;
            if (a == "--chase=side") { _chase = true; _side = true; }
            if (a == "--chase=front") { _chase = true; _front = true; }
            if (a.StartsWith("--autospeed=")) _autoSpeed = double.Parse(a.Substring(12), System.Globalization.CultureInfo.InvariantCulture);
            // (--startat= is --along=: the water's clips were made with it.)
            if (a.StartsWith("--startat=")) _along = float.Parse(a.Substring(10), System.Globalization.CultureInfo.InvariantCulture);
            if (a == "--watercheck") _waterCheck = true;
            if (a.StartsWith("--frames=")) { var f = a.Substring(9).Split(','); _framesDir = f[0]; _framesFrom = double.Parse(f[1], System.Globalization.CultureInfo.InvariantCulture); _framesTo = double.Parse(f[2], System.Globalization.CultureInfo.InvariantCulture); }
            if (a == "--chase=wheel") { _chase = true; _wheelView = true; }
            if (a.StartsWith("--shot-at=")) _shotAt = double.Parse(a.Substring(10), System.Globalization.CultureInfo.InvariantCulture);
            if (a.StartsWith("--place=")) PlaceId = a.Substring(8);
            if (a.StartsWith("--along=")) _along = float.Parse(a.Substring(8), System.Globalization.CultureInfo.InvariantCulture);
            if (a.StartsWith("--view=")) _view = Array.ConvertAll(a.Substring(7).Split(','), float.Parse);
            if (a.StartsWith("--bayview=")) _bayView = Array.ConvertAll(a.Substring(10).Split(','), x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture));
            if (a.StartsWith("--open=")) _open = a.Substring(7).Split(',');
            if (a.StartsWith("--truck=")) TruckKind = a.Substring(8);
            if (a.StartsWith("--start=")) _startAt = a.Substring(8);
            if (a == "--barnlights") _barnLights = true;
            // (--save keeps the map's saved game in a game started with --place=; --resume takes it back first.)
            if (a == "--save") _keepSave = true;
            if (a == "--resume") { _keepSave = true; _resume = true; }
            if (a == "--barncheck") _barnCheck = true;
            if (a == "--gantrydemo") _gantryDemo = true;
            if (a.StartsWith("--plankdemo=")) _plankDemo = a.Substring(12);
            // (--barnview=x,y,z,yaw,pitch: the eye in the barn's own frame, degrees, for pictures.)
            if (a.StartsWith("--barnview=")) _barnView = Array.ConvertAll(a.Substring(11).Split(','), x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture));
        }

        bool xr = StartXr();
        // The cheap cel look, if chosen (scripts/Cel.cs): every mesh from here on lit in bands.
        Cel.Begin(GetTree(), _s);
        SkinLook.Begin(_s);
        // A whole place of the web game's (data/places/), else the stage 1 square.
        // (--place= wins, then the start menu's choice, then data/stage1.json "map".)
        string map = PlaceId ?? GameStart.MapId ?? _s.S("map");
        bool whole = map != null && map != "chunk" && Place.Exists(map);
        // A loading card first: a whole place takes some seconds to build (many more on the Quest),
        // and with no frame drawn the headset shows only grey. Two frames are drawn with the card up,
        // so the headset keeps showing it while the place is built.
        Node3D loading = null;
        if (whole && !Diag.NoCard)
        {
            loading = LoadingCard(xr, map);
            AddChild(loading);
            for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // Between the big steps of building a place, a frame is drawn: on the Quest each step takes seconds,
        // and a headset given no frame for that long shows grey in place of the loading card.
        long last = 0;
        async System.Threading.Tasks.Task Breathe(string step)
        {
            if (!whole) return;
            GD.Print($"place {map}: {step} {clock.ElapsedMilliseconds - last} ms");
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            last = clock.ElapsedMilliseconds;
        }
        Place place = null;
        // (A place that will not load gives one clear error and the stage 1 square, never a grey screen.)
        if (whole) try { place = Place.Load(map); } catch (Exception e) { GD.PrintErr($"place {map} would not load, so the stage 1 square instead: {e.Message}"); whole = false; }
        await Breathe("read");
        _c = whole ? Chunk.FromPlace(place) : Chunk.Load(_s.S("place"));
        // The ground that gives (data/deform.json): its test bogs go on before anything reads the ground.
        var deform = DeformPatch.LoadJson();
        // (Its test bogs are the stage 1 square's: a whole place keeps its own ground, as the web game's.)
        var bogs = DeformPatch.LayWallows(_c, whole ? default : deform.GetProperty("wallows"));
        // The test water (data/water.json pools): its beds cut before anything reads the ground.
        Water.Dir = whole ? $"res://data/places/{map}" : _s.S("place");
        var pools = Water.On("pools") ? Water.LayPools(_c) : new System.Collections.Generic.List<DeadIron.Sim.WaterMap.Pool>();
        if (_along >= 0) StartAlong(_along);

        await Breathe("ground data");
        Sky(xr);
        _terrain = whole ? new PlaceTerrain { Name = "Terrain" } : new Terrain { Name = "Terrain" };
        AddChild(_terrain);
        _terrain.Build(_c, _s);
        await Breathe("ground drawn");
        var trees = new Node3D { Name = whole ? "Place" : "Trees" };
        AddChild(trees);
        if (whole)
        {
            _trees = PlaceThings.Build(trees, _c.Place, _s);
            _trees?.Light(_light.toSun, _light.sun, _light.sky);
        }
        await Breathe("trees, rocks, water, buildings");
        // The barn and workshop (scripts/Barn.cs, docs/BARN.md), where the place has one.
        Barn barn = null;
        SkinLook.Roof(null, 0, 0);
        if (whole && Barn.Exported && Barn.PoseOf(_c.Place, out _))
        {
            barn = new Barn { Name = "Barn" };
            AddChild(barn);
            barn.Build(_c.Place, _s);
        }
        await Breathe("barn");
        // A game starts in the barn, as the web game's: her in its third bay, nose out, and you by the bench
        // (data/stage1.json "startAt": "barn" or "trail"; the drives and clips for the tests keep the trail's start).
        // The map's saved game (scripts/GameSave.cs): kept in a game started from the menu, taken back by its Continue.
        bool checking = _handcheck || _deskcheck || _footcheck || _hookcheck || _kitcheck || _strapcheck || _anchorcheck || _ropecheck || _shovelcheck || _bagcheck || _rumourcheck
            || _restorecheck || _rotatorcheck || _jobcheck || _cranecheck || _toolcheck || _partcheck || _inputcheck || _seatcheck || _barnCheck || _waterCheck || _mechanic || _gantryDemo || _plankDemo != null;
        if (whole && (!checking || ((_rumourcheck || _jobcheck) && _keepSave)) && _along < 0 && !_autodrive && !_chase && !_benchThenQuit && (_keepSave || (PlaceId == null && GameStart.MapId != null)))
            _saveMap = map;
        var saved = _saveMap != null && (_resume || (PlaceId == null && GameStart.Resume)) ? GameSave.Load(map) : null;
        if (saved != null) GD.Print($"save: {map} taken back ({(saved.seated ? "in her seat" : "on foot")}, {MenuPrefs.Ago(saved.savedAt)})");
        Drive.Others.Clear();
        bool inBarn = barn != null && (_startAt ?? (xr ? _s.S("startAtHeadset", _s.S("startAt", "barn")) : _s.S("startAt", "barn"))) == "barn" && _along < 0 && !_autodrive && !_chase && !_benchThenQuit;
        Vector3 footStart = default;
        float footYaw = 0;
        if (inBarn)
        {
            Barn.PoseOf(_c.Place, out var bt);
            var plan = Barn.Plan();
            var bay = plan.GetProperty("bays")[2];
            var at = Barn.ToWorld(bt, (float)bay.GetProperty("x").GetDouble(), (float)bay.GetProperty("z").GetDouble());
            float yaw = bt.Basis.GetEuler().Y;
            _c.Start = new Vector3(at.X, _c.HeightAt(at.X, at.Z), at.Z);
            _c.StartYaw = yaw;
            var st = plan.GetProperty("start");
            footStart = Barn.ToWorld(bt, (float)st.GetProperty("x").GetDouble(), (float)st.GetProperty("z").GetDouble());
            footYaw = yaw + (float)st.GetProperty("yaw").GetDouble();
            // A second truck of yours in the bay beyond hers, nose out too (data/stage1.json "secondTruck": a kind, or "" for none).
            string second = _s.S("secondTruck", "ranger");
            if (second != "" && !checking)
            {
                var b3 = plan.GetProperty("bays")[3];
                var at3 = Barn.ToWorld(bt, (float)b3.GetProperty("x").GetDouble(), (float)b3.GetProperty("z").GetDouble());
                Drive.Others.Add((second, new Vector3(at3.X, _c.HeightAt(at3.X, at3.Z), at3.Z), yaw));
            }
            // Where there are recovery jobs, the rotator stands in the first bay (docs/JOBS.md).
            if (JobWorld.Has(map) && Drive.Kind != "drover" && (!checking || _jobcheck))
            {
                var b0 = plan.GetProperty("bays")[0];
                var at0 = Barn.ToWorld(bt, (float)b0.GetProperty("x").GetDouble(), (float)b0.GetProperty("z").GetDouble());
                Drive.Others.Add(("drover", new Vector3(at0.X, _c.HeightAt(at0.X, at0.Z), at0.Z), yaw));
            }
            // (--boardcheck: two more kinds stood on the levellest ground round the barn, for the check only.)
            if (_boardcheck)
                foreach (var kind in new[] { "brock", "drover" })
                {
                    float best = 1e9f;
                    Vector3 stand = default;
                    for (float r = 24; r <= 90; r += 6)
                        for (float a = 0; a < MathF.Tau; a += 0.2f)
                        {
                            var o = Barn.ToWorld(bt, r * MathF.Sin(a), r * MathF.Cos(a));
                            if (Drive.Others.Exists(q => new Vector2(q.at.X - o.X, q.at.Z - o.Z).Length() < 16)) continue;
                            float lo = 1e9f, hi = -1e9f;
                            for (int k = 0; k < 25; k++)
                            {
                                float h = _c.HeightAt(o.X + (k % 5 - 2) * 2.5f, o.Z + (k / 5 - 2) * 2.5f);
                                lo = MathF.Min(lo, h);
                                hi = MathF.Max(hi, h);
                            }
                            if (hi - lo < best) { best = hi - lo; stand = new Vector3(o.X, _c.HeightAt(o.X, o.Z), o.Z); }
                        }
                    Drive.Others.Add((kind, stand, yaw));
                }
        }
        // (--ropecheck: a second truck of her kind 13 m behind her on the trail, for the check only.)
        if (_ropecheck)
        {
            var back = new Vector3(MathF.Sin(_c.StartYaw), 0, MathF.Cos(_c.StartYaw));
            var at2 = _c.Start + back * 13;
            Drive.Others.Add((Drive.Kind, new Vector3(at2.X, _c.HeightAt(at2.X, at2.Z), at2.Z), _c.StartYaw));
        }
        if (whole && GroundClutter.Wanted(_c.Place))
        {
            _clutter = new GroundClutter { Name = "Clutter" };
            AddChild(_clutter);
            _clutter.Build(_c.Place, _s);
            // Map pass 3: the grass by land class (its detail level's numbers); the tufts and rushes are then its.
            if (GrassField.Wanted(_c.Place, _s))
            {
                _grass = new GrassField { Name = "Grass" };
                AddChild(_grass);
                _grass.Build(_c.Place, _s);
                _clutter.LeaveGrass();
            }
        }
        else Trees.Build(trees, _c, _s);
        await Breathe("clutter");
        if (whole) GD.Print($"place {map}: loaded and built in {clock.ElapsedMilliseconds} ms");
        // (Out of the tree at once, not at the frame's end: its camera and origin were the current ones,
        // and the player's, made next, must take over. Left in, the headset drew from a camera no longer there: grey.)
        if (loading != null) { RemoveChild(loading); loading.QueueFree(); }
        Diag.Step("card removed", clock);
        Drive.LoadData();
        // Which truck (port goal 7: her kind names her data, shape and controls), falling back to the Ranger
        // for a kind not exported yet.
        Drive.Kind = TruckKind ?? _s.S("truck", "ranger");
        // (A saved game is her own kind, whatever the menu shows now.)
        if (saved != null && Drive.Exported(saved.kind)) Drive.Kind = saved.kind; else saved = null;
        if (!Drive.Exported(Drive.Kind)) { GD.PushWarning($"truck {Drive.Kind} is not exported (data/{Drive.Kind}.glb): the Ranger instead"); Drive.Kind = "ranger"; }
        var model = GD.Load<PackedScene>(Drive.ModelPath(Drive.Kind));
        var parked = PlaceTrucks(model);
        Diag.Step("trucks placed", clock);

        _player = new Player { Name = "Player" };
        AddChild(_player);
        // Stand a few metres behind the first truck, looking at her.
        var fwd = new Vector3(-MathF.Sin(_c.StartYaw), 0, -MathF.Cos(_c.StartYaw));
        if (saved != null) _player.Setup(_c, xr, new Vector3(saved.at[0], saved.at[1], saved.at[2]), saved.yaw);
        else if (inBarn) _player.Setup(_c, xr, footStart, footYaw);
        else _player.Setup(_c, xr, _c.Start - fwd * 9 + new Vector3(fwd.Z, 0, -fwd.X) * 2.5f, _c.StartYaw);
        Diag.Step("player made", clock);
        barn?.Bind(_player);
        if (_barnLights) barn?.SetLights(true);
        if (_barnCheck) { barn?.Check(); GetTree().Quit(); return; }
        if (_barnView != null && barn != null && !xr)
        {
            var eye = barn.Transform * new Vector3(_barnView[0], _barnView[1], _barnView[2]);
            _player.Look(new Vector3(eye.X, _barnView[1], eye.Z), barn.Transform.Basis.GetEuler().Y + Mathf.DegToRad(_barnView[3]), Mathf.DegToRad(_barnView[4]));
        }
        _player.Eye.MakeCurrent();
        Diag.Step("eye current", clock);
        // A veil over the eye until the frames settle: the first frames of a place draw everything for the
        // first time and on the Quest took about 5 s at 4 frames a second (the headset showed grey). The world
        // is drawn behind it, so it is ready when the veil lifts.
        if (whole && xr) { _veil = Veil(map); _player.Eye.AddChild(_veil); }

        if (_view != null && !xr) _player.Look(new Vector3(_view[0], _view[1], _view[2]), Mathf.DegToRad(_view[3]), Mathf.DegToRad(_view[4]));

        _hud = new Hud { Name = "Hud", Refresh = xr ? _s.F("refreshRate", 72) : (float)DisplayServer.ScreenGetRefreshRate() };
        if (!(_hud.Refresh > 0)) _hud.Refresh = 60;
        AddChild(_hud);
        _hud.Setup(_player, GetViewport());
        Diag.Step("readout made", clock);
        _hud.Visible = _s.B("readout", true);
        _hud.Footer = xr ? "left stick walk · right stick turn · Y or X: get in the truck · right trigger: 60 s bench drive · left menu button: menu" : "click: take the mouse · WASD walk · Shift run · C crouch · Space jump · E or click: use · F: get in · F1: all the controls · F3: readout · B: 60 s bench drive · Esc: menu";
        if (!xr)
        {
            var help = new Help { Name = "Help" };
            AddChild(help);
            // (--showhelp: the controls up at the start, for a picture.)
            if (_showHelp) Callable.From(help.Toggle).CallDeferred();
        }
        _drive = new Drive { Name = "Drive", WaterPools = pools };
        AddChild(_drive);
        // In the barn, the cans, booster and batteries stand on its bench, as in the web game (the scripted checks keep the mat).
        if (inBarn && !_toolcheck && !_partcheck && !_footcheck) _drive.BenchHomes = barn.BenchHomes();
        _drive.Resumed = saved?.truck;
        _drive.ResumedRumours = saved?.rumours;
        _drive.ResumedWrecks = saved?.wrecks;
        _drive.ResumedOthers = saved?.others;
        _drive.ResumedJobs = saved?.jobs;
        Drive.WithJobs = !checking || _jobcheck;
        Drive.WithRumours = !checking || _rumourcheck || _jobcheck || Drive.RestoreCheck == "full";
        _drive.Setup(_c, _player, _hud, model, parked, _s, _terrain, deform);
        // (Not in a casualty brought in and paid for: her owner has her back.)
        _drive.Sim.shopSeed = RumourWorld.Seed is { } deal ? (int)deal : (int)(GD.Randi() % 1000000);
        if (saved != null) GameSave.Restock(_drive.Sim, saved.shed, saved.at);
        if (saved != null && saved.seated && (saved.seat == null || _drive.Sim.trucks.ContainsKey(saved.seat))) _drive.BoardNow(saved.seat);
        if (_saveMap != null) GameSave.SaveNow = SaveGame;
        Diag.Step("truck set up", clock);
        barn?.AddWalls(_drive.Ground);
        barn?.CutGround(_terrain, _drive.Patch);
        // The overhead crane, in the world's model (sim/Gantry.cs), worked by its pendant (scripts/BarnCrane.cs).
        barn?.AddCrane(_drive.Sim, _drive.SayWorld);
        barn?.AddWorkshop(_drive.Sim);
        barn?.AddKit(_drive.Sim, _drive.SayKit, _drive.DesignOf);
        if (barn != null) { barn.Demo = _gantryDemo; barn.KitDemo = _plankDemo; }
        // The water's surface: the place's rivers and lakes and the test pools, one mesh (scripts/Water.cs).
        if (Water.On("surface"))
        {
            var water = new Water { Name = "Water" };
            AddChild(water);
            water.Build(_c, _drive.Ground.Water, Water.Dir, GetNode<Node3D>("Sun").GlobalBasis.Z);
        }
        Diag.Step("water built", clock);
        if (_waterCheck) { WaterCheck(); GetTree().Quit(); return; }
        _drive.Auto = _autodrive;
        _drive.HandCheck = _handcheck;
        _drive.DeskCheck = _deskcheck;
        _drive.FootCheck = _footcheck;
        _drive.HookCheck = _hookcheck;
        _drive.KitCheck = _kitcheck;
        _drive.StrapCheck = _strapcheck;
        _drive.AnchorCheck = _anchorcheck;
        _drive.RopeCheck = _ropecheck;
        _drive.ShovelCheck = _shovelcheck;
        _drive.BagCheck = _bagcheck;
        _drive.RumourCheck = _rumourcheck;
        _drive.RumourShots = _rumourShots;
        _drive.RumourWrecksOnly = _rumourWrecks;
        _drive.RumourCabOnly = _rumourCab;
        _drive.RotatorCheck = _rotatorcheck;
        _drive.JobCheck = _jobcheck;
        _drive.JobResumed = _resume;
        _drive.CraneCheck = _cranecheck;
        _drive.ToolCheck = _toolcheck;
        _drive.PartCheck = _partcheck;
        _drive.AskMechanic = _mechanic;
        if (_showMap) _drive.Maps.ToggleMap();
        if (_showCompass) _drive.Maps.ToggleCompass();
        if (_showTable) { _drive.LayTableIn = 20; _drive.LayTableZoom = _tableZoom; }
        _drive.InputCheck = _inputcheck;
        _drive.SeatCheck = _seatcheck;
        _drive.BoardCheck = _boardcheck;
        _drive.BoardShots = _boardShots;
        _drive.BoardResumed = saved != null;
        if (_seatLook != null) _player.SeatLook(Mathf.DegToRad(_seatLook[0]), Mathf.DegToRad(_seatLook[1]));
        _drive.Chase = _chase;
        _drive.StartView = _startView;
        _drive.Side = _side;
        _drive.WheelView = _wheelView;
        _drive.Front = _front;
        _drive.AutoSpeed = _autoSpeed;
        _drive.Via = _along >= 0 && pools.Count > 0 ? pools.FindAll(p => p.r < 10).ConvertAll(p => new Vector3((float)p.x, 0, (float)p.z)) : bogs;
        AddChild(new MenuReturn { Name = "MenuReturn", Player = _player });
        _drive.BayView = _bayView;
        if (_open != null) _drive.OpenAtStart(_open);
        _bench = new Bench { Name = "Bench" };
        AddChild(_bench);
        _bench.Setup(_player, _hud, _c, _s);
        Diag.Step("bench made", clock);
        if (_benchThenQuit) _bench.Start();
        // What the headset is drawn from, in the log (scripts/Diag.cs), only with its switches (on the headset from
        // its args file, scripts/Args.cs): a game played as usual writes nothing.
        if (Diag.Switches() != "") AddChild(new Diag { Name = "Diag", Game = this, Player = _player, C = _c, Ground = _terrain });
    }

    /// <summary>The start moved `along` m up the trail (its route measured from the point nearest the start), facing along it.</summary>
    void StartAlong(float along)
    {
        int k = 0;
        float best = float.MaxValue;
        for (int i = 0; i < _c.Route.Count; i++)
        {
            float d = new Vector2(_c.Route[i].X - _c.Start.X, _c.Route[i].Z - _c.Start.Z).Length();
            if (d < best) { best = d; k = i; }
        }
        float acc = 0;
        while (k < _c.Route.Count - 2)
        {
            float step = new Vector2(_c.Route[k + 1].X - _c.Route[k].X, _c.Route[k + 1].Z - _c.Route[k].Z).Length();
            if (acc + step >= along) break;
            acc += step;
            k++;
        }
        var a = _c.Route[k];
        var dir = (_c.Route[k + 1] - a);
        dir.Y = 0;
        dir = dir.Normalized();
        var at = a + dir * (along - acc);
        _c.Start = new Vector3(at.X, _c.HeightAt(at.X, at.Z), at.Z);
        _c.StartYaw = MathF.Atan2(-dir.X, -dir.Z);
    }

    /// <summary>
    /// The model's water (sim/Water.cs) asked at the points the web game answered when the place
    /// was exported (data/&lt;place&gt;/water.json "checks"): surface and current to 3 mm (the export rounds its points to a centimetre),
    /// depth to 5 cm (the ground here is the 1 m grid; the web reads its own finer survey in places).
    /// Points within the test pools' reach are left out (their beds are cut here only).
    /// </summary>
    void WaterCheck()
    {
        var map = _drive.Ground.Water;
        using var doc = System.Text.Json.JsonDocument.Parse(FileAccess.GetFileAsString(Water.Dir + "/water.json"));
        int n = 0, bad = 0, badDepth = 0;
        double worst = 0, worstDepth = 0;
        foreach (var c in doc.RootElement.GetProperty("checks").EnumerateArray())
        {
            double x = c[0].GetDouble(), z = c[1].GetDouble();
            bool nearPool = false;
            foreach (var p in map.Pools) if (Sim.M.len2(p.x - x, p.z - z) < p.r + 14) nearPool = true;
            if (nearPool) continue;
            n++;
            bool wet = map.At(x, z, out var surf, out var depth, out var cx, out var cz);
            if (c.GetArrayLength() == 2) { if (wet) { bad++; GD.Print($"  dry in the web, wet here at {x}, {z}"); } continue; }
            if (!wet) { bad++; GD.Print($"  wet in the web, dry here at {x}, {z}"); continue; }
            double e = Math.Max(Math.Abs(surf - c[2].GetDouble()), Math.Max(Math.Abs(cx - c[4].GetDouble()), Math.Abs(cz - c[5].GetDouble())));
            worst = Math.Max(worst, e);
            if (e > 0.003) bad++;
            double ed = Math.Abs(depth - c[3].GetDouble());
            worstDepth = Math.Max(worstDepth, ed);
            if (ed > 0.05) badDepth++;
        }
        GD.Print($"watercheck: {n} points, {bad} differ in surface or current (worst {worst * 1000:0.0} mm), {badDepth} in depth by more than 5 cm (worst {worstDepth * 100:0.0} cm) {(bad == 0 ? "PASS" : "FAIL")}");
    }

    /// <summary>The headset if there is one: OpenXR, its refresh rate, the viewport handed to it.</summary>
    Node3D _veil;
    int _veilCalm;
    double _veilAge;

    /// <summary>Lifts the veil once 30 frames running are quick, or after 15 s whatever happens.</summary>
    void UpdateVeil(double delta)
    {
        if (_veil == null) return;
        _veilAge += delta;
        _veilCalm = delta < 0.03 ? _veilCalm + 1 : 0;
        if (_veilCalm < 30 && _veilAge < 15) return;
        GD.Print($"veil lifted after {_veilAge:0.0} s");
        _veil.QueueFree();
        _veil = null;
    }

    /// <summary>A dark sphere round the eye, drawn over everything, with the loading words on it.</summary>
    static Node3D Veil(string map)
    {
        string name = MapInfo.Load().Find(m => m.Id == map)?.Name ?? map;
        var root = new Node3D { Name = "Veil" };
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.07f, 0.07f, 0.05f),
            NoDepthTest = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled, RenderPriority = 120,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        root.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 3, Height = 6, RadialSegments = 16, Rings = 8 }, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        root.AddChild(new Label3D
        {
            Text = $"LOADING {name.ToUpperInvariant()}…", FontSize = 64, PixelSize = 0.0018f, Position = new Vector3(0, -0.1f, -2.2f),
            Modulate = new Color(0.96f, 0.62f, 0.2f), Shaded = false, OutlineSize = 0, NoDepthTest = true, RenderPriority = 127,
        });
        return root;
    }

    /// <summary>"Loading <map>…" on a dark card in front of you (headset or screen), while a place is built.</summary>
    static Node3D LoadingCard(bool xr, string map)
    {
        string name = MapInfo.Load().Find(m => m.Id == map)?.Name ?? map;
        var root = new Node3D { Name = "Loading" };
        var card = new Node3D { Position = new Vector3(0, 1.5f, -2.2f) };
        if (xr)
        {
            // In the headset the card goes with the head, inside a dark sphere: the tracking space's origin
            // (where a card stood before) can be metres from where the player sits, and was never seen.
            var origin = new XROrigin3D { Name = "LoadingOrigin", Current = true };
            root.AddChild(origin);
            var head = new XRCamera3D { Name = "Head", Current = true };
            origin.AddChild(head);
            head.AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 4, Height = 8, RadialSegments = 16, Rings = 8 },
                MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.03f, 0.03f, 0.025f), CullMode = BaseMaterial3D.CullModeEnum.Disabled },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            card.Position = new Vector3(0, -0.1f, -2.2f);
            head.AddChild(card);
        }
        else
        {
            root.AddChild(new Camera3D { Name = "Eye", Current = true, Position = new Vector3(0, 1.6f, 0) });
            root.AddChild(card);
        }
        card.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(1.6f, 0.5f) },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.07f, 0.07f, 0.05f) },
        });
        card.AddChild(new Label3D
        {
            Text = $"LOADING {name.ToUpperInvariant()}…", FontSize = 64, PixelSize = 0.0018f, Position = new Vector3(0, 0.04f, 0.01f),
            Modulate = new Color(0.96f, 0.62f, 0.2f), Shaded = false, OutlineSize = 0,
        });
        card.AddChild(new Label3D
        {
            Text = "This takes a little while on the headset.", FontSize = 40, PixelSize = 0.0014f, Position = new Vector3(0, -0.1f, 0.01f),
            Modulate = new Color(0.85f, 0.85f, 0.8f), Shaded = false, OutlineSize = 0,
        });
        return root;
    }

    /// <summary>
    /// The headset's picture (the menu's too, scripts/menu/StartMenu.cs). Its sharpness (the grainy look a few
    /// metres off, 14 Dec 2026): each eye's picture is drawn at the headset's recommended size times renderScale (the
    /// menu's Headset sharpness; a Quest 3's 1680 x 1760 at 1, about 1.2 matching its screen) and never drawn smaller
    /// and stretched: project.godot turns off the OpenXR vendors plugin's Meta dynamic resolution (on by default),
    /// which drew it smaller, "somewhat pixelated", whenever the graphics chip was busy, as a whole map kept it.
    /// Instead foveation takes the load off the picture's edges, drawn coarser than its middle by the headset's own
    /// density map: that is used only with the viewport's VRS mode XR (before, the level was set and drew nothing).
    /// </summary>
    public static void HeadsetPicture(OpenXRInterface xr, Viewport vp, Settings s)
    {
        vp.Msaa3D = s.I("msaaQuest", 2) >= 4 || Diag.Msaa4 ? Viewport.Msaa.Msaa4X : Viewport.Msaa.Msaa2X;
        vp.Scaling3DScale = 1;
        xr.RenderTargetSizeMultiplier = Diag.Rts > 0 ? Diag.Rts : Math.Clamp(s.F("renderScale", 1), 0.5f, 2f);
        vp.VrsMode = (s.B("foveation", true) || Diag.Vrs) && !Diag.NoVrs ? Viewport.VrsModeEnum.XR : Viewport.VrsModeEnum.Disabled;
        xr.FoveationLevel = Math.Clamp(s.I("foveationLevel", 3), 0, 3);
        xr.FoveationDynamic = s.B("foveationDynamic", true);
    }

    bool StartXr()
    {
        // (--fakexr: the headset's nodes without a headset, scripts/Diag.cs.)
        if (Diag.FakeXr) return true;
        if (Diag.StartMobileVr(GetViewport())) return true;
        var xr = XRServer.FindInterface("OpenXR") as OpenXRInterface;
        if (xr == null || !xr.IsInitialized()) return false;
        var vp = GetViewport();
        vp.UseXR = true;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        HeadsetPicture(xr, vp, _s);
        if (Diag.Msaa0) vp.Msaa3D = Viewport.Msaa.Disabled;
        if (Diag.Scale1) { vp.Scaling3DScale = 1; vp.Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear; }
        // (The grey picture after a map loaded: project.godot keeps xr/openxr/foveation_with_subsampled_images
        // off. Godot 4.7 has it on by default, and with this viewport's VRS mode not XR the game draws its pictures
        // full size while the headset reads them as foveation's squeezed ones: right while the headset's dynamic
        // foveation rests at level 0, one flat grey once it rises under load (a whole map). Godot issue 123406,
        // fixed in 4.8. --sub puts it back on and --fovfixed=N holds foveation at level N (0-3), to test it.)
        if (Diag.Sub) xr.FoveationWithSubsampledImages = true;
        if (Diag.FovFixed >= 0) { xr.FoveationDynamic = false; xr.FoveationLevel = Diag.FovFixed; }
        xr.SessionBegun += () =>
        {
            float want = _s.F("refreshRate", 72);
            foreach (var r in xr.GetAvailableDisplayRefreshRates())
                if (Mathf.IsEqualApprox((float)r.AsDouble(), want)) xr.DisplayRefreshRate = want;
            GD.Print($"XR session: refresh {xr.DisplayRefreshRate} Hz");
        };
        return true;
    }

    /// <summary>The grown trees' light (scripts/TreeField.cs): the way to the sun, its light and the sky's (linear).</summary>
    (Vector3 toSun, Vector3 sun, Vector3 sky) _light;

    void Sky(bool xr)
    {
        if (_c.Place != null && _s.B("grownTrees", true) && !Args.User.Contains("--oldtrees") && ClearSky(xr)) return;
        var sky = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color(0.32f, 0.5f, 0.78f),
            SkyHorizonColor = new Color(0.72f, 0.78f, 0.84f),
            GroundHorizonColor = new Color(0.55f, 0.55f, 0.52f),
            GroundBottomColor = new Color(0.3f, 0.3f, 0.28f),
        };
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = sky, ProcessMode = Godot.Sky.ProcessModeEnum.Quality, RadianceSize = Godot.Sky.RadianceSizeEnum.Size64 },
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightEnergy = 0.9f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
            FogEnabled = true,
            FogMode = Godot.Environment.FogModeEnum.Depth,
            FogLightColor = new Color(0.7f, 0.76f, 0.84f),
            FogDepthBegin = _c.Place != null ? _s.F("placeFogStart", 1400) : _s.F("fogStart", 900),
            FogDepthEnd = _c.Place != null ? _s.F("placeFogEnd", 3400) : _s.F("fogEnd", 2600),
        };
        AddChild(new WorldEnvironment { Environment = env });
        var sun = new DirectionalLight3D
        {
            Name = "Sun",
            Rotation = new Vector3(Mathf.DegToRad(-50), Mathf.DegToRad(-35), 0),
            LightEnergy = 1.1f,
            ShadowEnabled = xr ? _s.B("questShadows") : _s.B("pcShadows", true),
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal,
            DirectionalShadowMaxDistance = _s.F("shadowRange", 80),
        };
        AddChild(sun);
    }

    /// <summary>Flowduro's clear midday light, sky and haze (data/look.json), on the places it names; false on any other.</summary>
    bool ClearSky(bool xr)
    {
        var j = Json.ParseString(FileAccess.GetFileAsString("res://data/look.json")).AsGodotDictionary();
        if (!j["places"].AsStringArray().Contains(_c.Place.Id)) return false;
        _light = ClearSkyOn(this, j, xr ? _s.B("questShadows") : _s.B("pcShadows", true), _s.F("shadowRange", 80));
        return true;
    }

    /// <summary>That light, sky and haze hung on a node (scripts/LookBench.cs too).</summary>
    public static (Vector3 toSun, Vector3 sun, Vector3 sky) ClearSkyOn(Node on, Godot.Collections.Dictionary j, bool shadows, float range)
    {
        float F(string k) => (float)j[k].AsDouble();
        Color C(string k) { var a = j[k].AsFloat32Array(); return new Color(a[0], a[1], a[2]); }
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = new PanoramaSkyMaterial { Panorama = GD.Load<Texture2D>(j["picture"].AsString()) }, RadianceSize = Godot.Sky.RadianceSizeEnum.Size64 },
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = C("skyLight"),
            AmbientLightEnergy = F("skyLightEnergy"),
            ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = F("exposure"),
            FogEnabled = true,
            FogMode = Godot.Environment.FogModeEnum.Depth,
            FogLightColor = C("haze"),
            FogDepthBegin = F("hazeFrom"),
            FogDepthEnd = F("hazeFull"),
            FogDensity = F("hazeMost"),
            FogSkyAffect = 0,
        };
        on.AddChild(new WorldEnvironment { Environment = env });
        var turn = j["sunTurn"].AsFloat32Array();
        var sun = new DirectionalLight3D
        {
            Name = "Sun",
            Rotation = new Vector3(Mathf.DegToRad(turn[0]), Mathf.DegToRad(turn[1]), 0),
            LightColor = C("sun"),
            LightEnergy = F("sunEnergy"),
            ShadowEnabled = shadows,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Orthogonal,
            DirectionalShadowMaxDistance = range,
        };
        on.AddChild(sun);
        Vector3 L(Color c, float k) { c = c.SrgbToLinear(); return new Vector3(c.R, c.G, c.B) * k; }
        SkinLook.See(L(C("skyTop"), 1), L(C("skyHorizon"), 1), new Vector3(0.10f, 0.09f, 0.055f));
        return (sun.Basis.Z, L(C("sun"), F("sunEnergy")), L(C("skyLight"), F("skyLightEnergy")));
    }

    /// <summary>
    /// The merged Ranger standing along the trail beside the track, `trucks` less one of her (the
    /// first, at the start, is the one you drive: scripts/Drive.cs). Returns where each stands
    /// (her model's frame: her centre of mass), so the driven one finds them solid.
    /// </summary>
    System.Collections.Generic.List<Transform3D> PlaceTrucks(PackedScene scene)
    {
        var placed = new System.Collections.Generic.List<Transform3D>();
        var src = scene.Instantiate<Node3D>();
        // (Her wheels come in her model on their own, for the driven truck: hung at rest for these.)
        Drive.RestWheels(src, Sim.Data.Pack(Drive.Kind).spec);
        ControlData.PlaceAtRest(src, Drive.ControlsData(Drive.Kind));
        EngineBay.PlaceAtRest(src, Drive.ControlsPath);
        // (A tracked kind's road wheels and tracks are drawn apart from her shape: put in standing, scripts/TrackGear.cs.)
        if (Sim.Data.Pack(Drive.Kind).spec.track != null && TrackGear.Exported(Drive.Kind)) src.AddChild(TrackGear.AtRest(Drive.Kind, Sim.Data.Pack(Drive.Kind).spec));
        TruckParts.PlaceAtRest(src, Drive.ControlsPath, Drive.Kind);
        Movers.PlaceAtRest(src, Drive.ControlsPath);
        var merged = TruckMerge.Merge(src);
        src.Free();
        var skin = TruckSkin.Parked(Drive.Kind);
        // Her model's origin is her body as the web game posed her; stand her lowest point (the
        // tyres) on the ground, a few centimetres in.
        float lift = -merged.Mesh.GetAabb().Position.Y - 0.04f;
        int n = _s.I("trucks", 7);
        float spacing = _s.F("truckSpacing", 45);
        var holder = new Node3D { Name = "Trucks" };
        AddChild(holder);
        float along = 0;
        int ri = 0;
        for (int k = 1; k < n; k++)
        {
            Vector3 at;
            float yaw;
            if (_c.Route.Count < 2)
            {
                // (A place with no route, as the trial ground: a row beside the start.)
                at = _c.Start + new Vector3(8 * k, 0, 0);
                yaw = 0;
            }
            else
            {
                // Walk the trail `spacing` metres further and stand her 4 m to one side.
                along += spacing;
                float d = 0;
                while (ri < _c.Route.Count - 2 && d < spacing) { d += (_c.Route[ri + 1] - _c.Route[ri]).Length(); ri++; }
                var dir = (_c.Route[Math.Min(ri + 1, _c.Route.Count - 1)] - _c.Route[ri]).Normalized();
                var side = new Vector3(-dir.Z, 0, dir.X) * (k % 2 == 0 ? 4 : -4);
                at = _c.Route[ri] + side;
                yaw = MathF.Atan2(-dir.X, -dir.Z);
            }
            at.Y = _c.HeightAt(at.X, at.Z);
            var t = (MeshInstance3D)merged.Duplicate();
            t.Mesh = merged.Mesh;
            t.Position = at + Vector3.Up * lift;
            t.Rotation = new Vector3(0, yaw, 0);
            t.Name = $"Truck{k}";
            holder.AddChild(t);
            Cel.Ink(t);
            skin?.Node(t);
            placed.Add(t.Transform);
        }
        merged.Free();
        return placed;
    }

    /// <summary>The game as it stands into the map's save (scripts/GameSave.cs).</summary>
    void SaveGame()
    {
        if (_saveMap == null || _drive?.Truck == null || _player == null) return;
        var (at, yaw) = _player.Where();
        GameSave.Write(new GameSave.Data { map = _saveMap, kind = Drive.Kind, time = _drive.Time, seated = _drive.Seated, at = new[] { at.X, at.Y, at.Z }, yaw = yaw, truck = _drive.Truck, others = _drive.OtherOwn(), seat = _drive.SeatedIn,
            shed = GameSave.ShedOf(_drive.Sim), rumours = _drive.Rumours?.R.S, wrecks = _drive.Rumours?.Woken(), jobs = _drive.Rumours?.Jobs?.J.S });
        _sinceSave = 0;
    }

    public override void _Notification(int what)
    {
        // (The headset puts a game away without warning: its menu button, taking it off, another app.)
        if (what == NotificationWMCloseRequest || what == NotificationApplicationPaused || what == NotificationApplicationFocusOut) SaveGame();
    }

    public override void _ExitTree()
    {
        if (GameSave.SaveNow == (System.Action)SaveGame) GameSave.SaveNow = null;
    }

    public override void _Process(double delta)
    {
        if (_saveMap != null && _drive != null && (_sinceSave += delta) >= _s.F("saveEvery", 60)) SaveGame();
        if (_drive == null) return;   // (still building the place behind the loading card)
        _frame++;
        UpdateVeil(delta);
        _terrain.Update(_player.Eye.GlobalPosition);
        _clutter?.Update(_player.Eye.GlobalPosition);
        _grass?.Update(_player.Eye.GlobalPosition);
        _trees?.Update(_player.Eye.GlobalPosition);
        if (_shot != null && (_shotAt >= 0 ? _drive.Time >= _shotAt : _frame == 30))
        {
            var img = GetViewport().GetTexture().GetImage();
            img.SavePng(_shot);
            if (_grass != null) GD.Print($"grass: {_grass.Count} clumps drawn, eye at {_player.Eye.GlobalPosition}");
            if (_trees != null) GD.Print($"trees: {_trees.Drawn}");
            GD.Print($"drawn: {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} draw calls, {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame)} triangles, {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalObjectsInFrame)} objects{(Cel.On ? " (cel look)" : "")}, her body at {_drive.BodyAt}");
            GD.Print($"saved {_shot}");
            SaveGame();
            GetTree().Quit();
        }
        if (_framesDir != null && _drive.Time >= _framesFrom)
        {
            if (_drive.Time > _framesTo) { GD.Print($"saved {_framesSaved} frames"); GetTree().Quit(); return; }
            GetViewport().GetTexture().GetImage().SavePng($"{_framesDir}/f{_framesSaved++:0000}.png");
        }
        if (_benchThenQuit && !_bench.Running && _frame > 10)
        {
            GD.Print(_bench.Result);
            GetTree().Quit();
        }
    }
}
