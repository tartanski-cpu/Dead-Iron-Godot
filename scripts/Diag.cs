using System;
using System.Text;
using Godot;

namespace DeadIron;

/// <summary>
/// What the headset is drawn from, written to the log (adb logcat -s godot), made for the grey picture
/// after a place loaded on the Quest (its cause: scripts/Main.cs StartXr). With any of the switches below
/// (on the headset from its args file, scripts/Args.cs) it writes, once a second for the first 40 s and
/// then every 5 s: the XR world origin (what the headset's picture is drawn from) beside the player's
/// origin node and eye, the ground under the eye, the camera in use and what was drawn last frame.
///
/// Command line (after --), for tests over the cable:
/// --diag also takes small pictures from the eye at 3, 8, 15 and 25 s (a plain camera at the headset's
/// own place, drawn into a small picture of its own) and writes them to the log as JPEG in base64
/// (lines "WIT name k/n ..."; join them in order and decode);
/// --nofog, --skycolour (the sky drawn plain magenta, so the sky can be told from anything grey in front),
/// --noterrain, --nonear, --nofar, --plainground (the ground drawn with a plain material, not its own shader),
/// --nothings, --noclutter, --nowater, --nobarn, --notrucks, --nohud, --noshadows,
/// --fov0 (foveation off), --fixorigin (the XR world origin put on the player's origin every frame),
/// --nocard (no loading card while the place is built), --sub (foveation's squeezed "subsampled" pictures back on:
/// the grey picture's cause, scripts/Main.cs StartXr), --fovfixed=N (foveation held at level N, 0-3, not dynamic). The start menu's --menuto=id starts a map from the menu by itself.
/// For the picture's sharpness and its cost (scripts/Main.cs StartXr): --rts=X (each eye's picture X times the
/// headset's recommended size, over renderScale), --novrs (no foveated drawing), --vrs (foveated drawing whatever the
/// data says), --msaa4, --nograss. Each line then also gives the frame's GPU time (mean and worst over the line's
/// interval) and the frames late.
/// --fakexr (a desktop only): the menu and the game build their headset nodes (XR origins and cameras) as in the
/// headset, without one, so the XR world origin's handling can be watched on a desktop.
/// --mobilevr (a desktop only): drawn in stereo by Godot's own phone-viewer interface, both eyes in one pass as
/// in the headset (multiview), side by side on the screen, to see the stereo drawing's faults on a desktop.
/// </summary>
public partial class Diag : Node
{
    public Main Game;
    public Player Player;
    public Chunk C;
    public Terrain Ground;

    public static bool MobileVr, FakeXr, NoCard, Pictures, NoFog, SkyColour, NoTerrain, NoNear, NoFar, PlainGround, NoThings, NoClutter, NoWater, NoBarn, NoTrucks, NoHud, NoShadows, Fov0, FixOrigin, Scale1, Msaa0, Centre, Sub, Msaa4, Vrs, NoVrs, NoGrass;
    /// <summary>--rts=X: each eye's picture X times the headset's recommended size; 0 none.</summary>
    public static float Rts;
    /// <summary>--fovfixed=N: foveation held at level N (0-3), not dynamic; -1 none.</summary>
    public static int FovFixed = -1;
    static bool _read;

