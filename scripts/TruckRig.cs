using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// Any free truck got into and driven (docs/ANYTRUCK.md; the web game's App.chooseFocus and its rig a truck).
///
/// A RIG is one truck drawn whole and worked by hand: her cab's controls, dials, engine bay, parts, hook and
/// sound. The FOCUS is the rig you are at: the one you sit in, else the one whose hook is in your hand, else the
/// nearest by her body. Everything in Drive that says "her" means the focus: `_t`, `_body`, `_controls` and the
/// rest are the focus rig's own, handed on below. The rest of the trucks are drawn as scripts/OtherTrucks.cs
/// draws them (one still shape, wheels turning), but for a rig left with something the still shape cannot show
/// (her engine running, a panel or cap open, her hook out): that one goes on being drawn whole while you are near.
/// </summary>
public partial class Drive
{
    sealed class Rig
    {
        public string id;
        public TruckState t;
        public VehicleSpec T;
        public Kit kit;
        /// <summary>All of her that is drawn, her hook and cable too: hidden as one.</summary>
        public Node3D root;
        public Node3D body;
        public readonly List<Node3D> holders = new();
        public readonly List<MeshInstance3D> tyres = new();
        /// <summary>A tracked kind's road wheels and tracks (scripts/TrackGear.cs), or null.</summary>
        public TrackGear track;
        /// <summary>Parts of her turned as her state says (scripts/Movers.cs), or null.</summary>
        public Movers movers;
        /// <summary>Each tyre's let-down and loaded foot as drawn (eased; the web game's TruckView.squash, footLoad).</summary>
        public readonly List<double> squash = new(), footLoad = new(), spin = new();
        public readonly double[] prevPos = new double[3], prevQuat = new double[4];
        public readonly List<Control> controls = new();
        public CabHands hands;
        public TruckParts parts;
        public Dials dials;
        public CabLamp cabLamp;
        /// <summary>Her engine bay worked on foot (stage 5: scripts/EngineBay.cs).</summary>
        public EngineBay bay;
        public PartHands partHands;
        public HookHands hook;
        /// <summary>A rotator's radio remote (docs/ROTATOR.md); null for any other.</summary>
        public RotatorRemote remote;
        /// <summary>Her dash compass's drum (null if her model has none).</summary>
        public CabCompass compass;
        /// <summary>Her dash GPS (null off a whole place).</summary>
        public GpsUnit gps;
        public CabRadio cb;
        /// <summary>Her engine heard (the web game's engine sound, scripts/EngineAudio.cs), made when first wanted.</summary>
        public EngineAudio audio;
        public bool[] wheelWet;
        public Vector3? d2b, engineHeard;
        /// <summary>A wreck's grimed glass: clear enough to drive by from her own seat only.</summary>
        public StandardMaterial3D grime;
        /// <summary>Drawn now (the focus, or a rig the still shape will not do for).</summary>
        public bool live;
    }

    readonly Dictionary<string, Rig> _rigs = new();
    /// <summary>The rig being worked on now: the focus, but while another live rig is built or drawn (`As`).</summary>
    Rig _r;
    Rig _focus;
    readonly HashSet<string> _shown = new();

    string ID => _r.id;
    TruckState _t => _r?.t;
    VehicleSpec _T => _r.T;
    Kit _kit => _r.kit;
    Node3D _body => _r?.body;
    List<Node3D> _holders => _r.holders;
    List<MeshInstance3D> _tyres => _r.tyres;
    List<double> _squash => _r.squash;
    List<double> _footLoad => _r.footLoad;
    List<double> _spin => _r.spin;
    double[] _prevPos => _r.prevPos;
    double[] _prevQuat => _r.prevQuat;
    TrackGear _track => _r.track;
    Movers _movers => _r.movers;
    List<Control> _controls => _r.controls;
    CabHands _hands => _r.hands;
    TruckParts _parts => _r.parts;
    Dials _dials => _r.dials;
    CabLamp _cabLamp => _r.cabLamp;
    EngineBay _bay => _r.bay;
    PartHands _partHands => _r.partHands;
    HookHands _hook => _r.hook;
    RotatorRemote _remote => _r.remote;
    CabCompass _compass => _r.compass;
    GpsUnit _gps => _r.gps;
    CabRadio _cb => _r.cb;
    EngineAudio _audio => _r.audio;
    bool[] _wheelWet => _r.wheelWet;

