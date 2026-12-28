using Godot;
using System;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// What flies off the metal under a tool (the web game's view/workEffects.ts): the grinder's sparks and dust, the brush's rust,
/// a spray can's mist, the welder's spatter, smoke and glare, the hammer's chips. Drawn only: numbers in restore.fx. Two draw
/// calls while there is anything in the air (sparks; dust), none otherwise.
/// </summary>
public sealed class WorkEffects
{
    sealed class Bit { public Vector3 at, v; public double age, life = 1; public float fall, drag, floor, a, size; public Color c; public bool hot; }

    sealed class Pool
    {
        public readonly Bit[] Bits;
        public int N;
        public readonly MultiMeshInstance3D Drawn;
        readonly float _size;
        public Pool(Node parent, string name, int most, float size, string shader)
        {
            _size = size;
            Bits = new Bit[most];
            for (int i = 0; i < most; i++) Bits[i] = new Bit();
            Drawn = new MultiMeshInstance3D
            {
                Name = name, TopLevel = true, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = new Aabb(-Vector3.One * 5000, Vector3.One * 10000),
                MaterialOverride = new ShaderMaterial { Shader = GD.Load<Shader>(shader) },
                Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = new QuadMesh { Size = Vector2.One * size }, InstanceCount = most + 2, VisibleInstanceCount = 0 },
            };
            parent.AddChild(Drawn);
        }
        public Bit Take(Random rnd) => N < Bits.Length ? Bits[N++] : Bits[rnd.Next(Bits.Length)];

