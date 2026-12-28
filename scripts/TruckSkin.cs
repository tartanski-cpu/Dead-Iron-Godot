using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// How a skin is painted (the web game's view/partLook.ts and workMask.ts): for each place of the register how old it
/// looks, its colour, its rust, holes and moss, and the work done on it, handed to shaders/truck.gdshaderinc as tables
/// by place. One of these a truck, or a loose part: the whole of a truck is two draw calls whatever has been done to her
/// (one more only for the outline of the cel look).
/// </summary>
public sealed class SkinPaint
{
    const int N = 72;
    /// <summary>A texel of the work picture is one cell; the picture is as many pages of 256 x 256 as the kind's places need.</summary>
    const int PAGE = 256 * 256;

    static Shader _plain, _worn, _tyre, _glassS;
    public readonly ShaderMaterial Metal = new(), Glass = new();
    /// <summary>The cel look's outline (null with the look off).</summary>
    public readonly ShaderMaterial Ink;
    readonly Vector4[] _a = new Vector4[N], _b = new Vector4[N], _c = new Vector4[N], _d = new Vector4[N], _e = new Vector4[N], _f = new Vector4[N];
    readonly bool _tyred;
    bool _wornNow;
    // The work picture: where each worked place's cells begin, its pages, and what of the cells was last drawn.
    readonly Dictionary<int, int> _base = new();
    int _next;
    readonly List<Image> _pages = new();
    Texture2DArray _tex;
    readonly HashSet<int> _dirty = new();
    readonly Dictionary<int, (WorkMap map, int version, int holes, int turn)> _drawn = new();

    /// <summary>`kind`: of a whole truck, for how much sky each spot of her sees (scripts/SkinLook.cs); null a part alone.</summary>
    public SkinPaint(bool tyre = false, string kind = null)
    {
        _plain ??= GD.Load<Shader>("res://shaders/truck.gdshader");
        _worn ??= GD.Load<Shader>("res://shaders/truck_worn.gdshader");
        _tyre ??= GD.Load<Shader>("res://shaders/truck_tyre.gdshader");
        _glassS ??= GD.Load<Shader>("res://shaders/truck_glass.gdshader");
        _tyred = tyre;
        _wornNow = tyre;
        Metal.Shader = Cel.Of(SkinLook.Of(tyre ? _tyre : _plain));
        SkinLook.Dress(Metal, kind);
        Ink = Cel.SkinInk();
        Glass.Shader = _glassS;
        var still = new Vector4[24];
        for (int h = 0; h < 8; h++) { still[3 * h] = new Vector4(1, 0, 0, 0); still[3 * h + 1] = new Vector4(0, 1, 0, 0); still[3 * h + 2] = new Vector4(0, 0, 1, 0); }
        Hinges(still);
        var R = Data.Config.restore;
        var pal = new Vector4[16];
        for (int i = 0; i < 16 && i < R.colours.Count; i++) pal[i] = Lin(R.colours[i].colour ?? 0xffffff);
        Metal.SetShaderParameter("palette", pal);
        var (F, P) = (R.field, R.prone);
        Metal.SetShaderParameter("field_n", new Vector4((float)F.coarse, (float)F.coarseScale, (float)F.fineScale, (float)F.ragged));
        Metal.SetShaderParameter("prone_a", new Vector4((float)P.strength, (float)P.mean, (float)P.edge, (float)P.edgeWeight));
        Metal.SetShaderParameter("prone_b", new Vector4((float)P.bottom, (float)P.bottomWeight, (float)P.lowFrom, (float)P.lowTo));
        Metal.SetShaderParameter("prone_low", (float)P.low);
    }

    public void Hinges(Vector4[] rows)
    {
        Metal.SetShaderParameter("hinge", rows);
        Glass.SetShaderParameter("hinge", rows);
        Ink?.SetShaderParameter("hinge", rows);
    }

