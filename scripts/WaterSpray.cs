using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// Water thrown up and pushed about by a truck in a river, a lake or a pool: the web game's PC
/// water (view/waterSpray.ts, its `spray` look, and App.markGround's splash), here on the Quest,
/// with the spray lighter (fewer drops, no mist). Nothing here is simulated for the game: where
/// the water is, how deep and how fast it runs are the model's (sim/Water.cs); how fast she goes
/// through it and so how high her bow wave stands are the model's too (sim/Vehicle.cs reckons the
/// same bow height for her engine's air intake). This only draws it.
///   - DROPS: lit streaks along their own motion (a MultiMesh of one quad: one draw call). A drop
///     that falls back onto water leaves a ripple ring; onto the ground it is gone.
///   - FOAM: patches lying on the water that spread, drift with the current and break up into
///     lace as they age, and ripple rings (one MultiMesh, one draw call); thrown where a wheel
///     churns, down her sides and behind her as she goes (her wake), lapping round her standing.
///   - THE BOW WAVE: a sheet of water heaped up against her leading end, as high as the model says,
///     falling away to a crest that breaks white and runs back down her sides as the two arms of a
///     V at the Kelvin angle. One mesh (one draw call) a truck, only while there is a wave.
/// Nothing is drawn, and nothing costs, while no truck is in water.
/// </summary>
public partial class WaterSpray : Node3D
{
    Sim.Ground _ground;
    Chunk _c;
    readonly Random _rnd = new(7);
    double R() => _rnd.NextDouble() * 2 - 1;
    double U() => _rnd.NextDouble();
    double _clock;
    int _frame;

    // ---- settings (data/water.json "splash") ----
    double rate, life, plungeSpeed, plungeDrops;
    double dSize0, dSize1, more, ringShare;
    double fLife, fSize0, fSize1, ringLife, ringSize, perDrop;
    double wakeLap, wakeFrom, wakeFull, wakeLife, wakeStep;
    int wakeMost;
    double bowMost, bowEase, bowBack, bowSpread, bowFoamFrom;
    int bowNu, bowNr, bowWaves;

    // ---- drops ----
    int nD;
    double[] dPos, dVel, dLife, dSize;
    int nextD;
    double owedD;
    MultiMesh _drops;
    float[] _dBuf;

    // ---- foam and rings ----
    int nF;
    double[] fPos, fVel, fAge, fLifeA, fShape, fStrength;
    int nextF;
    MultiMesh _foam;
    float[] _fBuf;

    // ---- bow waves ----
    sealed class Wave
    {
        public string id;
        public MeshInstance3D mesh;
        public ArrayMesh am;
        public double h;
        public int lead = 1;
        public bool seen;
        public Vector3[] pos, nrm;
        public float[] look;
    }
    readonly List<Wave> _waves = new();
    ShaderMaterial _waveMat;
    int[] _waveIdx;

    /// <summary>Drops and foam patches drawn last frame, and bow waves shown (for the readout).</summary>
    public int LiveDrops, LiveFoam, LiveWaves;

