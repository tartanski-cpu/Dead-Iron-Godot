using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace DeadIron;

/// <summary>
/// The hand tools heard (the web game's audio/toolAudio.ts and toolSamples.ts over the same CC0 recordings; numbers and
/// pieces in data/audio/tools/tools.json): loops faded with the work, and single blows, clicks and strokes. The grinder's
/// motor winds up, sags under load and coasts down.
/// </summary>
public sealed partial class ToolSounds : Node3D
{
    sealed class Set { public string file { get; set; } public double gain { get; set; } public double? most { get; set; } public double[][] pieces { get; set; } public AudioStreamWav[] Cut; }
    sealed class Table
    {
        public int rate { get; set; }
        public double volume { get; set; } public double @ref { get; set; } public double spread { get; set; } public double spinUp { get; set; } public double coast { get; set; } public double drag { get; set; }
        public double idle { get; set; } public double fade { get; set; } public double freeLevel { get; set; } public double freeRate { get; set; }
        public Dictionary<string, Set> sets { get; set; }
    }
    static Table _table;

    sealed class Loop { public AudioStreamPlayer3D P; public double Level; }
    readonly Dictionary<string, Loop> _loops = new();
    readonly AudioStreamPlayer3D[] _shots = new AudioStreamPlayer3D[6];
    int _next;
    double _motor, _beat;
    readonly Random _rnd = new();
    readonly string[] _act = new string[2];

    public override void _Ready()
    {
        _table ??= Load();
        TopLevel = true;
        foreach (var use in new[] { "grinder", "spin", "welder", "brush", "spray", "rattle" })
        {
            var p = Player();
            p.Stream = _table.sets[use].Cut[0];
            _loops[use] = new Loop { P = p };
        }
        for (int i = 0; i < _shots.Length; i++) _shots[i] = Player();
    }

    AudioStreamPlayer3D Player()
    {
        var p = new AudioStreamPlayer3D { UnitSize = (float)_table.@ref, MaxDistance = 60, AttenuationFilterCutoffHz = 20500, MaxDb = 3 };
        AddChild(p);
        return p;
    }