    static float L1(int v) { float c = v / 255f; return c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f); }
    static Vector4 Lin(int hex) => new(L1(hex >> 16 & 255), L1(hex >> 8 & 255), L1(hex & 255), 1);

    /// <summary>One place's look set down in the tables (the web's applyLook). `now` the world's time (bare metal dulls).</summary>
    public void Set(int n, string kind, string place, PartLook look, bool gone, double grime, WorkMap map, double now)
    {
        var D = Data.Config.decay;
        bool wreck = !look.kept;
        double rust = look.rust ?? look.age;
        double holes = look.holes ?? (wreck ? Math.Max(0, (look.age - D.holesFrom) / (1 - D.holesFrom)) : 0);
        _a[n] = new Vector4(gone ? 1 : 0, (float)RustField.HoleCut(holes), wreck ? (float)RustField.ThickCut(rust, holes) : -1, (float)RustField.BloomCut(rust));
        var tint = D.liveries[look.livery % D.liveries.Count];
        _b[n] = new Vector4((float)tint[0], (float)tint[1], (float)tint[2], (float)(D.fade * look.age));
        _c[n] = default;
        var S = Data.Config.shop;
        int cut = look.paint?.IndexOf(':') ?? -1;
        if (cut > 0)
        {
            string of = look.paint[..cut], which = look.paint[(cut + 1)..];
            int? hex = which.StartsWith("#") ? Convert.ToInt32(which[1..], 16) : S.liveries.TryGetValue(of, out var list) && int.TryParse(which, out int k) && k < list.Count ? list[k].colour : null;
            if (hex is int x)
            {
                var c = Lin(x);
                var b = Lin(S.@base.TryGetValue(of, out int bh) ? bh : 0x6b7252);
                float lum = Math.Max(0.005f, b.X * 0.3f + b.Y * 0.55f + b.Z * 0.15f);
                _c[n] = new Vector4(c.X / lum, c.Y / lum, c.Z / lum, 1);
            }
        }
        double moss = wreck ? Math.Max(0, (look.age - D.mossFrom) / (1 - D.mossFrom)) : 0;
        // (Machinery is as dirty as it is worn, till it is washed: one sound and little used shows none.)
        double dirt = grime > 0.15 ? Math.Min(1, grime) : 0;
        _d[n] = new Vector4((float)moss, Work(n, kind, place, map, holes, now), (float)dirt, 0);
    }

    /// <summary>The work on a place drawn into the picture, only the cells changed since: where its cells begin, or -1.</summary>
    float Work(int n, string kind, string place, WorkMap map, double holes, double now)
    {
        if (map == null || map.Count == 0) { _drawn.Remove(n); return -1; }
        var S = Restore.SurfaceOf(kind, place);
        if (S == null) return -1;
        int dx = S.max[0] - S.min[0] + 1, dy = S.max[1] - S.min[1] + 1, dz = S.max[2] - S.min[2] + 1;
        if (!_base.TryGetValue(n, out int at))
        {
            _base[n] = at = _next;
            _next += dx * dy * dz;
            while (_pages.Count * PAGE < _next) _pages.Add(Image.CreateEmpty(256, 256, false, Image.Format.R8));
            _tex = null;
        }
        _e[n] = new Vector4(S.min[0], S.min[1], S.min[2], 0);
        _f[n] = new Vector4(dx, dy, dz, 0);
        int h = (int)Math.Round(holes * 100), turn = (int)(now / 5);
        var was = _drawn.GetValueOrDefault(n);
        if (was.map == map && was.version == map.version && was.holes == h && was.turn == turn) return at;
        void Put(int key, int v)
        {
            var (i, j, k) = Restore.Cell(key);
            if (i < S.min[0] || j < S.min[1] || k < S.min[2] || i > S.max[0] || j > S.max[1] || k > S.max[2]) return;
            int q = at + i - S.min[0] + dx * (j - S.min[1] + dy * (k - S.min[2]));
            _pages[q >> 16].SetPixel(q & 255, q >> 8 & 255, Color.Color8((byte)v, 0, 0));
            _dirty.Add(q >> 16);
        }
        var open = Restore.HoleCells(kind, place, holes);
        double again = Data.Config.restore.rerust;
        int Value(int key)
        {
            if (!map.TryGetValue(key, out var c) || c.s < 1) return open.Contains(key) ? 5 * 32 : 0;
            return c.s * 32 + (c.s == 3 ? Math.Min(31, c.c) : c.s is 1 or 7 ? (int)Math.Round(31 * Math.Clamp((now - c.t) / again, 0, 1)) : 0);
        }
        if (was.map == map && was.holes == h && was.turn == turn && map.changed != null) foreach (int key in map.changed) Put(key, Value(key));
        else
        {
            if (was.map != map)
            {
                // (1: a square with no metal of this place in it.)
                for (int q = at; q < at + dx * dy * dz; q++) { _pages[q >> 16].SetPixel(q & 255, q >> 8 & 255, Color.Color8(1, 0, 0)); _dirty.Add(q >> 16); }
                foreach (int key in S.cells.Keys) Put(key, 0);
            }
            foreach (int key in open) if (!map.ContainsKey(key)) Put(key, 5 * 32);
            foreach (int key in map.Keys) Put(key, Value(key));
        }
        (map.changed ??= new()).Clear();
        _drawn[n] = (map, map.version, h, turn);
        return at;
    }

    /// <summary>Nothing drawn of it (a place off her).</summary>
    public void Off(int n) => _a[n] = new Vector4(1, -1, -1, -1);

    /// <summary>The tables handed over, once every place is set.</summary>
    public void Done()
    {
        bool worn = _tyred;
        for (int i = 0; i < N && !worn; i++) worn = _a[i].X < 0.5f && (_a[i].Y > 0 || _a[i].Z > 0 || _a[i].W > 0 || _d[i].X > 0 || _d[i].Y >= 0 && _f[i].X > 0 || _d[i].Z > 0);
        if (worn != _wornNow) { _wornNow = worn; Metal.Shader = Cel.Of(SkinLook.Of(worn ? _worn : _plain)); }
        Metal.SetShaderParameter("place_a", _a);
        Glass.SetShaderParameter("place_a", _a);
        Ink?.SetShaderParameter("place_a", _a);
        Metal.SetShaderParameter("place_b", _b);
        Metal.SetShaderParameter("place_c", _c);
        Metal.SetShaderParameter("place_d", _d);
        Metal.SetShaderParameter("place_e", _e);
        Metal.SetShaderParameter("place_f", _f);
        if (_pages.Count == 0) return;
        if (_tex == null)
        {
            _tex = new Texture2DArray();
            // (Two pages at least: some drivers take one for a plain picture.)
            var all = new Godot.Collections.Array<Image>(_pages);
            if (all.Count == 1) all.Add(Image.CreateEmpty(256, 256, false, Image.Format.R8));
            _tex.CreateFromImages(all);
            Metal.SetShaderParameter("work", _tex);
        }
        else foreach (int p in _dirty) _tex.UpdateLayer(_pages[p], p);
        _dirty.Clear();
    }
}

