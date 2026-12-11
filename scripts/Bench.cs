using System;
using System.Collections.Generic;
using System.Text;
using Godot;

namespace DeadIron;

/// <summary>
/// The bench drive: carries you along the trail at a truck's pace for `benchSeconds`, at cab
/// height, recording every frame. Its result stays on the readout and is printed to the log
/// (`adb logcat -s godot` on the Quest) and written to user://bench.txt.
/// Desktop: B. Headset: right trigger or A.
/// </summary>
public partial class Bench : Node
{
    Player _p;
    Hud _hud;
    Chunk _c;
    float _secs, _speed, _eye;
    bool _running;
    float _t, _along, _yaw;
    readonly List<float> _ms = new(), _cpu = new(), _gpu = new();
    int _drawsMax, _primsMax;
    float[] _cum;
    public string Result = "";

    public void Setup(Player p, Hud hud, Chunk c, Settings s)
    {
        _p = p; _hud = hud; _c = c;
        _secs = s.F("benchSeconds", 60);
        _speed = s.F("benchSpeed", 7);
        _eye = s.F("eyeHeightBench", 2.1f);
        _cum = new float[c.Route.Count];
        for (int i = 1; i < c.Route.Count; i++) _cum[i] = _cum[i - 1] + Flat(c.Route[i] - c.Route[i - 1]).Length();
    }

    static Vector3 Flat(Vector3 v) => new(v.X, 0, v.Z);

    public bool Running => _running;

    public void Start()
    {
        if (_running || _c.Route.Count < 2) return;
        _running = true;
        _t = 0; _along = 0;
        _ms.Clear(); _cpu.Clear(); _gpu.Clear();
        _drawsMax = 0; _primsMax = 0;
        _p.Driven = true;
        _yaw = Heading(0);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey k && k.Pressed && !k.Echo && k.Keycode == Key.B && !_p.Seated) Start();
    }

    bool _triggerWas;

    public override void _Process(double delta)
    {
        if (_p.Xr && _p.Right != null)
        {
            bool down = _p.Right.IsButtonPressed("trigger_click") || _p.Right.IsButtonPressed("ax_button");
            if (down && !_triggerWas && !_p.Seated) Start();
            _triggerWas = down;
        }
        if (!_running) return;
        float dt = (float)delta;
        if (_t > 0.5f)
        {
            // (The first half second is left out: the drive's own start.)
            _ms.Add(dt * 1000f);
            _cpu.Add(_hud.LastCpu);
            _gpu.Add(_hud.LastGpu);
            _drawsMax = Math.Max(_drawsMax, _hud.LastDraws);
            _primsMax = Math.Max(_primsMax, _hud.LastPrims);
        }
        _t += dt;
        _along += _speed * dt;
        var at = PointAt(_along);
        at.Y = _c.HeightAt(at.X, at.Z);
        // Steer smoothly towards the trail's heading a few metres ahead, as a driver does.
        float want = Heading(_along + 8);
        _yaw = Mathf.LerpAngle(_yaw, want, 1 - MathF.Exp(-dt * 1.5f));
        _p.Carry(at, _yaw, _eye);
        _hud.Extra = $"bench drive {_t:0}/{_secs:0} s";
        if (_t >= _secs || _along >= _cum[^1] - 10) Finish();
    }

    Vector3 PointAt(float d)
    {
        int i = Array.BinarySearch(_cum, d);
        if (i < 0) i = ~i - 1;
        i = Math.Clamp(i, 0, _cum.Length - 2);
        float seg = _cum[i + 1] - _cum[i];
        float f = seg > 0 ? (d - _cum[i]) / seg : 0;
        return _c.Route[i].Lerp(_c.Route[i + 1], Mathf.Clamp(f, 0, 1));
    }

    float Heading(float d)
    {
        var a = PointAt(d);
        var b = PointAt(d + 4);
        var dir = Flat(b - a);
        // Facing -z is yaw 0; Godot's yaw turns -z towards -x.
        return MathF.Atan2(-dir.X, -dir.Z);
    }

    void Finish()
    {
        _running = false;
        _p.Driven = false;
        var sorted = new List<float>(_ms);
        sorted.Sort();
        float sum = 0; foreach (var v in _ms) sum += v;
        float secs = sum / 1000f;
        float budget = 1000f / _hud.Refresh;
        int late = 0; foreach (var v in _ms) if (v > budget * 1.5f) late++;
        float p99 = sorted.Count > 0 ? sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * 0.99f))] : 0;
        float worst = sorted.Count > 0 ? sorted[^1] : 0;
        float Mean(List<float> l) { float s = 0; foreach (var v in l) s += v; return l.Count > 0 ? s / l.Count : 0; }
        var sb = new StringBuilder();
        sb.Append($"BENCH {DateTime.Now:yyyy-MM-dd HH:mm} {(_p.Xr ? "headset" : "desktop")} {_hud.Refresh:0} Hz: ");
        sb.Append($"{_ms.Count / secs:0.0} fps mean, frame {sum / _ms.Count:0.0} ms, 1% {p99:0.0} ms, worst {worst:0.0} ms, ");
        sb.Append($"late {late} ({late / secs:0.00}/s), cpu {Mean(_cpu):0.0} ms, gpu {Mean(_gpu):0.0} ms, draws max {_drawsMax}, tris max {_primsMax / 1000}k");
        Result = sb.ToString();
        GD.Print(Result);
        using (var f = FileAccess.Open("user://bench.txt", FileAccess.ModeFlags.ReadWrite) ?? FileAccess.Open("user://bench.txt", FileAccess.ModeFlags.Write))
        {
            f.SeekEnd();
            f.StoreLine(Result);
        }
        _hud.Extra = "Last bench:\n" + Wrap(Result);
    }

    static string Wrap(string s) => s.Replace(", cpu", ",\ncpu").Replace(": ", ":\n");
}
