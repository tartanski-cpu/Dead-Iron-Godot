using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Godot;
using DeadIron.Sim;
using DeadIron.Sound;

namespace DeadIron;

/// <summary>
/// Her engine heard: the web game's engine sound (sound/EngineSound.cs, carried across node for node) made on
/// its own thread and played through one stereo AudioStreamGenerator. The game hands over her state and where
/// your ears are once a frame (`Post`); the sound's thread takes them at the start of the next 128-frame block,
/// as the browser's audio thread takes what the page set, and keeps the generator's buffer full whatever the
/// frame rate does. So a slow frame never starves the sound.
///
/// The pan and distance are the web game's own (its PannerNode's equal power and inverse distance), worked
/// out in the sound: the player is not an AudioStreamPlayer3D and no Godot bus effect is in the way.
/// </summary>
public partial class EngineAudio : Node
{
    struct Post_ { public EngineFrame e; public ChassisFrame c; public WaterSound.Frame w; public double lx, ly, lz, fx, fy, fz, ux, uy, uz; }

    /// <summary>The recordings, decoded once (by the browser's own decoder: tools/audio/decode.cjs) and shared by every truck.</summary>
    static Dictionary<string, Recording> _recs;

    EngineSound _sound;
    /// <summary>The rest of her (sound/ChassisSound.cs: tyres on the ground, springs' blows, creaks, wind), null if its recordings are missing.</summary>
    ChassisSound _chassis;
    ChassisConfig _K;
    /// <summary>The water round her and near you (sound/WaterSound.cs), null if its recordings are missing.</summary>
    WaterSound _water;
    /// <summary>The game's water frames, used in turn as the chassis frames are.</summary>
    readonly WaterSound.Frame[] _wframes = new WaterSound.Frame[16];
    int _nextW;
    ChassisTracker _tracker;
    double _lastTime = -1;
    /// <summary>Frames handed to the sound's thread, used in turn (never more than 8 wait, so 16 are never in use at once).</summary>
    readonly ChassisFrame[] _frames = new ChassisFrame[16];
    int _nextFrame;
    AudioStreamPlayer _player;
    AudioStreamGeneratorPlayback _out;
    Thread _thread;
    volatile bool _run;
    /// <summary>Not heard and not worked out: a truck neither driven nor running (its thread sleeps).</summary>
    public volatile bool Quiet;
    /// <summary>The water's and the chassis's recordings, decoded once and shared by every truck, as the engine's are.</summary>
    static readonly Dictionary<string, Recording> _shared = new();
    static Recording Shared(string path)
    {
        if (!_shared.TryGetValue(path, out var r)) _shared[path] = r = Recording.FromPcm16(Godot.FileAccess.GetFileAsBytes(path), 48000);
        return r;
    }
    readonly ConcurrentQueue<Post_> _posts = new();
    readonly Listener _ears = new();
    /// <summary>How long the sound's thread spends making a second of sound (ms), for the readout.</summary>
    public double MsPerSecond { get; private set; }
    public string Mode => _sound?.Mode ?? "none";

    public static Dictionary<string, Recording> Recordings()
    {
        if (_recs != null) return _recs;
        var r = new Dictionary<string, Recording>();
        foreach (var (name, _) in EngineSound.LOOPS) r[name] = Load(name);
        foreach (var name in EngineSound.SHOTS) r[name] = Load(name);
        r["steering"] = Load("steering");
        return _recs = r;
        static Recording Load(string name) => Recording.FromPcm16(Godot.FileAccess.GetFileAsBytes($"res://data/audio/{name}.pcm16"), 48000);
    }