/// <summary>
/// One truck's skin (docs/RESTORE.md): her mesh (her own if she is dented, else her kind's), her paint, and how her
/// doors, bonnet and tipping cab stand, whoever draws her (her rig when you are at her, scripts/OtherTrucks.cs when not).
/// </summary>
public sealed class TruckSkin
{
    sealed class Leaf { public string id; public bool cab; public Transform3D root, rest; public double open, at; }

    static readonly Dictionary<string, TruckSkin> _all = new();
    /// <summary>A new game: none of the last one's.</summary>
    public static void Clear() { _all.Clear(); }
    public static TruckSkin Of(TruckState t)
    {
        if (_all.TryGetValue(t.id, out var s) && s.Kind == t.spec) return s;
        var m = SkinMesh.Of(t.spec);
        return m == null ? null : _all[t.id] = new TruckSkin(t, m);
    }

    sealed class Level : Ground { public override double SurveyHeight(double x, double z) => 0; public override double Softness(double x, double z) => 0; public override int Surface(double x, double z) => 2; }
    /// <summary>A kind's skin as new, for a truck that only stands there (the menu's, the bench drive's row).</summary>
    public static TruckSkin Parked(string kind)
    {
        var t = Vehicle.NewTruck(new Level(), "parked", 0, 0, 0, "healthy", kind);
        var m = SkinMesh.Of(kind);
        if (m == null) return null;
        var s = new TruckSkin(t, m);
        s.Update(t, 0, false, 0);
        return s;
    }

