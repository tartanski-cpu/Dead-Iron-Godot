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
    struct Post_ { public EngineFrame e; public double lx, ly, lz, fx, fy, fz, ux, uy, uz; }

    /// <summary>The recordings, decoded once (by the browser's own decoder: tools/audio/decode.cjs) and shared by every truck.</summary>
    static Dictionary<string, Recording> _recs;

    EngineSound _sound;
    AudioStreamPlayer _player;
    AudioStreamGeneratorPlayback _out;
    Thread _thread;
    volatile bool _run;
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
        _sound.steering = new SteeringSound(SteeringSound.FromJson(Godot.FileAccess.GetFileAsString("res://data/sound.json")), Recordings()["steering"], rate);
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

    /// <summary>Each frame: her state and your ears (a camera: its place, looking down its -Z, up its Y).</summary>
    public void Post(TruckState t, double time, Transform3D ears, double gearClunk = 0)
    {
        if (_sound == null) return;
        var f = -ears.Basis.Z;
        var u = ears.Basis.Y;
        _posts.Enqueue(new Post_
        {
            e = EngineFrame.Of(t, time, gearClunk),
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
                }
                Array.Clear(L); Array.Clear(R);
                _sound.Render(L, R, 0);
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