    public void Setup(Sim.Ground ground, Chunk c, Vector3 sunDir)
    {
        _ground = ground;
        _c = c;
        var S = Water.LoadJson().GetProperty("splash");
        rate = S.GetProperty("rate").GetDouble();
        life = S.GetProperty("life").GetDouble();
        plungeSpeed = S.GetProperty("plunge").GetProperty("speed").GetDouble();
        plungeDrops = S.GetProperty("plunge").GetProperty("drops").GetDouble();
        var D = S.GetProperty("drops");
        nD = D.GetProperty("count").GetInt32();
        dSize0 = D.GetProperty("size")[0].GetDouble(); dSize1 = D.GetProperty("size")[1].GetDouble();
        more = D.GetProperty("more").GetDouble();
        ringShare = D.GetProperty("ring").GetDouble();
        var F = S.GetProperty("foam");
        nF = F.GetProperty("count").GetInt32();
        fLife = F.GetProperty("life").GetDouble();
        fSize0 = F.GetProperty("size")[0].GetDouble(); fSize1 = F.GetProperty("size")[1].GetDouble();
        ringLife = F.GetProperty("ringLife").GetDouble();
        ringSize = F.GetProperty("ringSize").GetDouble();
        perDrop = F.GetProperty("perDrop").GetDouble();
        var Wk = S.GetProperty("wake");
        wakeLap = Wk.GetProperty("lap").GetDouble(); wakeFrom = Wk.GetProperty("from").GetDouble(); wakeFull = Wk.GetProperty("full").GetDouble(); wakeLife = Wk.GetProperty("life").GetDouble(); wakeStep = Wk.GetProperty("step").GetDouble(); wakeMost = Wk.GetProperty("most").GetInt32();
        var B = S.GetProperty("bow");
        bowMost = B.GetProperty("most").GetDouble(); bowEase = B.GetProperty("ease").GetDouble(); bowBack = B.GetProperty("back").GetDouble();
        bowSpread = B.GetProperty("spread").GetDouble(); bowFoamFrom = B.GetProperty("foamFrom").GetDouble();
        bowNu = B.GetProperty("grid")[0].GetInt32(); bowNr = B.GetProperty("grid")[1].GetInt32(); bowWaves = B.GetProperty("waves").GetInt32();

        dPos = new double[nD * 3]; dVel = new double[nD * 3]; dLife = new double[nD]; dSize = new double[nD];
        fPos = new double[nF * 3]; fVel = new double[nF * 4]; fAge = new double[nF]; fLifeA = new double[nF]; fShape = new double[nF * 4]; fStrength = new double[nF];
        _dBuf = new float[nD * 16];
        _fBuf = new float[nF * 16];

        var dropMat = Water.Material("res://shaders/splash_drops.gdshader", sunDir);
        dropMat.SetShaderParameter("streak", (float)D.GetProperty("streak").GetDouble());
        dropMat.SetShaderParameter("opacity", (float)D.GetProperty("opacity").GetDouble());
        _drops = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = new QuadMesh { Size = Vector2.One }, InstanceCount = nD, VisibleInstanceCount = 0 };
        AddChild(new MultiMeshInstance3D { Name = "Drops", Multimesh = _drops, MaterialOverride = dropMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = new Aabb(-Vector3.One * 1e5f, Vector3.One * 2e5f) });