    public readonly string Kind;
    public readonly SkinMesh Skin;
    public readonly Vector3 D2B;
    /// <summary>How each hinge stands, in her design frame (from shut).</summary>
    public readonly Transform3D[] Turn = new Transform3D[8];
    readonly SkinPaint _paint;
    readonly List<MeshInstance3D> _nodes = new();
    readonly List<Leaf> _leaves = new();
    Transform3D _cabHinge;
    readonly double _tilt, _tiltRate;
    double _tipped;
    PressedMesh _pressed;
    string _dented = "";
    readonly Dictionary<int, int> _beaten = new();
    long _sign = -1;
    int _turn = -1;
    float _glassA = -1;
    readonly HashSet<int> _gone = new();

    TruckSkin(TruckState t, SkinMesh m)
    {
        Kind = t.spec;
        Skin = m;
        _paint = new SkinPaint(false, Kind);
        string path = Drive.ControlsPathOf(Kind);
        D2B = PartHands.D2B(path);
        var x = TruckParts.Read(path);
        var T = Data.Pack(Kind).spec;
        if (T.cabTilt != null && x.Raw.ContainsKey("cab"))
        {
            _cabHinge = TruckParts.M(x.Raw["cab"].AsGodotDictionary()["hinge"].AsGodotArray());
            (_tilt, _tiltRate) = (T.cabTilt.deg * Math.PI / 180, T.cabTilt.rate * Math.PI / 180);
        }
        var leaves = ControlData.Load(path, "outside");
        for (int h = 0; h < m.S.hinges.Count && h < 8; h++)
        {
            Turn[h] = Transform3D.Identity;
            var H = m.S.hinges[h];
            var d = H.mesh == null ? null : leaves.Find(c => c.mesh == H.mesh);
            _leaves.Add(new Leaf { id = H.id, cab = H.cab, root = d?.Root ?? Transform3D.Identity, rest = d?.MovingRest ?? Transform3D.Identity, open = d?.openAngle ?? 0, at = Open(t, H.id) ? 1 : 0 });
        }
        for (int h = m.S.hinges.Count; h < 8; h++) Turn[h] = Transform3D.Identity;
        _tipped = t.bonnet[0] ? _tilt : 0;
        Set();
    }

    /// <summary>Whether what turns on a hinge is open (scripts/EngineBay.cs HingedPanel).</summary>
    static bool Open(TruckState t, string id) => id switch
    {
        "bonnetLeft" or "bonnetLid" => t.bonnet[0], "bonnetRight" => t.bonnet[1], "gate" => t.gate, "doorLeft" => t.doors[0], "doorRight" => t.doors[1], "none" or "cab" => false, _ => t.parts.Get(id),
    };

    /// <summary>A node that draws her, for whoever wants one, to hang in her body's frame.</summary>
    public MeshInstance3D Node(Node3D body)
    {
        var n = new MeshInstance3D { Name = "Skin", Position = D2B, Mesh = _pressed?.Mesh ?? Skin.Whole };
        _nodes.RemoveAll(o => !GodotObject.IsInstanceValid(o));
        _nodes.Add(n);
        Wear(n);
        body.AddChild(n);
        Cel.InkSkin(n, Skin.Whole, _paint.Ink);
        return n;
    }

    void Wear(MeshInstance3D n)
    {
        for (int s = 0; s < n.Mesh.GetSurfaceCount(); s++) n.SetSurfaceOverrideMaterial(s, s == 0 ? _paint.Metal : _paint.Glass);
    }

    void Set()
    {
        var rows = new Vector4[24];
        for (int h = 0; h < 8; h++)
        {
            var (b, o) = (Turn[h].Basis, Turn[h].Origin);
            rows[3 * h] = new Vector4(b.X.X, b.Y.X, b.Z.X, o.X);
            rows[3 * h + 1] = new Vector4(b.X.Y, b.Y.Y, b.Z.Y, o.Y);
            rows[3 * h + 2] = new Vector4(b.X.Z, b.Y.Z, b.Z.Z, o.Z);
        }
        _paint.Hinges(rows);
    }