        public void Step(float dt, Span<(Vector3 at, float size)> glare)
        {
            int n = 0;
            for (int i = 0; i < N; i++)
            {
                var b = Bits[i];
                b.age += dt;
                if (b.age >= b.life) continue;
                float k = MathF.Exp(-b.drag * dt);
                b.v = new Vector3(b.v.X * k, b.v.Y * k - b.fall * dt, b.v.Z * k);
                b.at += b.v * dt;
                if (b.at.Y < b.floor) { b.at.Y = b.floor; b.v = new Vector3(b.v.X * 0.5f, b.hot ? -b.v.Y * 0.35f : 0, b.v.Z * 0.5f); }
                (Bits[i], Bits[n]) = (Bits[n], b);
                n++;
            }
            N = n;
            var mm = Drawn.Multimesh;
            for (int i = 0; i < n; i++)
            {
                var b = Bits[i];
                float t = (float)(b.age / b.life), heat = 1 - t;
                // (A spark is a streak as long as it flies in a sixtieth of a second: shaders/sparks.gdshader.)
                float fast = b.hot ? b.v.Length() : 0;
                mm.SetInstanceTransform(i, new Transform3D(fast > 0.3f ? new Basis(Vector3.Right * 0.7f, b.v / fast * (1 + fast / 60 / _size), Vector3.Back) : Basis.Identity, b.at));
                mm.SetInstanceColor(i, b.hot ? new Color(1, Math.Min(1, 0.25f + heat * 0.85f), Math.Max(0, heat - 0.55f) * 1.6f, heat) : new Color(b.c, b.a * (t < 0.15f ? t / 0.15f : 1 - (t - 0.15f) / 0.85f)));
            }
            int m = n;
            foreach (var (at, size) in glare)
                if (size > 0) { mm.SetInstanceTransform(m, new Transform3D(Basis.Identity.Scaled(Vector3.One * size), at)); mm.SetInstanceColor(m++, new Color(0.7f, 0.85f, 1)); }
            mm.VisibleInstanceCount = m;
            Drawn.Visible = m > 0;
        }
    }

    static WorkFx F => Data.Config.restore.fx;
    static Color C(int hex) => Place.Hex(hex).SrgbToLinear();
    static readonly Color RUST = C(0x7a3e1c), GREY = C(0x8a8c88), FILLER = C(0x9ea08c), SMOKE = C(0x8c8c88);
    readonly Pool _sparks, _dust;
    readonly Random _rnd = new();
    readonly Func<float, float, float> _ground;
    readonly double[,] _owed = new double[2, 3];
    readonly (Vector3 at, float size)[] _glare = new (Vector3, float)[2];
    float _floor;
    public int Sparks => _sparks.N;
    public int Dust => _dust.N;

    public WorkEffects(Node parent, Func<float, float, float> ground)
    {
        _ground = ground;
        _sparks = new Pool(parent, "Sparks", F.most, (float)F.sparkSize, "res://shaders/sparks.gdshader");
        _dust = new Pool(parent, "WorkDust", F.most, (float)F.dustSize, "res://shaders/bits.gdshader");
    }

    float R() => (float)_rnd.NextDouble();
    int Count(int h, int key, double rate, double dt) { double v = _owed[h, key] + rate * dt; int n = (int)v; _owed[h, key] = v - n; return n; }

    void Put(Pool pool, Vector3 at, Vector3 v, float life, float fall, float drag, Color? c, float a = 1)
    {
        var b = pool.Take(_rnd);
        (b.at, b.v, b.age, b.life, b.fall, b.drag, b.c, b.a, b.hot, b.floor) = (at, v, 0, life, fall, drag, c ?? Colors.White, a, c == null, _floor);
    }

    Vector3 Cone(Vector3 axis, float spread, float speed)
    {
        var side = new Vector3(axis.Y, axis.Z, -axis.X).Cross(axis).Normalized();
        var up = axis.Cross(side);
        float t = R() * Mathf.Tau, s = MathF.Sin(spread * MathF.Sqrt(R()));
        return (axis * MathF.Sqrt(1 - s * s) + side * (MathF.Cos(t) * s) + up * (MathF.Sin(t) * s)) * speed;
    }

    /// <summary>Each frame: what each hand's tool is doing.</summary>
    public void Update(Toolkit.Job[] jobs, bool[] struck, double dt)
    {
        for (int h = 0; h < 2; h++) { _glare[h].size = 0; if (jobs[h].On && jobs[h].Act == "restore") Emit(h, jobs[h], struck[h], dt); }
        if (_sparks.N > 0 || _glare[0].size > 0 || _glare[1].size > 0 || _sparks.Drawn.Visible) _sparks.Step((float)dt, _glare);
        if (_dust.N > 0 || _dust.Drawn.Visible) _dust.Step((float)dt, default);
    }

    void Emit(int h, in Toolkit.Job w, bool strike, double dt)
    {
        var back = w.N;
        _floor = _ground(w.At.X, w.At.Z) + 0.01f;
        string s = w.Surface;
        bool bare = s == "bare" || s == "patch";
        var coat = s is "painted" or "primed" ? w.Coat.SrgbToLinear() : RUST;
        double bite = w.Biting ? 1 : 0.25;
        switch (w.Kind)
        {
            case "grinder":
                var axis = (new Vector3(-back.Z, 0, back.X) + new Vector3(1e-4f, 0, 0)).Normalized() * 0.8f + back * 0.35f + Vector3.Down * 0.25f;
                axis = axis.Normalized();
                if (s != "hole") for (int n = Count(h, 0, F.grinder.sparks * bite, dt); n > 0; n--) Put(_sparks, w.At, Cone(axis, 0.45f, (float)F.grinder.speed * (0.6f + 0.6f * R())), 0.25f + 0.5f * R(), 9.8f, 0.6f, null);
                if (!bare) for (int n = Count(h, 1, F.grinder.dust * bite, dt); n > 0; n--) Put(_dust, w.At, Cone(axis, 0.8f, 1 + R()), 0.8f + 0.8f * R(), 1.2f, 2.5f, coat, 0.55f);
                break;
            case "brush":
                double rate = bare ? F.brush.bare : s == "thick" ? F.brush.thick : F.brush.dust;
                for (int n = Count(h, 0, rate * bite, dt); n > 0; n--) Put(_dust, w.At, Cone(back, 1.1f, 0.3f + 0.5f * R()), 0.7f + 0.7f * R(), 3.5f, 2, bare ? GREY : coat, 0.7f);
                break;
            case "primer": case "paint":
                var c = w.Colour.SrgbToLinear();
                var to = w.At - w.From;
                float far = to.Length();
                if (far > 0.01f) for (int n = Count(h, 0, F.spray.mist, dt); n > 0; n--) Put(_dust, w.From, Cone(to / far, 0.16f, far / 0.18f * (0.8f + 0.4f * R())), 0.18f + 0.1f * R(), 0, 1.5f, c, 0.32f);
                for (int n = Count(h, 1, F.spray.over, dt); n > 0; n--) Put(_dust, w.At, Cone(back, 1.2f, 0.25f + 0.25f * R()), 0.6f + 0.5f * R(), -0.05f, 2, c, 0.18f);
                break;
            case "welder":
                if (!w.Biting) break;
                _glare[h] = (w.At + back * 0.01f, (float)(F.welder.glare / F.sparkSize) * (0.6f + 0.8f * R()));
                for (int n = Count(h, 0, F.welder.spatter, dt); n > 0; n--) Put(_sparks, w.At, Cone(back, 1.2f, 1 + 2.5f * R()), 0.12f + 0.3f * R(), 9.8f, 1.5f, null);
                for (int n = Count(h, 1, F.welder.smoke, dt); n > 0; n--) Put(_dust, w.At, Cone(Vector3.Up, 0.5f, 0.2f + 0.2f * R()), 1.2f + R(), -0.25f, 1.2f, SMOKE, 0.35f);
                break;
            case "hammer":
                if (strike) for (int n = 0; n < F.hammer.chips; n++) Put(_dust, w.At, Cone(back, 1, 0.8f + 1.6f * R()), 0.6f + 0.5f * R(), 9.8f, 0.8f, bare ? GREY : coat, 0.9f);
                break;
            case "patchKit":
                for (int n = Count(h, 0, F.filler.crumbs * bite, dt); n > 0; n--) Put(_dust, w.At, Cone(back, 1, 0.2f + 0.3f * R()), 0.6f, 6, 1, FILLER, 0.8f);
                break;
        }
    }
}