    /// <summary>Something done for another rig as if she were the focus.</summary>
    void As(Rig rig, Action what)
    {
        var was = _r;
        _r = rig;
        try { what(); } finally { _r = was; }
    }

    /// <summary>A truck's rig, built if she has none yet (null: a kind not exported, or no such truck).</summary>
    Rig RigOf(string id)
    {
        if (_rigs.TryGetValue(id, out var had)) return had;
        if (!_sim.trucks.TryGetValue(id, out var t) || !Exported(t.spec)) return null;
        var clock = Stopwatch.StartNew();
        var T = Data.SpecOf(t);
        var rig = new Rig { id = id, t = t, T = T, kit = Kit.Of(T), wheelWet = new bool[t.wheels.Count], root = new Node3D { Name = $"Rig_{id}" } };
        AddChild(rig.root);
        Array.Copy(t.pos, rig.prevPos, 3);
        Array.Copy(t.quat, rig.prevQuat, 4);
        As(rig, () => BuildView(GD.Load<PackedScene>(ModelPath(t.spec))));
        if (t.wreck != null) DressWreck(rig);
        if (rig.gps != null && _rumours != null) rig.gps.Tips = _rumours.Told;
        rig.root.Visible = false;
        _rigs[id] = rig;
        GD.Print($"[drive] {id} ({t.spec}) made ready to work and drive in {clock.ElapsedMilliseconds} ms");
        return rig;
    }

    /// <summary>A wreck drawn whole wears what her still shape does (scripts/WreckLook.cs): livery, rust, moss, grimed glass, and lacks what she has lost.</summary>
    static void DressWreck(Rig rig)
    {
        var t = rig.t;
        rig.grime = WreckLook.Grime();
        foreach (var n in rig.body.GetChildren()) if (n is MeshInstance3D m && m.Name == "Body") WreckLook.Rework(m, t, rig.grime);
        var off = WreckLook.Off(t.spec, t.decay);
        foreach (var c in rig.bay.Controls)
        {
            if (c.Moving.GetNodeOrNull<MeshInstance3D>("mesh") is MeshInstance3D m) WreckLook.Rework(m, t, rig.grime);
            if (off.Contains(c.Mesh + "_")) c.Lost();
        }
        rig.partHands.Dress(m => WreckLook.Rework(m, t, rig.grime));
        for (int i = 0; i < rig.tyres.Count; i++) rig.tyres[i].SetInstanceShaderParameter("tyre_age", WreckLook.TyreAge(t));
    }

    // ---- which truck you are at ----

    /// <summary>How far a point is from her body (m, on the ground): her footprint, not her middle.</summary>
    static double FromBody(TruckState t, Vector3 at)
    {
        var R = Data.SpecOf(t).body.rub;
        var d = Vehicle.WorldToDesign(t, new[] { at.X, t.pos[1], at.Z });
        return M.len2(Math.Max(Math.Abs(d[0]) - R.half, 0), Math.Max(R.ends[0] - d[2], Math.Max(d[2] - R.ends[1], 0)));
    }

    /// <summary>The checks made before there was a choice keep to the first truck.</summary>
    bool OneTruck => HandCheck || DeskCheck || FootCheck || HookCheck || KitCheck || StrapCheck || AnchorCheck || RopeCheck || ShovelCheck || BagCheck || RumourCheck || CraneCheck || ToolCheck || PartCheck || InputCheck || SeatCheck || RotatorCheck || JobCheck || Auto;

    /// <summary>
    /// The truck you are at (App.chooseFocus): kept while you sit in her, have her hook or a hand on her; else the
    /// nearest body within `focusWithin`, nearer by `focusMargin` than the one you are at (so it does not flicker between
    /// two; the web's metre left you at the wrong one of two parked side by side in the barn).
    /// </summary>
    void ChooseFocus()
    {
        if (_seated || OneTruck || _hook.Busy || _remote?.Held == true || _bay.Hands.DeskHeld != null || _bay.Hands.HeldBy(0) != null || _bay.Hands.HeldBy(1) != null) return;
        var eye = _p.Eye.GlobalPosition;
        string want = _focus.id;
        double best = FromBody(_t, eye) - _s.F("focusMargin", 0.25f), within = _s.F("focusWithin", 9);
        foreach (var t in _sim.trucks.Values)
        {
            if (t.id == _focus.id || !Exported(t.spec)) continue;
            double d = FromBody(t, eye) + (Data.SpecOf(t).trailer != null ? 0.3 : 0);
            if (d < best && d < within) { want = t.id; best = d; }
        }
        if (want != _focus.id) FocusOn(want);
    }