    /// <summary>Each frame she is drawn: her leaves swung on, and her looks set again if anything of them has changed. `inside`: you look out of her cab.</summary>
    public void Update(TruckState t, double now, bool inside, double dt)
    {
        bool moved = false;
        var cab = Transform3D.Identity;
        var back = new Transform3D(Basis.Identity, -D2B);
        var to = new Transform3D(Basis.Identity, D2B);
        if (_tilt > 0)
        {
            double want = t.bonnet[0] ? _tilt : 0, step = _tiltRate * dt, was = _tipped;
            _tipped += Math.Clamp(want - _tipped, -step, step);
            moved = _tipped != was;
            cab = back * _cabHinge * new Transform3D(new Basis(Vector3.Right, (float)-_tipped), Vector3.Zero) * _cabHinge.AffineInverse() * to;
        }
        for (int h = 1; h < _leaves.Count; h++)
        {
            var l = _leaves[h];
            double was = l.at;
            l.at += Math.Clamp((Open(t, l.id) ? 1 : 0) - l.at, -dt * 2.2, dt * 2.2);
            if (l.at != was) moved = true;
        }
        if (moved || _sign == -1)
        {
            for (int h = 1; h < _leaves.Count; h++)
            {
                var l = _leaves[h];
                if (l.id == "cab") { Turn[h] = cab; continue; }
                double a = l.at * l.at * (3 - 2 * l.at) * l.open;
                var rest = l.root * new Transform3D(Basis.Identity, l.rest.Origin);
                Turn[h] = back * rest * new Transform3D(new Basis(Vector3.Right, (float)a), Vector3.Zero) * rest.AffineInverse() * to;
                if (l.cab) Turn[h] = cab * Turn[h];
            }
            Set();
        }
        long sign = Sign(t);
        int turn = t.work != null && t.work.Count > 0 ? (int)(now / 5) : 0;
        if (sign != _sign || turn != _turn) { _sign = sign; _turn = turn; Look(t, now); }
        // Her glass: clear, or grimed like the rest of a wreck (as good as solid from outside; wiped enough to drive by from her seat).
        var hers = Loose.OwnLook(t);
        bool grimed = !hers.kept && hers.age > 0.3;
        float want2 = grimed ? inside ? 0.22f : t.wreck == "donor" ? 0 : 0.97f : 0.22f;
        if (Math.Abs(want2 - _glassA) > 1e-3f)
        {
            _glassA = _glassA < 0 ? want2 : Mathf.MoveToward(_glassA, want2, (float)dt * 1.5f);
            _paint.Glass.SetShaderParameter("glass", grimed ? new Vector4(0.107f, 0.119f, 0.089f, _glassA) : new Vector4(0.12f, 0.16f, 0.16f, _glassA));
            _paint.Glass.SetShaderParameter("glass_rough", grimed ? 0.9f : 0.1f);
        }
    }

    /// <summary>A number that changes with anything of her that shows.</summary>
    static long Sign(TruckState t)
    {
        unchecked
        {
            long h = 17;
            void Add(long v) => h = h * 1000003 + v;
            Add(t.gone.Count);
            foreach (var g in t.gone) Add(g.GetHashCode());
            void L(PartLook l) { Add((long)(l.age * 1e4)); Add((long)((l.rust ?? -1) * 1e4)); Add((long)((l.holes ?? -1) * 1e4)); Add((long)((l.dent ?? -1) * 1e4)); Add(l.livery); Add(l.paint?.GetHashCode() ?? 0); Add(l.dents?.GetHashCode() ?? 0); Add(l.kept ? 1 : 0); }
            if (t.looks != null) foreach (var (k, l) in t.looks) { Add(k.GetHashCode()); L(l); }
            if (t.work != null) foreach (var (k, m) in t.work) { Add(k.GetHashCode()); Add(m.version); }
            if (t.fit != null) foreach (var (k, f) in t.fit) if (f != null) { Add(k.GetHashCode()); Add((long)(Workshop.GrimeOf(f) * 100)); }
            Add(t.paint?.GetHashCode() ?? 0);
            return h == -1 ? 0 : h;
        }
    }