    /// <summary>
    /// A diag line: to the log, and in the headset also to diag-&lt;date-time&gt;.txt in the game's own folder there
    /// (/sdcard/Android/data/com.tartanski.deadiron/files/), so a session played as usual can be read
    /// afterwards over the cable (adb pull) without the log having been watched at the time.
    /// </summary>
    public static void Out(string line)
    {
        GD.Print(line);
        if (OS.GetName() != "Android") return;
        if (!_fileTried)
        {
            _fileTried = true;
            const string dir = "/sdcard/Android/data/com.tartanski.deadiron/files";
            try
            {
                DirAccess.MakeDirRecursiveAbsolute(dir);
                // (A file of its own for each start, named by the headset's clock: one name for all was found
                // holding only the last start.)
                string path = $"{dir}/diag-{DateTime.Now:yyyyMMdd-HHmmss}.txt";
                _file = FileAccess.Open(path, FileAccess.ModeFlags.Write);
                if (_file == null) GD.Print($"diag: {path} not opened: {FileAccess.GetOpenError()}");
                else
                {
                    GD.Print($"diag: lines also in {path}");
                    _file.StoreLine($"=== {Time.GetDatetimeStringFromSystem()} (headset clock), unix {Time.GetUnixTimeFromSystem():0}, version {ProjectSettings.GetSetting("application/config/version")}");
                }
            }
            catch (Exception e) { GD.Print($"diag: file failed: {e.Message}"); _file = null; }
        }
        if (_file == null) return;
        _file.StoreLine(line);
        _file.Flush();
    }
    static FileAccess _file;
    static bool _fileTried;
    bool _centred;

    /// <summary>Read the switches (once).</summary>
    public static void ReadArgs()
    {
        if (_read) return;
        _read = true;
        foreach (var a in Args.User)
        {
            switch (a)
            {
                case "--diag": Pictures = true; break;
                case "--nofog": NoFog = true; break;
                case "--skycolour": SkyColour = true; break;
                case "--noterrain": NoTerrain = true; break;
                case "--nonear": NoNear = true; break;
                case "--nofar": NoFar = true; break;
                case "--plainground": PlainGround = true; break;
                case "--nothings": NoThings = true; break;
                case "--noclutter": NoClutter = true; break;
                case "--nowater": NoWater = true; break;
                case "--nobarn": NoBarn = true; break;
                case "--notrucks": NoTrucks = true; break;
                case "--nohud": NoHud = true; break;
                case "--noshadows": NoShadows = true; break;
                case "--fov0": Fov0 = true; break;
                case "--fixorigin": FixOrigin = true; break;
                case "--scale1": Scale1 = true; break;
                case "--msaa0": Msaa0 = true; break;
                case "--centre": Centre = true; break;
                case "--nocard": NoCard = true; break;
                case "--fakexr": FakeXr = true; break;
                case "--mobilevr": MobileVr = true; break;
                case "--sub": Sub = true; break;
                case "--msaa4": Msaa4 = true; break;
                case "--vrs": Vrs = true; break;
                case "--novrs": NoVrs = true; break;
                case "--nograss": NoGrass = true; break;
            }
            if (a.StartsWith("--rts=") && float.TryParse(a.Substring(6), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float rts)) Rts = Math.Clamp(rts, 0.5f, 2f);
            if (a.StartsWith("--fovfixed=") && int.TryParse(a.Substring(11), out int lv)) FovFixed = Math.Clamp(lv, 0, 3);
        }
    }

    /// <summary>A step of the game's start written to the log with the time since the place began loading (with a switch).</summary>
    public static void Step(string what, System.Diagnostics.Stopwatch clock)
    {
        if (Switches() != "") Out($"diag step: {what} at {clock.ElapsedMilliseconds} ms");
    }