    /// <summary>Her sound, for a truck of this kind.</summary>
    public void Setup(VehicleSpec T, string kind)
    {
        double rate = AudioServer.GetMixRate();
        var config = SoundConfig.FromConfigJson(Godot.FileAccess.GetFileAsString("res://data/sim/config.json"));
        _sound = new EngineSound(config, T, kind, Recordings(), rate, _ears);
        SetupChassis(config, T, rate);
        _sound.steering = new SteeringSound(SteeringSound.FromJson(Godot.FileAccess.GetFileAsString("res://data/sound.json")), Recordings()["steering"], rate);
        try
        {
            Recording rec(string id) => Shared($"res://data/audio/water/{id}.pcm16");
            _water = new WaterSound(WaterSound.FromJson(Godot.FileAccess.GetFileAsString("res://data/sound.json")), rec,
                Godot.FileAccess.GetFileAsString("res://data/audio/water/water.json"), rate, _ears);
            for (int i = 0; i < _wframes.Length; i++) _wframes[i] = new WaterSound.Frame();
        }
        catch (Exception e) { GD.PushWarning($"[sound] the water's sound did not load: {e.Message}"); _water = null; }
        var gen = new AudioStreamGenerator { MixRate = (float)rate, BufferLength = (float)Math.Max(0.05, config.latency + 0.04) };
        _player = new AudioStreamPlayer { Stream = gen, Name = "EngineSound" };
        AddChild(_player);
        _player.Play();
        _out = (AudioStreamGeneratorPlayback)_player.GetStreamPlayback();
        _run = true;
        _thread = new Thread(Loop) { Name = "engine sound", IsBackground = true, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
        GD.Print($"[sound] engine voice {_sound.Mode}, {rate} Hz, buffer {gen.BufferLength * 1000:0} ms");
    }

    /// <summary>
    /// The rest of her, as the web game's TruckAudio makes it (`heft` her mass against the Ranger's, `size` its cube
    /// root within 0.75..1.9): the ground processor with the creaks' and knocks' recorded pieces, and the tyres'
    /// recorded loops by ground (data/audio/ground, data/audio/chassis: decoded by the browser's own decoder).
    /// </summary>
    void SetupChassis(SoundConfig config, VehicleSpec T, double rate)
    {
        try
        {
            string json = Godot.FileAccess.GetFileAsString("res://data/sim/config.json");
            _K = ChassisConfig.FromConfigJson(json);
            Recording load(string dir, string id) => Shared($"res://data/audio/{dir}/{id}.pcm16");
            GroundProcessor.SAMPLES ??= ChassisSound.Pieces(_K, Godot.FileAccess.GetFileAsString("res://data/audio/chassis/creaks.json"), id => load("chassis", id), rate);
            var rolling = new Dictionary<string, (Recording, double, double)>();
            using (var table = System.Text.Json.JsonDocument.Parse(Godot.FileAccess.GetFileAsString("res://data/audio/ground/ground.json")))
                foreach (var (use, id) in _K.rolling.sets)
                {
                    // (Snow's loop is not carried across: no snow map in the port yet.)
                    if (id == null || !table.RootElement.TryGetProperty(id, out var entry) || !Godot.FileAccess.FileExists($"res://data/audio/ground/{id}.pcm16")) continue;
                    var piece = entry.GetProperty("pieces")[0];
                    rolling[use] = (load("ground", id), piece[0].GetDouble(), piece[1].GetDouble());
                }
            double heft = T.mass / Data.Config.truck.mass;
            double size = Math.Min(1.9, Math.Max(0.75, Math.Cbrt(heft)));
            _chassis = new ChassisSound(_K, config, rate, _ears, size, heft, 2654435761u, rolling);
            _tracker = new ChassisTracker(_K);
            for (int i = 0; i < _frames.Length; i++) _frames[i] = new ChassisFrame();
        }
        catch (Exception e)
        {
            GD.PushWarning($"[sound] the ground's sound did not load; she rolls in silence: {e.Message}");
            _chassis = null;
        }
    }

    /// <summary>
    /// Each frame: her state and your ears (a camera: its place, looking down its -Z, up its Y). `time`: the world's
    /// (her springs are read only when it has moved on, over the world's own time between, as the web game's);
    /// `surface`: the ground under her; `inside`: 0 heard from outside .. 1 from her shut cab.
    /// </summary>
    /// <summary>The water's state for the next Post (scripts/Drive.cs, once a frame): filled in place, then handed over with her state.</summary>
    public WaterSound.Frame WaterFrame()
    {
        if (_water == null) return null;
        var w = _wframes[_nextW];
        _nextW = (_nextW + 1) % _wframes.Length;
        return w;
    }

    /// <summary>A water frame with no water in it: a truck you are not at (the water you hear goes with the one you are).</summary>
    public WaterSound.Frame NoWater()
    {
        var w = WaterFrame();
        if (w == null) return null;
        w.swash = w.plunge = w.bow = w.speed = w.wcurrent = 0;
        w.wdist = -1;
        return w;
    }

    /// `from`: where her engine's sound comes from (world); left out, her place 1 m up, as the web game's.
    public void Post(TruckState t, double time, Transform3D ears, double gearClunk = 0, int surface = 0, double inside = 0, WaterSound.Frame water = null, Vector3? from = null)
    {
        if (_sound == null) return;
        var f = -ears.Basis.Z;
        var u = ears.Basis.Y;
        ChassisFrame c = null;
        if (_chassis != null && time != _lastTime)
        {
            double dt = time > _lastTime && _lastTime >= 0 ? time - _lastTime : 0;
            _lastTime = time;
            var feel = _tracker.Update(t, dt, surface);
            c = _frames[_nextFrame];
            _nextFrame = (_nextFrame + 1) % _frames.Length;
            ChassisSound.Fill(c, feel, _K, inside, t.pos[0], t.pos[1] + 1, t.pos[2]);
        }
        var e = EngineFrame.Of(t, time, gearClunk);
        if (from is Vector3 at) { e.x = at.X; e.y = at.Y; e.z = at.Z; }
        _posts.Enqueue(new Post_
        {
            e = e, c = c, w = water,
            lx = ears.Origin.X, ly = ears.Origin.Y, lz = ears.Origin.Z, fx = f.X, fy = f.Y, fz = f.Z, ux = u.X, uy = u.Y, uz = u.Z,
        });
        // (Never more than a few waiting: if the sound's thread has fallen behind, the oldest go.)
        while (_posts.Count > 8) _posts.TryDequeue(out _);
    }

    void Loop()
    {
        const int B = WebAudio.Block;
        var L = new float[B];
        var R = new float[B];
        var frames = new Vector2[B];
        double rate = AudioServer.GetMixRate();
        var clock = new Stopwatch();
        double busy = 0, made = 0;
        while (_run)
        {
            if (Quiet) { Thread.Sleep(20); continue; }
            int room = _out.GetFramesAvailable();
            if (room < B) { Thread.Sleep(3); continue; }
            clock.Restart();
            while (room >= B)
            {
                // What the game set since the last block (the listener as the web's `listen`: towards it by 20 ms).
                while (_posts.TryDequeue(out var p))
                {
                    double sr = rate;
                    _ears.X.SetTarget(p.lx, 0.02, sr); _ears.Y.SetTarget(p.ly, 0.02, sr); _ears.Z.SetTarget(p.lz, 0.02, sr);
                    _ears.FX.SetTarget(p.fx, 0.02, sr); _ears.FY.SetTarget(p.fy, 0.02, sr); _ears.FZ.SetTarget(p.fz, 0.02, sr);
                    _ears.UX.SetTarget(p.ux, 0.02, sr); _ears.UY.SetTarget(p.uy, 0.02, sr); _ears.UZ.SetTarget(p.uz, 0.02, sr);
                    _sound.Update(p.e);
                    if (p.c != null) _chassis.Update(p.c);
                    if (p.w != null) _water?.Update(p.w);
                }
                Array.Clear(L); Array.Clear(R);
                _sound.Render(L, R, 0);
                _chassis?.Render(L, R, 0);
                _water?.Render(L, R);
                _ears.Step();
                for (int i = 0; i < B; i++) frames[i] = new Vector2(L[i], R[i]);
                _out.PushBuffer(frames);
                room -= B;
                made += B;
            }
            busy += clock.Elapsed.TotalMilliseconds;
            if (made >= rate)
            {
                MsPerSecond = busy / (made / rate);
                busy = made = 0;
            }
        }
    }

    public override void _ExitTree()
    {
        _run = false;
        _thread?.Join(200);
    }
}