    void Look(TruckState t, double now)
    {
        var S = Skin.S;
        _gone.Clear();
        var hers = Loose.OwnLook(t);
        _paint.Set(0, Kind, Restore.SHELL, hers, false, 0, t.work?.GetValueOrDefault(Restore.SHELL), now);
        for (int i = 0; i < S.places.Count; i++)
        {
            string id = S.places[i];
            if (Loose.IsGone(t, id)) { _paint.Off(i + 1); _gone.Add(i + 1); continue; }
            var fit = Parts.PartIn(t, id);
            _paint.Set(i + 1, Kind, id, Loose.LookAt(t, id), false, fit != null && !hers.kept ? Workshop.GrimeOf(fit) : fit?.grime ?? 0, t.work?.GetValueOrDefault(id), now);
        }
        // (The rest of her, her frame and axles, looks as she does. It is never worked on.)
        _paint.Set(Skin.Rest, Kind, null, hers, false, 0, null, now);
        Dent(t);
        _paint.Done();
    }

    /// <summary>Her dents: her own mesh while she has any, made again only when which dents are where has changed; one beaten out moves only its own points.</summary>
    void Dent(TruckState t)
    {
        Dent[] Of(int n)
        {
            var id = Skin.S.IdOf(n);
            if (id == null || _gone.Contains(n) || id != Restore.SHELL && !Restore.Restorable(Loose.PlaceOf(Kind, id))) return null;
            var l = Loose.LookAt(t, id);
            return l.dents == null || (l.dent ?? 1) <= 0 ? null : Dents.Of(l.dents);
        }
        double Scale(int n, Dent d)
        {
            var id = Skin.S.IdOf(n);
            double deep = Loose.LookAt(t, id).dent ?? 1;
            var map = t.work?.GetValueOrDefault(id);
            if (map == null) return deep;
            double f = Restore.DentFlatness(Kind, id, map, d);
            return f >= 0 ? deep * (1 - f) : deep;
        }
        string key = "";
        for (int n = 0; n < Skin.Rest; n++)
        {
            var id = Skin.S.IdOf(n);
            if (id != Restore.SHELL && !Restore.Restorable(Loose.PlaceOf(Kind, id))) continue;
            // (A part off her keeps the mesh as it is; back on with other dents, it is made again.)
            if (_gone.Contains(n)) continue;
            var l = Loose.LookAt(t, id);
            if (l.dents != null && (l.dent ?? 1) > 0) key += $"{n}:{l.dents};";
        }
        if (key != _dented)
        {
            // (Only something taken off: the dents left are where they were.)
            bool fewer = key != "" && _pressed != null && key.Split(';').All(k => _dented.Contains(k));
            if (!fewer)
            {
                _dented = key;
                _beaten.Clear();
                if (key == "") _pressed = null;
                else
                {
                    var (m, g) = Skin.TakeOn();
                    _pressed = new PressedMesh(m, g, Of, Scale);
                }
                _paint.Metal.SetShaderParameter("pressed", _pressed != null);
                _nodes.RemoveAll(o => !GodotObject.IsInstanceValid(o));
                foreach (var n in _nodes) { n.Mesh = _pressed?.Mesh ?? Skin.Whole; Wear(n); }
            }
        }
        if (_pressed == null || t.work == null) return;
        foreach (var (id, map) in t.work)
        {
            int n = Skin.S.NumberOf(id), flat = (int)(map.Values.Sum(c => c.f) * 4);
            if (n < 0 || _beaten.GetValueOrDefault(n) == flat) continue;
            _beaten[n] = flat;
            _pressed.Again(n, Scale);
        }
    }

    // ---- pointing at her ----

    /// <summary>What a look or a hand meets of her, wheels and all: how far; the place (null: what never comes off); where on it in its own shape's frame (shut, as sim/Restore.cs has its cells) and in her design frame as she stands; which way it faces there.</summary>
    public struct Seen { public float d; public string place; public Vector3 own, at, n; public bool glass; }

    static Vector3 V(double[] a) => new((float)a[0], (float)a[1], (float)a[2]);

    /// <summary>A place's own shape's frame (its design frame, shut) to her design frame as she stands: her hinges, and a wheel at its corner, on its spring, turned with its axle.</summary>
    public Transform3D FrameOf(TruckState t, string place)
    {
        var p = Loose.PlaceOf(Kind, place);
        if (p?.wheel is int i && Skin.S.Wheel >= 0)
        {
            var one = Loose.PlaceOf(Kind, Skin.S.IdOf(Skin.S.Wheel));
            double steer = i < t.wheels.Count ? t.wheels[i].steer : 0;
            bool turned = i % 2 != one.wheel % 2;
            return new Transform3D(new Basis(Vector3.Up, (float)-steer + (turned ? Mathf.Pi : 0)), V(p.grip) + Vector3.Up * (float)Loose.LiveOffset(t, p)) * new Transform3D(Basis.Identity, -V(one.grip));
        }
        return TurnOf(Skin.NumberOf(place));
    }