    void FocusOn(string id)
    {
        var rig = RigOf(id);
        if (rig == null || rig == _focus) return;
        if (_focus != null)
        {
            _hands.ReleaseAll();
            _bay.Hands.ReleaseAll();
            _hook.Leave();
            _remote?.PutBack();
            _partHands.Leave();
        }
        _r = _focus = rig;
        RotatorRemote.I = rig.remote;
        Array.Copy(rig.t.pos, rig.prevPos, 3);
        Array.Copy(rig.t.quat, rig.prevQuat, 4);
        _tools?.Rebind(rig.bay, rig.partHands);
        _steer = rig.t.steer;
        _steerTouched = _stickSteered = false;
        _steerBy = SteerBy.Hand;
        _deskThrottle = 0;
        _deskWas = null;
        _said = "";
        if (_tools != null) GD.Print($"[drive] at {id} ({rig.t.spec})");
        Live();
    }

    /// <summary>Whether her still shape would show her wrongly: something running, open, off her or out.</summary>
    static bool Astir(TruckState t)
    {
        var p = t.parts;
        var gone = WreckLook.Open(t);
        if (t.engine.running || t.engine.cranking || Math.Abs(t.engine.rpm) >= 1 || t.winch.hook != "home" || t.winch.cable > Data.SpecOf(t).winch.minCable + 0.05) return true;
        if (t.bonnet[0] && !gone[0] || t.bonnet[1] && !gone[1] || t.gate || p.locker || p.fuelCap || p.radCap || p.oilCap || p.drain || t.unbolted.Count > 0 || t.lights || t.dome) return true;
        if (t.spade != null && (t.spade.down > 0 || t.spade.want > 0)) return true;
        if (t.lines != null && t.lines.Exists(w => w.hook != "home")) return true;
        if (t.jib != null)
        {
            var C = Data.SpecOf(t).crane;
            if (Math.Abs(t.jib.slew - C.stowDeg * Math.PI / 180) > 0.02 || Math.Abs(t.jib.luff - C.startDeg * Math.PI / 180) > 0.02 || t.jib.ext > 0.02 || Array.Exists(t.jib.legs, l => l > 0.02)) return true;
        }
        return t.wreck == null && t.gone.Count != Loose.GoneAtStart(t.spec, t.decay).Count;
    }

    /// <summary>Which rigs are drawn whole this frame; OtherTrucks draws the rest.</summary>
    void Live()
    {
        _shown.Clear();
        var eye = _p.Eye.GlobalPosition;
        float within = _s.F("rigWithin", 150);
        foreach (var rig in _rigs.Values)
        {
            bool live = rig == _focus || (Astir(rig.t) && W(rig.t.pos).DistanceTo(eye) < within);
            if (live && !rig.live) { Array.Copy(rig.t.pos, rig.prevPos, 3); Array.Copy(rig.t.quat, rig.prevQuat, 4); }
            rig.live = live;
            rig.root.Visible = live;
            if (live) _shown.Add(rig.id);
            // (Her sound: made when she is first the focus or astir; quiet, and costing nothing, when neither.)
            if (live && rig.audio == null) MakeSound(rig);
            if (rig.audio != null) rig.audio.Quiet = !live;
        }
    }

    void MakeSound(Rig rig)
    {
        rig.audio = new EngineAudio { Name = $"EngineAudio_{rig.id}" };
        AddChild(rig.audio);
        rig.audio.Setup(rig.T, rig.t.spec);
    }

    /// <summary>Why she cannot be got into, or null if her seat is free.</summary>
    string SeatRefusal()
    {
        if (_t.driver != null && _t.driver != ME) return "Somebody is in her seat";
        if (_T.trailer != null) return "She has no seat";
        if (Simulation.CabTipped(_t)) return "Her cab is tipped: let it down first";
        return null;
    }

    /// <summary>The trucks besides your first one, as a save keeps them (yours; the wrecks are kept by the rumours).</summary>
    public List<TruckState> OtherOwn() => _sim.trucks.Values.Where(t => t.id != FIRST && t.wreck == null).ToList();
    /// <summary>The truck you sit in, or null.</summary>
    public string SeatedIn => _seated ? _focus.id : null;
}