    /// <summary>The switches that change the scene, said in one line (empty: none).</summary>
    public static string Switches()
    {
        var b = new StringBuilder();
        void S(bool on, string n) { if (on) b.Append(' ').Append(n); }
        S(Pictures, "diag"); S(NoFog, "nofog"); S(SkyColour, "skycolour"); S(NoTerrain, "noterrain"); S(NoNear, "nonear"); S(NoFar, "nofar");
        S(PlainGround, "plainground"); S(NoThings, "nothings"); S(NoClutter, "noclutter"); S(NoWater, "nowater"); S(NoBarn, "nobarn");
        S(NoTrucks, "notrucks"); S(NoHud, "nohud"); S(NoShadows, "noshadows"); S(Fov0, "fov0"); S(FixOrigin, "fixorigin"); S(Scale1, "scale1"); S(Msaa0, "msaa0"); S(Centre, "centre"); S(NoCard, "nocard"); S(FakeXr, "fakexr"); S(MobileVr, "mobilevr"); S(Sub, "sub");
        S(Msaa4, "msaa4"); S(Vrs, "vrs"); S(NoVrs, "novrs"); S(NoGrass, "nograss");
        if (FovFixed >= 0) b.Append(" fovfixed=").Append(FovFixed);
        if (Rts > 0) b.Append(" rts=").Append(Rts.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return b.ToString();
    }

    /// <summary>--mobilevr: Godot's phone-viewer interface made the headset (stereo, multiview), no lens bending. True if it is.</summary>
    public static bool StartMobileVr(Viewport vp)
    {
        if (!MobileVr) return false;
        if (XRServer.FindInterface("Native mobile") is not MobileVRInterface m) { Out("diag: no Native mobile interface"); return false; }
        m.K1 = 0; m.K2 = 0; m.Oversample = 1; m.EyeHeight = 1.7;
        if (!m.IsInitialized() && !m.Initialize()) { Out("diag: Native mobile would not start"); return false; }
        XRServer.PrimaryInterface = m;
        // (Stereo drawing begins once the game is built, in _Ready: loading the truck's model with it on stuck here for ever.)
        Out($"diag: stereo by Native mobile, views {m.GetViewCount()}");
        return true;
    }

    double _t, _next = 0.5;
    // The frames' GPU time and lateness since the last line.
    double _gpuSum, _gpuMax;
    int _frames, _late;
    int _line;
    readonly double[] _shotAt = { 3, 8, 15, 25 };
    int _shot;
    bool _taking;
    string _lastNodes = "";

    public override void _Ready()
    {
        if (MobileVr) GetViewport().UseXR = true;
        RenderingServer.ViewportSetMeasureRenderTime(GetViewport().GetViewportRid(), true);
        Apply();
        var xr = XRServer.FindInterface("OpenXR") as OpenXRInterface;
        if (xr != null && xr.IsInitialized())
        {
            if (Fov0) { xr.FoveationDynamic = false; xr.FoveationLevel = 0; }
            var vp = GetViewport();
            Out($"diag start: switches[{Switches()} ] foveation {xr.FoveationLevel} dynamic {xr.FoveationDynamic} subsampled {xr.FoveationWithSubsampledImages} vrs {vp.VrsMode}, render size {xr.GetRenderTargetSize()}, multiplier {xr.RenderTargetSizeMultiplier}, msaa {vp.Msaa3D}, scale {vp.Scaling3DScale} {vp.Scaling3DMode}, play area {xr.XRPlayAreaMode}, refresh {xr.DisplayRefreshRate}, adapter {RenderingServer.GetVideoAdapterName()}, reference space setting {ProjectSettings.GetSetting("xr/openxr/reference_space")}, depth submitted {ProjectSettings.GetSetting("xr/openxr/submit_depth_buffer")}");
            xr.SessionVisible += () => Out($"diag t={_t:0.0}: XR session VISIBLE (not focused)");
            xr.SessionFocussed += () => Out($"diag t={_t:0.0}: XR session FOCUSED");
            xr.SessionStopping += () => Out($"diag t={_t:0.0}: XR session STOPPING");
            xr.SessionLossPending += () => Out($"diag t={_t:0.0}: XR session LOSS PENDING");
            xr.PoseRecentered += () => Out($"diag t={_t:0.0}: XR POSE RECENTERED (reference space changed)");
        }
        else Out($"diag start (no headset): switches[{Switches()} ]");
    }

    /// <summary>Hide or change what the switches name.</summary>
    void Apply()
    {
        var g = (Node)Game;
        void Hide(string name) { if (g.GetNodeOrNull(name) is Node3D n) { n.Visible = false; Out($"diag: {name} hidden"); } }
        if (NoTerrain) Hide("Terrain");
        if (NoThings) { Hide("Place"); Hide("Trees"); }
        if (NoClutter) Hide("Clutter");
        if (NoGrass) Hide("Grass");
        if (NoWater) Hide("Water");
        if (NoBarn) Hide("Barn");
        if (NoTrucks) Hide("Trucks");
        if (NoHud) Hide("Hud");
        if (g.GetNodeOrNull("Sun") is DirectionalLight3D sun && NoShadows) sun.ShadowEnabled = false;
        foreach (var c in g.GetChildren())
            if (c is WorldEnvironment we && we.Environment != null)
            {
                if (NoFog) we.Environment.FogEnabled = false;
                if (SkyColour)
                {
                    we.Environment.BackgroundMode = Godot.Environment.BGMode.Color;
                    we.Environment.BackgroundColor = new Color(1, 0, 1);
                    we.Environment.AmbientLightSource = Godot.Environment.AmbientSource.Color;
                    we.Environment.AmbientLightColor = new Color(0.6f, 0.6f, 0.6f);
                }
                var e = we.Environment;
                Out($"diag env: background {e.BackgroundMode}, fog {e.FogEnabled} {e.FogMode} density {e.FogDensity} depth {e.FogDepthBegin}-{e.FogDepthEnd} sky affect {e.FogSkyAffect}, tonemap {e.TonemapMode}, glow {e.GlowEnabled}, ssao {e.SsaoEnabled}");
            }
    }

    public override void _Process(double delta)
    {
        _t += delta;
        double gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(GetViewport().GetViewportRid());
        _gpuSum += gpu; _gpuMax = Math.Max(_gpuMax, gpu); _frames++;
        float hz = XRServer.PrimaryInterface is OpenXRInterface o && o.DisplayRefreshRate > 0 ? o.DisplayRefreshRate : 72;
        if (delta > 1.5 / hz) _late++;
        var eye = Player.Eye;
        var origin = Player.Origin;
        if (FixOrigin && origin != null && origin.IsInsideTree()) XRServer.WorldOrigin = origin.GlobalTransform;
        // (--centre: once the headset knows where the head is, the tracking space is turned and moved so the
        // head stands over the player's origin, its height kept: the maps branch's try, as a switch.)
        if (Centre && !_centred && XRServer.GetHmdTransform().Origin != Vector3.Zero)
        {
            _centred = true;
            Out($"diag t={_t:0.0}: centring on the head (head at {V(XRServer.GetHmdTransform().Origin)} in the tracking space)");
            XRServer.CenterOnHmd(XRServer.RotationMode.ResetButKeepTilt, true);
        }
        if (_t >= _next)
        {
            _next += _t < 40 ? 1 : 5;
            try { Line(); } catch (Exception e) { Out($"diag line failed: {e.Message}"); }
        }
        if (Pictures && !_taking && _shot < _shotAt.Length && _t >= _shotAt[_shot])
        {
            _shot++;
            Witness($"s{_shot}");
        }
    }

    static string V(Vector3 v) => $"({v.X:0.00},{v.Y:0.00},{v.Z:0.00})";

    void Line()
    {
        var vp = GetViewport();
        var eye = Player.Eye;
        var origin = Player.Origin;
        var wo = XRServer.WorldOrigin;
        var hmd = XRServer.GetHmdTransform();
        // Where the headset's picture is drawn from: the world origin times the head's tracked pose.
        var drawn = wo * hmd;
        var cam = vp.GetCamera3D();
        float groundDrawn = C.HeightAt(drawn.Origin.X, drawn.Origin.Z);
        var ep = eye.GlobalPosition;
        float groundEye = C.HeightAt(ep.X, ep.Z);
        ulong objs = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalObjectsInFrame);
        ulong prims = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame);
        ulong draws = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame);
        string tiles = Ground is PlaceTerrain pt ? $" tiles {pt.Tiles} hole {pt.Hole}" : "";
        string gpu = _frames > 0 ? $" gpu {_gpuSum / _frames:0.0} ms (worst {_gpuMax:0.0}) late {_late}/{_frames}" : "";
        _gpuSum = 0; _gpuMax = 0; _frames = 0; _late = 0;
        Out($"diag t={_t:0.0} fps {Engine.GetFramesPerSecond():0}{gpu} | drawn-from {V(drawn.Origin)} look {V(-drawn.Basis.Z)} ground {groundDrawn:0.00} (head {drawn.Origin.Y - groundDrawn:0.00} m up) | world origin {V(wo.Origin)} scale {XRServer.WorldScale:0.00} | origin node {(origin != null ? V(origin.GlobalPosition) : "none")} current {origin?.Current} | eye node {V(ep)} local {V(eye.Position)} (ground {groundEye:0.00}) | hmd {V(hmd.Origin)} | camera {(cam != null ? cam.GetPath().ToString() : "NONE")} near {cam?.Near} far {cam?.Far} mask {cam?.CullMask} | frame objs {objs} prims {prims} draws {draws}{tiles}");
        // The XR origins and cameras in the scene (written again only when they change).
        var sb = new StringBuilder();
        foreach (var n in GetTree().Root.FindChildren("*", "XROrigin3D", true, false))
            sb.Append($" origin {n.GetPath()} current {((XROrigin3D)n).Current};");
        foreach (var n in GetTree().Root.FindChildren("*", "Camera3D", true, false))
            sb.Append($" camera {n.GetPath()} ({n.GetClass()}) current {((Camera3D)n).Current} at {V(((Camera3D)n).GlobalPosition)};");
        var s = sb.ToString();
        string key = System.Text.RegularExpressions.Regex.Replace(s, @"at \([^)]*\)", "");
        if (key != _lastNodes || _line++ % 10 == 0) { _lastNodes = key; Out($"diag nodes:{s}"); }
    }

    /// <summary>
    /// A small picture from where the headset's picture is drawn (world origin times the head's pose),
    /// and one from the eye node, each by a plain camera into a picture of its own; written to the log.
    /// </summary>
    async void Witness(string name)
    {
        _taking = true;
        try
        {
            var drawn = XRServer.WorldOrigin * XRServer.GetHmdTransform();
            await Picture($"{name}-drawn", drawn);
            await Picture($"{name}-eye", Player.Eye.GlobalTransform);
        }
        catch (Exception e) { Out($"diag picture failed: {e.Message}"); }
        _taking = false;
    }

    async System.Threading.Tasks.Task Picture(string name, Transform3D at)
    {
        var sv = new SubViewport { Size = new Vector2I(192, 108), RenderTargetUpdateMode = SubViewport.UpdateMode.Once, Msaa3D = Viewport.Msaa.Disabled };
        var cam = new Camera3D { Fov = 90, Near = 0.05f, Far = 5000, Current = true };
        sv.AddChild(cam);
        AddChild(sv);
        cam.GlobalTransform = at;
        for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var img = sv.GetTexture().GetImage();
        sv.QueueFree();
        if (img == null) { Out($"WIT {name} no picture"); return; }
        if (img.IsCompressed()) img.Decompress();
        img.Convert(Image.Format.Rgb8);
        // The picture's colours in 4 x 3 blocks (hex), readable without decoding it.
        var sb = new StringBuilder();
        int w = img.GetWidth(), h = img.GetHeight();
        for (int by = 0; by < 3; by++)
        {
            for (int bx = 0; bx < 4; bx++)
            {
                float r = 0, gg = 0, b = 0; int n = 0;
                for (int y = by * h / 3; y < (by + 1) * h / 3; y += 3)
                    for (int x = bx * w / 4; x < (bx + 1) * w / 4; x += 3) { var c = img.GetPixel(x, y); r += c.R; gg += c.G; b += c.B; n++; }
                sb.Append(new Color(r / n, gg / n, b / n).ToHtml(false)).Append(bx < 3 ? ' ' : '|');
            }
        }
        Out($"WIT {name} at {V(at.Origin)} look {V(-at.Basis.Z)} blocks {sb}");
        var data = Convert.ToBase64String(img.SaveJpgToBuffer(0.75f));
        const int part = 1800;
        int parts = (data.Length + part - 1) / part;
        for (int k = 0; k < parts; k++)
            Out($"WIT {name} {k + 1}/{parts} {data.Substring(k * part, Math.Min(part, data.Length - k * part))}");
    }
}