    IEnumerable<string> Wheels(TruckState t) { if (Skin.S.Wheel >= 0) foreach (var p in Data.Pack(Kind).places) if (p.wheel != null && !Loose.IsGone(t, p.id)) yield return p.id; }

    /// <summary>The first of her along a line in her design frame.</summary>
    public bool Look(TruckState t, Vector3 from, Vector3 dir, float most, out Seen s)
    {
        s = default;
        bool any = Ray(t, from, dir, most, out var hit);
        if (any) s = Of(t, hit, null);
        float best = any ? hit.d : most;
        foreach (var w in Wheels(t))
        {
            var back = FrameOf(t, w).AffineInverse();
            if (!Skin.Ray(Skin.OffOf[Skin.S.Wheel], back * from, back.Basis * dir, best, _ => true, null, out var h)) continue;
            best = h.d;
            s = Of(t, h, w);
            any = true;
        }
        return any;
    }

    /// <summary>The nearest of her to a point in her design frame, of the places `of` lets through (null: what never comes off).</summary>
    public bool Touch(TruckState t, Vector3 p, float most, Func<string, bool> of, out Seen s)
    {
        s = default;
        bool any = Near(t, p, most, n => of(Skin.S.IdOf(n)), out var hit);
        if (any) s = Of(t, hit, null);
        float best = any ? hit.d : most;
        foreach (var w in Wheels(t))
        {
            if (!of(w)) continue;
            if (!Skin.Near(Skin.OffOf[Skin.S.Wheel], FrameOf(t, w).AffineInverse() * p, best, _ => true, null, out var h)) continue;
            best = h.d;
            s = Of(t, h, w);
            any = true;
        }
        return any;
    }

    Seen Of(TruckState t, SkinMesh.Hit h, string wheel)
    {
        string id = wheel ?? Skin.S.IdOf(h.place);
        var f = id == null ? Transform3D.Identity : wheel != null ? FrameOf(t, id) : TurnOf(h.place);
        return new Seen { d = h.d, place = id, own = h.at, at = f * h.at, n = (f.Basis * h.n).Normalized(), glass = h.glass };
    }

    /// <summary>What a line in her design frame meets first of her.</summary>
    public bool Ray(TruckState t, Vector3 from, Vector3 dir, float most, out SkinMesh.Hit hit) => Skin.Ray(Skin.On, from, dir, most, n => n == 0 || n == Skin.Rest || !Loose.IsGone(t, Skin.S.IdOf(n)), Turn, out hit);
    public bool Near(TruckState t, Vector3 p, float most, Func<int, bool> of, out SkinMesh.Hit hit) => Skin.Near(Skin.On, p, most, n => of(n) && (n == 0 || n == Skin.Rest || !Loose.IsGone(t, Skin.S.IdOf(n))), Turn, out hit);
    /// <summary>How a place on her stands now (its hinge), in her design frame.</summary>
    public Transform3D TurnOf(int place) { foreach (var c in Skin.On) if (c.place == place && c.hinge > 0) return Turn[c.hinge]; return Transform3D.Identity; }
}

/// <summary>One loose part's skin: its mesh (its own if dented), in its design frame about its grip, and its paint.</summary>
public sealed class PartSkin
{
    /// <summary>Its node: put it where its grip is.</summary>
    public readonly Node3D Root = new();
    public readonly string Kind, Place;
    public readonly SkinMesh Skin;
    public readonly int Number;
    public readonly Vector3 Grip;
    readonly SkinPaint _paint;
    readonly MeshInstance3D _mesh;
    public MeshInstance3D Mesh => _mesh;
    PressedMesh _pressed;
    string _dented;
    int _beaten = -1;
    long _sign = -1;
    int _turn;