    static Table Load()
    {
        var t = JsonSerializer.Deserialize<Table>(Godot.FileAccess.GetFileAsString("res://data/audio/tools/tools.json"));
        foreach (var s in t.sets.Values)
        {
            var all = Godot.FileAccess.GetFileAsBytes($"res://data/audio/tools/{s.file}.pcm16");
            s.Cut = s.pieces.Select(p =>
            {
                int from = Math.Min(all.Length, (int)(p[0] * t.rate) * 2), n = Math.Min(all.Length - from, (int)(p[1] * t.rate) * 2);
                bool loop = s.pieces.Length == 1 && s.most == null;
                return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = t.rate, Data = all[from..(from + n)], LoopMode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled, LoopEnd = n / 2 };
            }).ToArray();
        }
        return t;
    }

    /// <summary>One piece of a set at a place: one about as strong as asked for, a little off its own speed.</summary>
    public void Play(string use, Vector3 at, double gain = 1, double strength = 1)
    {
        var s = _table.sets[use];
        var near = Enumerable.Range(0, s.pieces.Length).Where(i => Math.Abs(s.pieces[i][2] - strength) < 0.35).ToArray();
        int k = near.Length > 0 ? near[_rnd.Next(near.Length)] : _rnd.Next(s.pieces.Length);
        var p = _shots[_next++ % _shots.Length];
        p.GlobalPosition = at;
        p.Stream = s.Cut[k];
        p.PitchScale = (float)(1 + _table.spread * (_rnd.NextDouble() * 2 - 1));
        p.VolumeDb = Mathf.LinearToDb((float)(gain * s.gain * _table.volume));
        p.Play();
    }

    void Set_(string use, double level, double rate, double tau, Vector3 at, double dt)
    {
        var l = _loops[use];
        l.Level += (level - l.Level) * (1 - Math.Exp(-dt / tau));
        if (l.Level < 0.002 && level <= 0) { l.Level = 0; if (l.P.Playing) l.P.Stop(); return; }
        if (at != default) l.P.GlobalPosition = at;
        l.P.VolumeDb = Mathf.LinearToDb((float)(Math.Max(1e-4, l.Level) * _table.sets[use].gain * _table.volume));
        l.P.PitchScale = (float)Math.Max(0.05, rate);
        if (!l.P.Playing) l.P.Play((float)(_rnd.NextDouble() * l.P.Stream.GetLength() * 0.8));
    }

    /// <summary>Each frame: what each hand's tool is doing.</summary>
    public void Update(Toolkit.Job[] jobs, bool[] struck, double dt)
    {
        var T = _table;
        double grind = 0, weld = 0, brush = 0, spray = 0, rattle = 0;
        bool grinder = false, bites = false;
        Vector3 at = default;
        _beat += dt;
        for (int h = 0; h < 2; h++)
        {
            var j = jobs[h];
            string act = j.On ? $"{j.Kind} {j.Act}" : null;
            bool began = act != null && act != _act[h];
            _act[h] = act;
            if (act == null) continue;
            at = j.At;
            switch (j.Kind)
            {
                case "grinder" when j.Act == "restore": grinder = true; if (j.Biting) { bites = true; grind = j.Surface == "hole" ? 0.2 : 1; } break;
                case "welder" when j.Act == "restore": weld = j.Biting ? 1 : 0; break;
                case "brush": brush = j.Biting ? 1 : T.idle; break;
                case "primer" or "paint": spray = j.Biting ? 1 : 0.8; break;
                case "spray": spray = 0.9; break;
                case "tyreGauge" when j.Act == "deflate": spray = 0.7; break;
                case "impact": rattle = j.Biting ? 1 : T.freeLevel; break;
                case "hammer": if (struck[h]) Play(j.Biting ? "dent" : "straight", j.At, 1, 0.6 + 0.4 * _rnd.NextDouble()); break;
                case "spanner" or "screwdriver" when j.Act == "bolt": if (began) Play("clink", j.At, 0.5); if (j.Kind == "spanner" && _beat > 0.22) { _beat = 0; Play("ratchet", j.At, 0.8); } break;
                case "pump": if (began || _beat > 0.75) { _beat = 0; Play("pump", j.At); } break;
                case "jack": if (j.Act == "jackUp" && (began || _beat > 0.6)) { _beat = 0; Play("ratchet", j.At, 0.6, 0.8); } break;
                case "screwdriver" when j.Act == "cleanPoints": if (began || _beat > 0.3) { _beat = 0; Play("tick", j.At, 0.4); } break;
                default: if (began && j.Act is "click" or "rebuild") Play("clink", j.At, 0.6); else if (j.Act == "rebuild" && _beat > 0.7) { _beat = 0; Play(_rnd.Next(2) == 0 ? "ratchet" : "clink", j.At, 0.6); } break;
            }
        }
        double want = grinder ? 1 - T.drag * grind : 0;
        _motor += (want - _motor) * Math.Min(1, (want > _motor ? 2.5 / T.spinUp : 2.5 / T.coast) * dt);
        if (_motor < 0.003) _motor = 0;
        Set_("spin", _motor > 0 ? Math.Min(1, _motor * 2) * (bites ? T.idle : 1) : 0, 0.15 + 0.85 * _motor, 0.08, at, dt);
        Set_("grinder", grind * Math.Min(1, _motor * 1.5), 0.9 + 0.1 * _motor, 0.1, at, dt);
        Set_("welder", weld, 1, T.fade, at, dt);
        Set_("brush", brush, 1, T.fade, at, dt);
        Set_("spray", spray, 1, T.fade, at, dt);
        Set_("rattle", rattle, rattle >= 1 ? 1 : T.freeRate, 0.03, at, dt);
    }
}