        var foamMat = Water.Material("res://shaders/splash_foam.gdshader", sunDir);
        foamMat.RenderPriority = 1;
        _foam = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = new QuadMesh { Size = Vector2.One, Orientation = PlaneMesh.OrientationEnum.Y }, InstanceCount = nF, VisibleInstanceCount = 0 };
        AddChild(new MultiMeshInstance3D { Name = "Foam", Multimesh = _foam, MaterialOverride = foamMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = new Aabb(-Vector3.One * 1e5f, Vector3.One * 2e5f) });

        _wakeMat = Water.Material("res://shaders/wake.gdshader", sunDir);
        _wakeMat.RenderPriority = 1;
        _waveMat = Water.Material("res://shaders/bow_wave.gdshader", sunDir);
        _waveMat.RenderPriority = 2;
        var idx = new List<int>();
        for (int i = 0; i < bowNu - 1; i++)
            for (int j = 0; j < bowNr - 1; j++)
            {
                int a = i * bowNr + j;
                idx.Add(a); idx.Add(a + 1); idx.Add(a + bowNr);
                idx.Add(a + 1); idx.Add(a + bowNr + 1); idx.Add(a + bowNr);
            }
        _waveIdx = idx.ToArray();
    }

    bool WaterAt(double x, double z, out double surface, out double depth, out double cx, out double cz) => _ground.WaterAt(x, z, out surface, out depth, out cx, out cz);

    // ---- throwing ----

    /// <summary>
    /// Throws `n` drops (n may be fractional: the rest is owed to the next call) from about `at`
    /// (on the water's surface; scattered `scatter` m), each at about `vel` with `jitter` m/s of
    /// randomness, living about `lifeS` s; with them some foam where they leave.
    /// </summary>
    public void Burst(Vector3 at, Vector3 vel, double jitter, double scatter, double n, double lifeS, bool quiet = false)
    {
        owedD += n * (quiet ? 1 : more);
        while (owedD >= 1)
        {
            owedD -= 1;
            int i = nextD;
            nextD = (nextD + 1) % nD;
            // (Small drops are many and fast; a few big ones are thrown slower.)
            double big = Math.Pow(U(), 3);
            double sp = 1.15 - 0.4 * big;
            dPos[i * 3] = at.X + R() * scatter; dPos[i * 3 + 1] = at.Y + U() * 0.08; dPos[i * 3 + 2] = at.Z + R() * scatter;
            dVel[i * 3] = (vel.X + R() * jitter) * sp; dVel[i * 3 + 1] = vel.Y * (0.55 + 0.7 * U()) * sp; dVel[i * 3 + 2] = (vel.Z + R() * jitter) * sp;
            dLife[i] = lifeS * (0.7 + 0.6 * U());
            dSize[i] = dSize0 + (dSize1 - dSize0) * big;
        }
        // Foam where they leave the water.
        if (!quiet && U() < n * perDrop) Foam(at.X + R() * scatter, at.Z + R() * scatter, vel.X * 0.1, vel.Z * 0.1, false, 0.6 + 0.4 * U());
    }

    /// <summary>A patch of foam (or a ring) on the water at (x, z), drifting at (vx, vz) besides the current there.</summary>
    void Foam(double x, double z, double vx, double vz, bool ring, double strength, double size = 1)
    {
        if (!WaterAt(x, z, out var surface, out _, out var cx, out var cz)) return;
        int i = nextF;
        nextF = (nextF + 1) % nF;
        fPos[i * 3] = x; fPos[i * 3 + 1] = surface; fPos[i * 3 + 2] = z;
        fVel[i * 4] = vx; fVel[i * 4 + 1] = vz; fVel[i * 4 + 2] = cx; fVel[i * 4 + 3] = cz;
        fAge[i] = 0;
        fLifeA[i] = (ring ? ringLife : fLife) * (0.7 + 0.6 * U());
        double s0 = ring ? 0.06 * size : fSize0 * size * (0.7 + 0.6 * U());
        double s1 = ring ? ringSize * size * (0.7 + 0.6 * U()) : fSize1 * size * (0.7 + 0.6 * U());
        fShape[i * 4] = s0; fShape[i * 4 + 1] = s1; fShape[i * 4 + 2] = ring ? 1 : 0; fShape[i * 4 + 3] = U();
        fStrength[i] = strength;
    }

    /// <summary>
    /// One truck, each frame (the web's App.markGround water part and WaterSpray.hull): each wheel in
    /// water throws it up and out to its side, more the deeper and the faster, back as it spins, a
    /// burst running in; then her bow wave, wake and the water lapping round her.
    /// `feet`: each wheel's lowest point (world); `body`: her body's place (her model frame, centre
    /// of mass at its origin); `com` her centre of mass in her design frame.
    /// </summary>
    /// <summary>For her sound (sound/WaterSound.cs), from the last Truck call: the web's swash (each wet wheel's depth
    /// times how fast it goes through, summed) and plunge (the hardest wheel run into water), and her bow wave's height.</summary>
    public double Swash, Plunge, BowHeight;

    public void Truck(string id, TruckState t, VehicleSpec T, Transform3D body, Vector3 com, IReadOnlyList<Vector3> feet, bool[] inWater, double radius, double dt)
    {
        if (dt <= 0) return;
        Swash = Plunge = 0;
        var fwd = -body.Basis.Z;
        var right = body.Basis.X;
        double v = Math.Abs(t.speed);
        for (int i = 0; i < feet.Count && i < t.wheels.Count; i++)
        {
            var w = t.wheels[i];
            bool was = inWater[i];
            inWater[i] = false;
            if (!w.contact) continue;
            var foot = feet[i];
            if (!WaterAt(foot.X, foot.Z, out var surface, out _, out _, out _)) continue;
            double depth = Math.Clamp(surface - foot.Y, 0, radius * 1.6);
            inWater[i] = depth > 0.04;
            if (depth <= 0.04) continue;
            double going = Math.Max(v, Math.Abs(w.slip));
            // (Left wheels are the even ones.)
            var outv = right * (i % 2 == 0 ? -1 : 1);
            var at = new Vector3(foot.X, (float)surface, foot.Z);
            var ahead = fwd * Math.Sign(t.speed == 0 ? 1 : t.speed);
            var vel = outv * (float)(0.7 + 0.45 * going) + ahead * (float)(0.35 * v);
            vel.Y = (float)(1.1 + 0.6 * going);
            Burst(at, vel, 0.4 + 0.15 * going, 0.25, rate * depth * going * dt, life);
            if (Math.Abs(w.slip) > 0.4)
            {
                var back = fwd * (float)(-Math.Sign(w.slip) * Math.Min(5, Math.Abs(w.slip)));
                back.Y = 1.5f;
                Burst(at, back, 0.8, 0.2, rate * 0.5 * depth * Math.Abs(w.slip) * dt, life);
            }
            if (!was && v > plungeSpeed)
            {
                double hard = Math.Min(1, depth * v / 1.2);
                var pv = ahead * (float)(0.6 * v);
                pv.Y = (float)(2 + 0.5 * v);
                Burst(at, pv, 1.4, 0.4, plungeDrops * hard, life * 1.3);
                Plunge = Math.Max(Plunge, hard);
            }
            Swash += depth * going;
        }
        var rub = T.body.rub;
        Vector3 W(double x, double y, double z) => body * new Vector3((float)x - com.X, (float)y - com.Y, (float)z - com.Z);
        Hull(id, W(0, rub.y, rub.ends[0]), W(0, rub.y, rub.ends[1]), rub.half, new Vector3((float)t.vel[0], (float)t.vel[1], (float)t.vel[2]), T.water.bow, dt);
        BowHeight = _waves.Find(x => x.id == id)?.h ?? 0;
    }

    /// <summary>Her bow wave, her wake, and the water lapping round her (the web's WaterSpray.hull).</summary>
    void Hull(string id, Vector3 front, Vector3 rear, double half, Vector3 hvel, double bowK, double dt)
    {
        var fwd = front - rear;
        fwd.Y = 0;
        double length = fwd.Length();
        if (length < 0.5) return;
        fwd /= (float)length;
        var right = new Vector3(-fwd.Z, 0, fwd.X);
        var mid = (front + rear) * 0.5f;
        Wave wave = _waves.Find(x => x.id == id);
        bool wetMid = WaterAt(mid.X, mid.Z, out var midSurf, out _, out var cx, out var cz);
        if (!wetMid && !WaterAt(front.X, front.Z, out _, out _, out _, out _) && !WaterAt(rear.X, rear.Z, out _, out _, out _, out _))
        {
            if (wave != null) { wave.seen = true; wave.h = Math.Max(0, wave.h - dt * 2); }
            return;
        }
        // Her speed through the water (the current's taken off), and which end of her leads.
        double vx = hvel.X - cx, vz = hvel.Z - cz;
        double along = vx * fwd.X + vz * fwd.Z;
        double v = M.len2(vx, vz);
        int lead = along >= 0 ? 1 : -1;
        var end = lead > 0 ? front : rear;
        bool wetEnd = WaterAt(end.X, end.Z, out var endSurf, out var endDepth, out _, out _);
        // The bow wave: the model's own height (sim/Vehicle.cs), smaller in shallow water, only while her end is in it.
        double target = 0;
        if (wetEnd && endDepth > 0.08) target = Math.Min(bowMost, bowK * along * along * Math.Min(1, endDepth / 0.4));
        if (wave == null && target > 0.02) wave = TakeWave(id);
        if (wave != null)
        {
            wave.seen = true;
            if (wave.h < 0.01) wave.lead = lead;
            // (Turning round from forward to back: the old one sinks first.)
            double want = wave.lead == lead ? target : 0;
            wave.h += (want - wave.h) * Math.Min(1, dt / bowEase);
            if (wave.h > 0.005 && wetEnd) ShapeWave(wave, wave.lead > 0 ? front : rear, fwd * wave.lead, half, length, endSurf, Math.Abs(along));
            else wave.mesh.Visible = false;
        }
        double? surfN = wetMid ? midSurf : wetEnd ? endSurf : null;
        if (surfN == null) return;
        // Her wake (David, 11 Dec 2026): long streaks trailing behind her, spreading as a V, none at a crawl.
        Trail(id, front, rear, fwd * lead, right, half, v, (double)surfN, dt);
        // Standing in it (or creeping): the water laps at her, little rings off her sides.
        if (v < 0.8 && U() < wakeLap * dt * (1 - v / 0.8) * 2)
        {
            int side = U() < 0.5 ? -1 : 1;
            var at = rear.Lerp(front, (float)U()) + right * (float)(side * (half + 0.05));
            Foam(at.X, at.Z, 0, 0, true, 0.5, 1.4);
        }
        // A wave breaking at her end throws spray forward and up, and leaves its white crest on the water.
        if (wave != null && wave.h > bowFoamFrom && wetEnd)
        {
            var outv = fwd * wave.lead;
            double k = (wave.h - bowFoamFrom) * Math.Abs(along);
            var at = end + outv * (float)(0.25 + 0.2 * wave.h);
            at.Y = (float)(endSurf + wave.h * 0.8);
            var vel = outv * (float)(0.8 * Math.Abs(along));
            vel.Y = (float)(1 + 2.5 * wave.h);
            for (int s = -1; s <= 1; s += 2)
                Burst(at + right * (float)(s * half * 0.7), vel + right * (float)(s * 0.9 * Math.Abs(along) * bowSpread * 2), 0.6, half * 0.4, 30 * k * dt, 0.8, true);
            double n = 6 * k * dt;
            while (n > 0)
            {
                if (n < 1 && U() > n) break;
                n -= 1;
                int s = U() < 0.5 ? -1 : 1;
                var a = end + outv * (float)(0.3 + 0.3 * U()) + right * (float)(s * (half * U() + 0.3));
                Foam(a.X, a.Z, right.X * s * 0.4 * v * bowSpread, right.Z * s * 0.4 * v * bowSpread, false, 0.8);
            }
        }
    }

    Wave TakeWave(string id)
    {
        Wave w = _waves.Find(x => !x.seen && x.h < 0.01 && x.id != id) ?? _waves.Find(x => x.h < 0.005);
        if (w == null)
        {
            if (_waves.Count >= bowWaves) return null;
            int n = bowNu * bowNr;
            w = new Wave { am = new ArrayMesh(), pos = new Vector3[n], nrm = new Vector3[n], look = new float[n * 4] };
            w.mesh = new MeshInstance3D { Name = "BowWave", Mesh = w.am, MaterialOverride = _waveMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
            AddChild(w.mesh);
            _waves.Add(w);
        }
        w.id = id;
        w.h = 0;
        w.seen = true;
        return w;
    }

    /// <summary>
    /// The bow wave's sheet, `h` m high, against the end at `end` (going along `outv`, unit,
    /// horizontal), `half` her half width, `length` her length, on water at `surface`, she going
    /// `v` m/s through it. Round her end and back down both sides: along the sheet `u` from -1 (her
    /// left side, back) through 0 (the middle of her end) to 1; out from her `r`.
    /// </summary>
    void ShapeWave(Wave w, Vector3 end, Vector3 outv, double half, double length, double surface, double v)
    {
        var right = new Vector3(-outv.Z, 0, outv.X);
        double H = w.h;
        // The water piled against a flat end stands off it a little, rounded at her corners.
        double bulge = 0.12 + 0.25 * H;
        double back = bowBack * length;
        double arc = Math.PI / 2 * (half + bulge) * 0.5;
        double total = back + arc;
        double t = _clock;
        for (int i = 0; i < bowNu; i++)
        {
            double u = (double)i / (bowNu - 1) * 2 - 1;
            double s = Math.Sign(u) == 0 ? 1 : Math.Sign(u);
            double p = Math.Abs(u) * total;
            double b = 0;
            Vector3 at, n;
            if (p <= arc)
            {
                double phi = p / arc * (Math.PI / 2);
                at = end + outv * (float)(bulge * Math.Cos(phi)) + right * (float)(s * half * Math.Sin(phi));
                n = (outv * (float)(Math.Cos(phi) / bulge) + right * (float)(s * Math.Sin(phi) / half)).Normalized();
            }
            else
            {
                b = p - arc;
                at = end - outv * (float)b + right * (float)(s * half);
                n = right * (float)s;
            }
            // Down her sides the wave is lower and its crest farther out, at the Kelvin angle.
            double fade = Math.Exp(-b / (0.45 * back + 0.01)) * (1 - Math.Pow(b / back, 3));
            double crest = 0.15 + 0.25 * H + b * bowSpread;
            double width = 0.35 + 0.5 * H + 0.08 * v;
            double reach = crest + 2.6 * width;
            // (A slow wobble along the crest, so it lives.)
            double wob = 1 + 0.08 * Math.Sin(u * 9 + t * 5.3) + 0.05 * Math.Sin(u * 23 - t * 8.1);
            double breaking = Math.Clamp((H * fade - bowFoamFrom * 0.5) / (bowFoamFrom * 2), 0, 1);
            double streak = 0.65 + 0.35 * Math.Sin(u * 17 + 2.3 * Math.Sin(u * 5 + t * 0.7));
            for (int j = 0; j < bowNr; j++)
            {
                double r = (double)j / (bowNr - 1);
                // (Points closer together near her, where the water is steepest.)
                double d = reach * r * r;
                // Heaped against her face, a crest out from it, a small trough beyond, back to level.
                double heap = Math.Exp(-Math.Pow(d / (crest + 0.3 * width), 2));
                double hump = Math.Exp(-Math.Pow((d - crest) / width, 2));
                double trough = Math.Exp(-Math.Pow((d - crest - 1.6 * width) / (0.7 * width), 2));
                double y = H * fade * wob * (0.55 * heap + 0.6 * hump - 0.14 * trough);
                int k = i * bowNr + j;
                // (Its inner edge a little inside her, so no gap shows at her side.)
                float x = at.X + n.X * (float)(d - 0.04), z = at.Z + n.Z * (float)(d - 0.04);
                w.pos[k] = new Vector3(x, (float)(surface + y + 0.01), z);
                // (Where it breaks: a narrow white line along the crest, broken into streaks, and the
                // water churned white hard against her; little on its smooth outer flank.)
                double crestLine = Math.Exp(-Math.Pow((d - crest) / (0.45 * width), 2));
                double foam = breaking * (0.95 * crestLine * streak + 0.9 * Math.Pow(heap, 4)) + 0.3 * Math.Min(1, v / 2) * Math.Pow(heap, 3) * fade;
                double edge = Math.Min(1, (1 - r) / 0.35) * Math.Min(1, (1 - Math.Abs(u)) / 0.2);
                // (None over dry ground: past the bank.)
                double g = _c.HeightAt(x, z);
                w.look[k * 4] = (float)r;
                w.look[k * 4 + 1] = (float)Math.Min(1, foam);
                w.look[k * 4 + 2] = (float)(edge * (g > surface + y ? 0 : 1));
                w.look[k * 4 + 3] = 0;
            }
        }
        // Its facing at each point, from its neighbours along and out.
        for (int i = 0; i < bowNu; i++)
            for (int j = 0; j < bowNr; j++)
            {
                int k = i * bowNr + j;
                var a = w.pos[Math.Min(bowNu - 1, i + 1) * bowNr + j] - w.pos[Math.Max(0, i - 1) * bowNr + j];
                var c = w.pos[i * bowNr + Math.Min(bowNr - 1, j + 1)] - w.pos[i * bowNr + Math.Max(0, j - 1)];
                var nn = a.Cross(c);
                if (nn.Y < 0) nn = -nn;
                w.nrm[k] = nn.LengthSquared() > 1e-12f ? nn.Normalized() : Vector3.Up;
            }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = w.pos;
        arrays[(int)Mesh.ArrayType.Normal] = w.nrm;
        arrays[(int)Mesh.ArrayType.Custom0] = w.look;
        arrays[(int)Mesh.ArrayType.Index] = _waveIdx;
        w.am.ClearSurfaces();
        w.am.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null,
            (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift));
        w.am.CustomAabb = new Aabb(end - Vector3.One * 30, Vector3.One * 60);
        w.mesh.Visible = true;
    }

    // ---- the wake ----

    /// <summary>One truck's wake: where her tail has been (newest last), each mark with its time, her speed through the water then, and the water's level.</summary>
    sealed class WakeTrail
    {
        public string id;
        public readonly List<(Vector3 mid, Vector3 right, double half, double t, double v, double y)> marks = new();
        public Vector3 lastMid, lastRight;
        public double lastHalf, lastV, lastY;
        public bool live;
        public MeshInstance3D mesh;
        public ArrayMesh am;
    }
    readonly List<WakeTrail> _trails = new();
    ShaderMaterial _wakeMat;
    readonly List<Vector3> _tv = new();
    readonly List<Color> _tc = new();
    readonly List<int> _ti = new();

    /// <summary>Her tail in the water this frame: a mark laid each `step` m she goes.</summary>
    void Trail(string id, Vector3 front, Vector3 rear, Vector3 ahead, Vector3 right, double half, double v, double surface, double dt)
    {
        var w = _trails.Find(x => x.id == id);
        if (w == null)
        {
            w = new WakeTrail { id = id, am = new ArrayMesh() };
            w.mesh = new MeshInstance3D { Name = "Wake", Mesh = w.am, MaterialOverride = _wakeMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(w.mesh);
            _trails.Add(w);
        }
        // (Her trailing end: her tail going forward, her front backing.)
        var tail = ahead.Dot(front - rear) > 0 ? rear : front;
        var mid = new Vector3(tail.X, (float)surface, tail.Z);
        w.lastMid = mid; w.lastRight = right; w.lastHalf = half; w.lastV = v; w.lastY = surface; w.live = true;
        if (w.marks.Count == 0 || (w.marks[^1].mid - mid).Length() >= wakeStep)
        {
            w.marks.Add((mid, right, half, _clock, v, surface));
            if (w.marks.Count > wakeMost) w.marks.RemoveAt(0);
        }
    }

    /// <summary>
    /// The wake drawn: three ribbons along her marks, the two arms off her rear corners spreading
    /// out at the Kelvin angle as they age (each mark moves out by `spread` of how far she has gone
    /// past it) and the churned water in her track between them, fading with age. How white each
    /// mark is goes by her speed through the water when she laid it: nothing below `from` m/s, full
    /// at `full`. Streaked along its length in the shader (shaders/wake.gdshader).
    /// </summary>
    void DrawTrail(WakeTrail w)
    {
        while (w.marks.Count > 0 && _clock - w.marks[0].t > wakeLife) w.marks.RemoveAt(0);
        _tv.Clear(); _tc.Clear(); _ti.Clear();
        int n = w.marks.Count + (w.live ? 1 : 0);
        if (n >= 2)
        {
            for (int side = -1; side <= 1; side++)
            {
                int base0 = _tv.Count;
                double along = 0;
                Vector3 prev = default;
                for (int k = 0; k < n; k++)
                {
                    (Vector3 mid, Vector3 right, double half, double t, double v, double y) m = k < w.marks.Count ? w.marks[k] : (w.lastMid, w.lastRight, w.lastHalf, _clock, w.lastV, w.lastY);
                    double age = _clock - m.t;
                    double u = age / (side == 0 ? wakeLife * 0.5 : wakeLife);
                    double strength = Math.Clamp((m.v - wakeFrom) / (wakeFull - wakeFrom), 0, 1) * Math.Max(0, 1 - u) * Math.Max(0, 1 - u);
                    // (The arms spread out from her corners; the churn behind her widens slowly.)
                    double outward = side == 0 ? 0 : m.half * 0.85 + age * m.v * bowSpread * 0.6;
                    double width = side == 0 ? m.half * 1.2 + age * 0.35 : 0.35 + age * 0.25;
                    var c = m.mid + m.right * (float)(side * outward);
                    if (k > 0) along += (c - prev).Length();
                    prev = c;
                    // (The newest end fades in, so the ribbon starts under her, not with an edge.)
                    if (k == n - 1) strength *= 0.3;
                    if (!WaterAt(c.X, c.Z, out _, out var depth, out _, out _) || depth < 0.03) strength = 0;
                    for (int e = 0; e < 2; e++)
                    {
                        var p = c + m.right * (float)((e - 0.5) * width);
                        _tv.Add(new Vector3(p.X, (float)m.y + 0.015f + 0.004f * (side + 1), p.Z));
                        _tc.Add(new Color(e, (float)along, (float)(strength * (side == 0 ? 0.6 : 1)), side + 1));
                    }
                    if (k > 0)
                    {
                        int q = base0 + (k - 1) * 2;
                        _ti.Add(q); _ti.Add(q + 1); _ti.Add(q + 2);
                        _ti.Add(q + 1); _ti.Add(q + 3); _ti.Add(q + 2);
                    }
                }
            }
        }
        w.live = false;
        w.am.ClearSurfaces();
        if (_ti.Count == 0) { w.mesh.Visible = false; return; }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = _tv.ToArray();
        var cust = new float[_tc.Count * 4];
        for (int i = 0; i < _tc.Count; i++) { cust[i * 4] = _tc[i].R; cust[i * 4 + 1] = _tc[i].G; cust[i * 4 + 2] = _tc[i].B; cust[i * 4 + 3] = _tc[i].A; }
        arrays[(int)Mesh.ArrayType.Custom0] = cust;
        arrays[(int)Mesh.ArrayType.Index] = _ti.ToArray();
        w.am.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null,
            (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift));
        w.am.CustomAabb = new Aabb(w.lastMid - Vector3.One * 80, Vector3.One * 160);
        w.mesh.Visible = true;
    }

    // ---- each frame ----

    /// <summary>Each frame, after every truck's `Truck`: moves and draws it all.</summary>
    public void Step(double dt)
    {
        _clock += dt;
        _frame++;
        LiveWaves = 0;
        foreach (var w in _waves)
        {
            if (!w.seen) w.h = Math.Max(0, w.h - dt * 2);
            if (w.h < 0.005) w.mesh.Visible = false;
            if (w.mesh.Visible) LiveWaves++;
            w.seen = false;
        }
        StepDrops(dt);
        StepFoam(dt);
        foreach (var w in _trails) DrawTrail(w);
    }

    void StepDrops(double dt)
    {
        int live = 0;
        double drag = Math.Exp(-0.25 * dt);
        for (int i = 0; i < nD; i++)
        {
            if (dLife[i] <= 0) continue;
            dLife[i] -= dt;
            int k = i * 3;
            if (dLife[i] <= 0) continue;
            dVel[k] *= drag;
            dVel[k + 2] *= drag;
            dVel[k + 1] -= 9.81 * dt;
            dPos[k] += dVel[k] * dt;
            dPos[k + 1] += dVel[k + 1] * dt;
            dPos[k + 2] += dVel[k + 2] * dt;
            // Falling back: onto water, a ring (the bigger drops); onto the ground, gone.
            if (dVel[k + 1] < 0)
            {
                double x = dPos[k], y = dPos[k + 1], z = dPos[k + 2];
                bool wet = WaterAt(x, z, out var surface, out _, out _, out _);
                if (wet && y < surface)
                {
                    double big = (dSize[i] - dSize0) / (dSize1 - dSize0);
                    if (U() < ringShare * big * big) Foam(x, z, 0, 0, true, 0.35 + 0.4 * big, 0.4 + 0.8 * big);
                    dLife[i] = 0;
                    continue;
                }
                if (!wet && y < _c.HeightAt((float)x, (float)z)) { dLife[i] = 0; continue; }
            }
            int b = live * 16;
            // (Transform: none but the place; custom: velocity and size.)
            _dBuf[b] = 1; _dBuf[b + 1] = 0; _dBuf[b + 2] = 0; _dBuf[b + 3] = (float)dPos[k];
            _dBuf[b + 4] = 0; _dBuf[b + 5] = 1; _dBuf[b + 6] = 0; _dBuf[b + 7] = (float)dPos[k + 1];
            _dBuf[b + 8] = 0; _dBuf[b + 9] = 0; _dBuf[b + 10] = 1; _dBuf[b + 11] = (float)dPos[k + 2];
            _dBuf[b + 12] = (float)dVel[k]; _dBuf[b + 13] = (float)dVel[k + 1]; _dBuf[b + 14] = (float)dVel[k + 2]; _dBuf[b + 15] = (float)dSize[i];
            live++;
        }
        Commit(_drops, _dBuf, live);
        LiveDrops = live;
    }

    void StepFoam(double dt)
    {
        int live = 0;
        double settle = Math.Exp(-1.2 * dt);
        for (int i = 0; i < nF; i++)
        {
            if (fLifeA[i] <= 0) continue;
            fAge[i] += dt;
            if (fAge[i] >= fLifeA[i]) { fLifeA[i] = 0; continue; }
            int k = i * 3, q = i * 4;
            // Its own push dies away; the current carries it on.
            fVel[q] *= settle;
            fVel[q + 1] *= settle;
            fPos[k] += (fVel[q] + fVel[q + 2]) * dt;
            fPos[k + 2] += (fVel[q + 1] + fVel[q + 3]) * dt;
            // (Now and then, the water under it again: a river runs downhill, and its current changes.)
            if ((i + _frame) % 6 == 0 && (fVel[q + 2] != 0 || fVel[q + 3] != 0))
            {
                if (!WaterAt(fPos[k], fPos[k + 2], out var surface, out _, out var cx, out var cz)) { fLifeA[i] = 0; continue; }
                fPos[k + 1] = surface;
                fVel[q + 2] = cx;
                fVel[q + 3] = cz;
            }
            double u = fAge[i] / fLifeA[i];
            double s0 = fShape[q], s1 = fShape[q + 1];
            bool ring = fShape[q + 2] > 0.5;
            // (Foam spreads fast at first and then slowly; a ring widens evenly.)
            float size = (float)(s0 + (s1 - s0) * (ring ? u : Math.Sqrt(u)));
            float turn = (float)(fShape[q + 3] * Math.Tau);
            float c = MathF.Cos(turn) * size, s = MathF.Sin(turn) * size;
            int b = live * 16;
            _fBuf[b] = c; _fBuf[b + 1] = 0; _fBuf[b + 2] = s; _fBuf[b + 3] = (float)fPos[k];
            _fBuf[b + 4] = 0; _fBuf[b + 5] = 1; _fBuf[b + 6] = 0; _fBuf[b + 7] = (float)(fPos[k + 1] + 0.012 + 0.006 * fShape[q + 3]);
            _fBuf[b + 8] = -s; _fBuf[b + 9] = 0; _fBuf[b + 10] = c; _fBuf[b + 11] = (float)fPos[k + 2];
            _fBuf[b + 12] = (float)u; _fBuf[b + 13] = (float)fStrength[i]; _fBuf[b + 14] = ring ? 1 : 0; _fBuf[b + 15] = (float)fShape[q + 3];
            live++;
        }
        Commit(_foam, _fBuf, live);
        LiveFoam = live;
    }

    static void Commit(MultiMesh mm, float[] buf, int live)
    {
        if (live > 0) RenderingServer.MultimeshSetBuffer(mm.GetRid(), buf);
        mm.VisibleInstanceCount = live;
    }
}