    PartSkin(string kind, string place, SkinMesh m, VehicleSpec tyre)
    {
        _paint = new SkinPaint(tyre != null);
        (Kind, Place, Skin) = (kind, place, m);
        Number = m.NumberOf(place);
        var P = Loose.PlaceOf(kind, m.S.IdOf(Number)) ?? Loose.PlaceOf(kind, place);
        Grip = new Vector3((float)P.grip[0], (float)P.grip[1], (float)P.grip[2]);
        if (tyre != null)
        {
            _paint.Metal.SetShaderParameter("tyre_at", Grip);
            _paint.Metal.SetShaderParameter("tyre_r", (float)tyre.wheel.radius);
            _paint.Metal.SetShaderParameter("tyre_rim", (float)(Data.Pack(kind).works?.wheel?.rim ?? 0.3));
        }
        _mesh = new MeshInstance3D { Name = "Skin", Mesh = m.LoosePart(place), Position = -Grip };
        Root.AddChild(_mesh);
        Wear();
        _paint.Glass.SetShaderParameter("glass", new Vector4(0.12f, 0.16f, 0.16f, 0.3f));
    }

    /// <summary>A loose part's drawing, or null (it has no shape in the export).</summary>
    /// <summary>`tyre`: a wheel on her, its tyre pressed by her weight (her numbers).</summary>
    public static PartSkin Make(string kind, string place, VehicleSpec tyre = null) { var m = SkinMesh.Of(kind); return m?.LoosePart(place) == null ? null : new PartSkin(kind, place, m, tyre); }

    void Wear() { for (int s = 0; s < _mesh.Mesh.GetSurfaceCount(); s++) _mesh.SetSurfaceOverrideMaterial(s, s == 0 && !(OnlyGlass) ? _paint.Metal : _paint.Glass); }
    bool OnlyGlass => Skin.OffOf[Number].All(c => c.glass);

    public void Update(LoosePart o, double now) => Update(o.look ?? new PartLook { kept = true }, o.work, o.fit != null && Loose.PlaceOf(o.kind, o.place)?.wheel == null ? Workshop.GrimeOf(o.fit) : 0, now);

    public void Update(PartLook look, WorkMap work, double grime, double now)
    {
        long sign = HashCode.Combine(HashCode.Combine(look.age, look.rust, look.holes, look.dent, look.livery, look.paint, look.dents, look.kept), work?.version ?? -1, (int)(grime * 100), work?.GetHashCode() ?? 0);
        int turn = work != null ? (int)(now / 5) : 0;
        if (sign == _sign && turn == _turn) return;
        (_sign, _turn) = (sign, turn);
        _paint.Set(Number, Kind, Place, look, false, grime, work, now);
        string dents = (look.dent ?? 1) > 0 && Restore.Restorable(Loose.PlaceOf(Kind, Place)) ? look.dents : null;
        double Scale(int _, Dent d)
        {
            double f = work != null ? Restore.DentFlatness(Kind, Place, work, d) : -1;
            return (look.dent ?? 1) * (f >= 0 ? 1 - f : 1);
        }
        if (dents != _dented)
        {
            _dented = dents;
            if (dents == null) { _pressed = null; _mesh.Mesh = Skin.LoosePart(Place); }
            else
            {
                var (m, g) = Skin.TakeOff(Number);
                _pressed = new PressedMesh(m, g, _ => Dents.Of(dents), Scale);
                _mesh.Mesh = _pressed.Mesh;
            }
            _paint.Metal.SetShaderParameter("pressed", _pressed != null);
            Wear();
        }
        else if (_pressed != null && work != null)
        {
            int flat = (int)(work.Values.Sum(c => c.f) * 4);
            if (flat != _beaten) { _beaten = flat; _pressed.Again(Number, Scale); }
        }
        _paint.Done();
    }

    /// <summary>What a line meets first of it (its own frame about its grip).</summary>
    public bool Ray(Vector3 from, Vector3 dir, float most, out SkinMesh.Hit hit) => Skin.Ray(Skin.OffOf[Number], from + Grip, dir, most, _ => true, null, out hit);
    public bool Near(Vector3 p, float most, out SkinMesh.Hit hit) => Skin.Near(Skin.OffOf[Number], p + Grip, most, _ => true, null, out hit);
}
