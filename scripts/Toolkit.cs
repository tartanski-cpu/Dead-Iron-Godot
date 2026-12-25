using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// The tools and supplies in the player's hands (the web game's app/toolkit.ts; the rules are sim/Items.cs, sim/Restore.cs
/// and sim/Workshop.cs; the shapes scripts/ToolModels.cs; where each works on her scripts/WorkSpots.cs).
///
/// The hand tools are always with you: they come off the TOOL PANEL (scripts/ToolPanel.cs: Tab; in the headset the right
/// hand's A, or a grip over your right shoulder), and seven of them are on the desktop's number keys. The cans, the booster,
/// the batteries, the jack and so on stand on the barn's bench (or on a mat beside her) and are taken there or off the panel.
/// VR: a tool is held while its grip is; its trigger works it where its end is; a can pours tipped over its open filler.
/// Desktop: the click, held, works it where you look; Q puts it back.
///
/// With a tool in hand every place on her it works at is ringed. Nothing here says what is wrong with her.
/// Drawn: one mesh a thing and one for each piece that moves; rings, leads and the marks on dents one draw call each.
/// </summary>
public sealed class Toolkit
{
    /// <summary>The things on the desktop's number keys, in the keys' order.</summary>
    public static readonly string[] HOTBAR = { "spanner", "oilcan", "jerry", "water", "engineOil", "booster", "batteries" };
    /// <summary>The panel's three rows of things: the hand tools; the bench's; what is bought.</summary>
    public static readonly string[] TOOLS = { "spanner", "screwdriver", "impact", "oilcan", "multimeter", "gauge", "tester", "tyreGauge", "pump", "brush", "hammer", "grinder", "welder", "primer", "paint" };
    public static readonly string[] BENCH = { "jerry", "water", "engineOil", "booster", "batteries", "jack", "drainPan" };

    static readonly Dictionary<string, string> NAMES = new()
    {
        ["spanner"] = "spanner", ["screwdriver"] = "screwdriver", ["impact"] = "impact wrench", ["oilcan"] = "penetrating oil", ["multimeter"] = "multimeter", ["gauge"] = "compression gauge",
        ["tester"] = "spark tester", ["tyreGauge"] = "tyre gauge", ["pump"] = "foot pump", ["brush"] = "wire brush", ["hammer"] = "hammer and dolly", ["grinder"] = "angle grinder", ["welder"] = "welder",
        ["primer"] = "primer", ["paint"] = "paint", ["jerry"] = "diesel can", ["water"] = "water can", ["engineOil"] = "engine oil can", ["booster"] = "booster pack", ["batteries"] = "charged batteries",
        ["jack"] = "bottle jack", ["spray"] = "starting spray", ["drainPan"] = "drain pan",
    };
    /// <summary>What each restoration tool does, for the line.</summary>
    static readonly Dictionary<string, string> DOES = new()
    {
        ["brush"] = "brush the rust off, down to bare metal", ["hammer"] = "beat the marked dents out", ["grinder"] = "grind to clean metal, and the edges of holes", ["welder"] = "weld patches over holes ground clean",
        ["patchKit"] = "fill small holes ground clean", ["primer"] = "prime bare metal", ["paint"] = "paint over primer",
    };

    readonly Simulation _sim;
    readonly Node _parent;
    readonly string _me;
    readonly Func<string, Transform3D?> _design;
    readonly Func<float, float, float> _ground;
    readonly Action<string, double, string, double[]> _say;
    EngineBay _bay;
    /// <summary>Every part that comes off her: the bolt tools turn their bolts, the others work their metal.</summary>
    public PartHands Parts;
    public readonly ToolPanel Panel;
    /// <summary>The barn's order board (scripts/ShopBoard.cs), once there is a barn; looked at with nothing nearer to do, the click is its.</summary>
    public ShopBoard Board { get; private set; }
    bool _boardAimed;
    public Action<int, float, float> Pulse = (_, _, _) => { };

    readonly Dictionary<string, ToolModel> _models = new();
    readonly Dictionary<string, Transform3D> _home = new();
    /// <summary>What each hand has (an item's id; desktop: hand 1), and when it was taken.</summary>
    readonly string[] _held = new string[2];
    readonly double[] _took = new double[2];
    readonly bool[] _gripWas = new bool[2], _trigWas = new bool[2];
    bool _deskDown, _deskClick;
    double _now;
    TruckState _t;

    /// <summary>What a tool is doing now, for its sparks, its sound and the way it is held: where, which way the metal faces, whether it is worked and whether it does anything.</summary>
    public struct Job { public string Kind, Act, Surface; public Vector3 At, N, From; public bool On, Biting; public Color Colour, Coat; public double Part; }
    public readonly Job[] Jobs = new Job[2];
    readonly PartHands.Bolt?[] _bolt = new PartHands.Bolt?[2];
    readonly double[] _boltHeld = new double[2];
    readonly string[] _hint = new string[2];
    readonly WorkSpots.Spot?[] _spot = new WorkSpots.Spot?[2];
    readonly List<WorkSpots.Spot> _spots = new();
    /// <summary>Litres poured by the can now, for the readout.</summary>
    public double Pouring;
    /// <summary>A blow of the hammer just struck by a hand (the sound's and the chips').</summary>
    public readonly bool[] Struck = new bool[2];

    static ToolsConfig TL => Data.Config.tools;
    static RestoreConfig R => Data.Config.restore;

    readonly WorkEffects _fx;
    readonly ToolSounds _heard;
    public WorkEffects Fx => _fx;
    readonly MultiMeshInstance3D _rings, _cable, _dents;
    readonly Label3D _tag;
    readonly StandardMaterial3D _pale;

    public Toolkit(Simulation sim, EngineBay bay, string me, Node parent, Vector3 matAt, float matYaw, Action<string, double, string, double[]> say, Func<string, Transform3D?> design, Func<float, float, float> ground, Dictionary<string, Transform3D> homes = null)
    {
        (_sim, _bay, _me, _parent, _say, _design, _ground) = (sim, bay, me, parent, say, design, ground);
        // (In the barn the things stand where the web game keeps them, on and by the bench: `homes`. Else on a mat.)
        string[] stand = { "spanner", "oilcan", "jerry", "water", "engineOil", "booster", "batteries", "jack", "spray", "drainPan" };
        if (homes == null)
        {
            var mat = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.6f, 0.01f, 2.9f) }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.16f, 0.15f, 0.13f), Roughness = 0.9f } };
            mat.Transform = new Transform3D(new Basis(Vector3.Up, matYaw), matAt + new Vector3(0, 0.005f, 0));
            parent.AddChild(mat);
        }
        for (int i = 0; i < stand.Length; i++)
        {
            string kind = stand[i];
            var foot = homes != null && homes.TryGetValue(kind, out var h) ? h
                : homes != null ? default
                : new Transform3D(new Basis(Vector3.Up, matYaw), matAt + new Basis(Vector3.Up, matYaw) * new Vector3(0, 0.012f, -1.3f + i * 0.29f));
            if (foot == default) continue;
            _home[kind] = foot * new Transform3D(Basis.Identity, new Vector3(0, -ToolModels.Bottom(kind), 0));
        }
        var tl = TL.spots;
        MultiMeshInstance3D Many(string name, Mesh mesh, Material mat, int n)
        {
            var m = new MultiMeshInstance3D
            {
                Name = name, TopLevel = true, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = new Aabb(-Vector3.One * 5000, Vector3.One * 10000),
                Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh, InstanceCount = n, VisibleInstanceCount = 0 },
            };
            parent.AddChild(m);
            return m;
        }
        StandardMaterial3D Glow(int priority) => new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, NoDepthTest = true, RenderPriority = priority, Transparency = BaseMaterial3D.TransparencyEnum.Alpha };
        _rings = Many("ToolRings", new TorusMesh { InnerRadius = 0.85f, OuterRadius = 1.05f, Rings = 18, RingSegments = 5 }, Glow(10), 24);
        _dents = Many("DentMarks", new SphereMesh { Radius = 0.5f, Height = 0.4f, RadialSegments = 6, Rings = 2 }, Glow(9), 400);
        _cable = Many("ToolLeads", new CylinderMesh { TopRadius = 1, BottomRadius = 1, Height = 1, RadialSegments = 5, Rings = 1, CapTop = false, CapBottom = false }, new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.6f }, 120);
        _tag = new Label3D { Name = "ToolTag", TopLevel = true, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, RenderPriority = 12, OutlineRenderPriority = 11, FontSize = 40, PixelSize = 0.0007f, OutlineSize = 12, Visible = false };
        parent.AddChild(_tag);
        _pale = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.75f, 0.9f, 0.85f, 0.35f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha };
        Panel = new ToolPanel(parent, sim);

        _fx = new WorkEffects(parent, ground);
        parent.AddChild(_heard = new ToolSounds { Name = "ToolSounds" });
    }

    static Vector3 V(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);

    /// <summary>At another truck: the things in your hands work on her now.</summary>
    public void Rebind(EngineBay bay, PartHands parts)
    {
        _bay = bay;
        Parts = parts;
        for (int h = 0; h < 2; h++) { _bolt[h] = null; _boltHeld[h] = 0; }
    }

    // ---- what is where ----

    /// <summary>Where a thing's grip is when it stands at home (world).</summary>
    public Vector3 HomeOf(string kind) => _home.TryGetValue(kind, out var h) ? h.Origin : Vector3.Zero;
    /// <summary>A thing's working end, from the hand that holds it.</summary>
    public static Vector3 TipOf(string kind) => ToolModels.Tip(kind);
    public static string NameOf(string kind) => NAMES.TryGetValue(kind, out var n) ? n : Shop.NAMES.TryGetValue(kind, out var s) ? s.ToLowerInvariant() : kind;

    ItemState Item(string id) => id != null && _sim.items.TryGetValue(id, out var it) ? it : null;
    string KindOf(string id) => Item(id)?.kind;
    /// <summary>What is in a hand (VR 0 left / 1 right; desktop 1): the item's id, or null.</summary>
    public string Held(int hand) => _held[hand];
    public bool Holding => _held[0] != null || _held[1] != null;
    /// <summary>A tool for bolts or screws in hand.</summary>
    public bool Bolting => Bolts(KindOf(_held[0])) || Bolts(KindOf(_held[1]));
    static bool Bolts(string kind) => kind is "spanner" or "screwdriver" or "impact";
    static bool Power(string kind) => Data.Config.generator.tools.ContainsKey(kind);

    void Take(string id, int hand)
    {
        if (_held[1 - hand] == id) _held[1 - hand] = null;
        _held[hand] = id;
        _took[hand] = _now;
        _boltHeld[hand] = 0;
        _bolt[hand] = null;
        _reach = 0;
        _say("itemTake", hand, id, null);
        Pulse(hand, 0.3f, 0.02f);
    }

    void LetGo(int hand, bool fit)
    {
        var id = _held[hand];
        if (id == null) return;
        _held[hand] = null;
        _bolt[hand] = null;
        _say("itemDrop", fit ? 1 : 0, id, null);
    }

    /// <summary>Everything in the hands back (getting in, the hands wanted for something else).</summary>
    public void LetGoAll() { LetGo(0, false); LetGo(1, false); Panel.Close(); }

    /// <summary>What a rule has taken out of a hand (fitted on her, used up) is no longer in it.</summary>
    void Settle(double dt)
    {
        _now += dt;
        for (int h = 0; h < 2; h++)
        {
            if (_held[h] != null && _now - _took[h] > 0.3 && !(Item(_held[h]) is { place: "held" } it && it.holder == _me)) _held[h] = null;
            Jobs[h] = default;
            _hint[h] = null;
            _spot[h] = null;
            Struck[h] = false;
        }
        Pouring = 0;
        // (Bought off the shelves: it is in the hand once the shop has made it.)
        if (_buying is (string kind, int hand, double till))
        {
            var got = _sim.items.Values.FirstOrDefault(it => it.kind == kind && it.place == "held" && it.holder == _me && it.hand == hand);
            if (got != null) { _held[hand] = got.id; _took[hand] = _now; _buying = null; }
            else if (_now > till) _buying = null;
        }
    }
    (string kind, int hand, double till)? _buying;

    /// <summary>A tile of the panel: the thing taken, put back if it is in the hand, or bought.</summary>
    void FromPanel(string kind, int hand)
    {
        if (_held[hand] != null && KindOf(_held[hand]) == kind) { LetGo(hand, false); return; }
        var it = _sim.items.TryGetValue(kind, out var own) ? own : _sim.items.Values.FirstOrDefault(i => i.kind == kind && i.place != "held") ?? _sim.items.Values.FirstOrDefault(i => i.kind == kind);
        if (it != null)
        {
            if (it.kind == "batteries" && it.place == "fitted") { Say("They are fitted: hers now"); return; }
            if (it.kind == "jack" && Up(it)) { Say("It is holding her up: let it down first"); return; }
            if (_held[hand] != null) LetGo(hand, false);
            Take(it.id, hand);
            Panel.Close();
            return;
        }
        if (Array.IndexOf(Shop.SUPPLIES, kind) < 0) return;
        if (_sim.workshop == null) { Say("The shelves are in the barn"); return; }
        if (_sim.money < Shop.SupplyPrice(kind)) { Say($"£{Shop.SupplyPrice(kind):0}: you have £{_sim.money:0}"); return; }
        if (_held[hand] != null) LetGo(hand, false);
        _say("itemNew", hand, kind, null);
        _buying = (kind, hand, _now + 1);
        Panel.Close();
    }
    bool Up(ItemState it) => it.place == "fitted" && it.wheel is int w && _sim.trucks.TryGetValue(it.on ?? "", out var t) && t.jacks != null && t.jacks.TryGetValue(w, out double up) && up > 0;

    string _note;
    double _noteTill;
    void Say(string s) { _note = s; _noteTill = _now + 4; }

    // ---- what a tool does where it is ----

    /// <summary>The place on her nearest a tool's end (VR), or the middle of the look (desktop).</summary>
    WorkSpots.Spot? Pick(Vector3 from, Vector3? dir, out double off)
    {
        WorkSpots.Spot? best = null;
        off = double.MaxValue;
        foreach (var s in _spots)
        {
            double d;
            if (dir is Vector3 v)
            {
                var to = s.At - from;
                float far = to.Length();
                if (far > (s.Feel || s.Wide ? 2.6f : 2.2f)) continue;
                d = Mathf.RadToDeg(to.AngleTo(v));
                if (d > Math.Max(s.Wide ? 11 : 6, Mathf.RadToDeg(MathF.Atan2(s.Wide ? 0.16f : 0.05f, far)))) continue;
            }
            else if ((d = s.At.DistanceTo(from)) > s.Reach) continue;
            if (d < off) { off = d; best = s; }
        }
        return best;
    }

    /// <summary>
    /// A tool used for a frame. `from`: the eye (desktop, with `dir`) or the tool's end (VR); `tilt`: how far a held can is
    /// tipped (VR, degrees).
    /// </summary>
    void Use(int h, Vector3 from, Vector3? dir, bool down, bool click, double tilt, TruckState t, double dt)
    {
        var it = Item(_held[h]);
        if (it == null) return;
        string kind = it.kind, id = it.id;
        bool xr = dir == null;
        string go = xr ? "trigger" : Pad.I?.InUse == true ? "A" : "click", hold = "hold the " + go;
        if (it.plug != null && _sim.workshop?.LeadFrom(it) is { } from2 && V(from2).DistanceTo(from) > Data.Config.generator.lead) { _say("plug", -1, id, null); Say("The lead has pulled out of its socket"); }
        WorkSpots.Of(kind, t, _design(t.id) ?? Transform3D.Identity, _sim.workshop, it.plug != null, _spots);
        var spot = Pick(from, dir, out double off);
        if (Bolts(kind) && Parts != null)
        {
            var b = Parts.BoltFor(kind, from, dir);
            // (The nearer of a bolt and one of her own places.)
            if (b is PartHands.Bolt c && (spot == null || (xr ? c.at.DistanceTo(from) : Mathf.RadToDeg((c.at - from).AngleTo(dir.Value))) <= off))
            {
                if (kind == "impact" && it.plug == null) { _hint[h] = "it wants the mains: plug it into a wall socket in the barn"; return; }
                WorkBolt(h, b.Value, kind, down, t, dt);
                _hint[h] = $"{hold}: {(c.@out ? "do it up" : "undo it")}{(_boltHeld[h] > 0 ? $" ({_boltHeld[h] / TimeFor(kind, t) * 100:0} %)" : "")}";
                return;
            }
            _bolt[h] = null;
            _boltHeld[h] = 0;
            if (spot != null) Parts.FocusPlace = null;
        }
        if (spot is { } s)
        {
            _spot[h] = s;
            if (s.Shut != null) { _hint[h] = $"{s.Name}: {s.Shut} first"; return; }
            At(h, it, s, from, xr, down, click, tilt, t, dt, go, hold);
            return;
        }
        if (Array.IndexOf(Restore.TOOLS, kind) >= 0) { Metal(h, it, from, dir, down, dt, hold); return; }
        if (R.kits.ContainsKey(kind)) { Kit(h, it, from, dir, down, dt, hold); return; }
        if (kind == "jack") { SetJack(h, it, from, dir, click, t, go); return; }
        _hint[h] = _spots.Count == 0 ? kind == "tester" ? "for a petrol engine's plug leads" : kind == "link" ? "for a tracked truck's track" : null : xr ? "at a ringed place on her" : "look at a ringed place on her";
    }

    static double TimeFor(string kind, TruckState t) => kind == "impact" ? Loose.ImpactTime(t) : Loose.BoltTime(t);

    /// <summary>A bolt tool held on a bolt: after a moment it has turned; let go and on again for the next.</summary>
    void WorkBolt(int h, PartHands.Bolt b, string kind, bool down, TruckState t, double dt)
    {
        if (_bolt[h] is not { } was || was.place != b.place || was.i != b.i) _boltHeld[h] = Math.Min(0, _boltHeld[h]);
        _bolt[h] = b;
        if (!down) { _boltHeld[h] = 0; return; }
        if (_boltHeld[h] < 0) return;
        _boltHeld[h] += dt;
        double time = TimeFor(kind, t);
        Jobs[h] = new Job { Kind = kind, Act = "bolt", At = b.at, On = true, Biting = true, Part = _boltHeld[h] / time };
        if (_boltHeld[h] < time) return;
        Parts.Turn(b);
        _heard.Play(b.@out ? "clink" : "drop", b.at, 0.7);
        Pulse(h, 0.6f, 0.05f);
        // (The next bolt looked at goes on turning with the click still held: only this one is done with.)
        _boltHeld[h] = -1;
    }

    void At(int h, ItemState it, WorkSpots.Spot s, Vector3 from, bool xr, bool down, bool click, double tilt, TruckState t, double dt, string go, string hold)
    {
        var sy = t.systems;
        string id = it.id, how = $"{s.Name}: ";
        double[] n = { s.N };
        void Once(string control, double value, double[] args = null, string @ref = null)
        {
            _hint[h] = $"{how}{go}: {s.How}";
            if (!click) return;
            _say(control, value, @ref, args);
            Jobs[h] = new Job { Kind = it.kind, Act = "click", At = s.At, On = true, Biting = true };
            Pulse(h, 0.4f, 0.03f);
        }
        void While(string control, string say, string @ref = null, double[] args = null)
        {
            _hint[h] = $"{how}{say}";
            if (!down) return;
            _say(control, dt, @ref, args);
            Jobs[h] = new Job { Kind = it.kind, Act = control, At = s.At, On = true, Biting = true };
        }
        switch (s.Act)
        {
            case "plug": Once("plug", s.N, null, id); break;
            case "meter":
                _hint[h] = $"{how}{sy.volts:0.0} V";
                Jobs[h] = new Job { Kind = it.kind, Act = "meter", At = s.At, Part = sy.volts };
                break;
            case "locker":
                _hint[h] = $"{how}{(xr ? "let go" : go)}: {s.How}";
                if (click && !xr) LetGo(h, true);
                break;
            case "pour":
                _hint[h] = $"{how}{(xr ? "tip the can over it" : hold + ": pour")}";
                bool pours = xr ? tilt > TL.pourTilt && from.Y > s.At.Y - 0.05f && from.Y < s.At.Y + 0.4f : down;
                if (!pours || it.amount <= 0) break;
                Pouring = it.kind switch { "jerry" => TL.cans.pour.jerry, "water" => TL.cans.pour.water, _ => TL.cans.pour.engineOil };
                _say("pour", Pouring * dt, id, null);
                Jobs[h] = new Job { Kind = it.kind, Act = "pour", At = s.At, On = true, Biting = true };
                _hint[h] = $"{how}pouring {Pouring:0.0} L/s";
                break;
            case "bleed": Once("bleed", sy.bleedOpen ? 0 : 1); break;
            case "injector": Once("crack", s.How.StartsWith("crack") ? 1 : 0, n); break;
            case "sump": Once("sumpPlug", sy.sumpOpen ? 0 : 1); break;
            case "handbrake": Once("handbrakeAdjust", 1); break;
            case "tension": Once("trackSlack", t.slack?.on[s.N] == true ? 0 : 1, n); break;
            case "points": While("cleanPoints", $"{hold}: {s.How}"); break;
            case "stopOil": Once("stopOil", 1); break;
            case "selectorOil": Once("selectorOil", 1); break;
            case "wheelOil": Once("wheelOil", 1, n); break;
            case "ether": While("ether", $"{hold}: {s.How}", id); break;
            case "gauge": Once("gaugeOn", s.N, null, id); break;
            case "pan": Once("panPut", 1, null, id); break;
            case "filter": if (sy.filterOff) Once("oilFilter", 0, null, id); else Once("oilFilter", 1); break;
            case "link": Once("trackLink", 1, n, id); break;
            case "pump": While("inflate", $"{Bar(t, s.N)} · {hold}: {s.How}", null, n); break;
            case "valve":
                While("deflate", $"{Bar(t, s.N)} · {hold}: {s.How}", null, n);
                if (!Jobs[h].On) Jobs[h] = new Job { Kind = it.kind, Act = "meter", At = s.At };
                Jobs[h].Part = t.wheels[s.N].pressure;
                break;
            case "look": _hint[h] = $"{how}{s.How}"; break;
        }
    }
    static string Bar(TruckState t, int wheel) => $"{t.wheels[wheel].pressure * TyreBar(t):0.0} bar";
    static double TyreBar(TruckState t) => Data.SpecOf(t).dash?.tyreBar ?? 3.5;

    // ---- rust, holes, dents and paint ----

    PartHands.Met _met;
    bool _hasMet;

    void Metal(int h, ItemState it, Vector3 from, Vector3? dir, bool down, double dt, string hold)
    {
        string kind = it.kind;
        bool xr = dir == null;
        PartHands.Met m;
        bool any = xr ? Parts.Touch(from, kind is "primer" or "paint" ? 0.45f : 0.12f, out m, true, _ => true) : Parts.Look(from, dir.Value, (float)R.reach, out m);
        string plug = Power(kind) && it.plug == null ? "it wants the mains: plug it into a wall socket in the barn" : null;
        if (!any) { _hint[h] = plug ?? $"{(xr ? "at" : "look at")} her metal, or a part off her: {DOES[kind]}{Can(it)}"; return; }
        _met = m;
        _hasMet = true;
        string place = m.place;
        if (m.glass) { _hint[h] = plug ?? "That is glass"; return; }
        var p = place != null ? Loose.PlaceOf(m.part?.kind ?? _t.spec, place) : null;
        string name = m.part != null ? Loose.LabelOf(m.part) : place == Restore.SHELL || p == null ? "Her body and frame" : p.label ?? place;
        if (p != null && !Restore.Restorable(p)) { _hint[h] = $"{name}: machinery. The parts washer and a rebuild kit do that"; return; }
        if (place == null) { _hint[h] = plug ?? "Nothing there to work on"; return; }
        var w = m.part != null ? WorkTarget.Of(m.part) : WorkTarget.On(_t, place);
        string no = Restore.Refusal(_sim, w, it);
        if (no != null)
        {
            _hint[h] = no switch
            {
                "power" => plug, "empty" => "The tin is empty", "gone" => $"{name}: too far gone to save. Another one is what it wants",
                "big" => $"{name}: the holes are too big for filler. The welder", "straight" => $"{name}: no dents to beat out", _ => no,
            };
            return;
        }
        var sh = Restore.Shares(w);
        string state = sh.open > 0 ? $"{sh.open} spot{(sh.open == 1 ? "" : "s")} rusted through: grind the edges clean, then weld, then prime and paint" : sh.painted > 0.995 && Restore.MapOf(w) == null ? "sound" : $"bare {sh.bare * 100:0} % · primed {sh.primed * 100:0} % · painted {sh.painted * 100:0} %";
        _hint[h] = $"{name}: {state}\n{hold} and move over it: {DOES[kind]}{Can(it)}";
        if (!down) return;
        var own = new double[] { m.own.X, m.own.Y, m.own.Z };
        string surface = Restore.SurfaceAt(w, own);
        _say("restore", dt, $"{it.id}|{(m.part != null ? "part:" + m.part.id : $"{_t.id}/{place}")}", own);
        bool biting = _sim.worked > 0;
        Jobs[h] = new Job { Kind = kind, Act = "restore", At = m.at, N = m.n, On = true, Biting = biting, Surface = surface, From = xr ? from : _tipAt, Coat = PaintColour(null, w), Colour = kind == "paint" ? PaintColour(it, w) : new Color(0.45f, 0.42f, 0.4f) };
        if (kind == "hammer")
        {
            _strike[h] += dt;
            if (_strike[h] >= R.hammer.strike) { _strike[h] = 0; Struck[h] = true; Pulse(h, biting ? 0.9f : 0.4f, 0.03f); }
        }
        else if (biting) Pulse(h, kind is "grinder" ? 0.5f : 0.15f, 0.02f);
    }
    readonly double[] _strike = new double[2];
    /// <summary>Desktop: where the held tool's end was last drawn (a spray's mist comes from it).</summary>
    Vector3 _tipAt;

    static string Can(ItemState it) => it.kind == "paint" ? $"\nthe can is {R.colours[it.colour].name.ToLowerInvariant()} (R: another colour, or the colour card on the barn's wall)" : it.kind == "patchKit" ? $" ({it.amount:0} s of filler left)" : "";
    Color PaintColour(ItemState it, WorkTarget w)
    {
        if (it != null && R.colours[it.colour].colour is int c) return Place.Hex(c);
        var l = Data.Config.shop.liveries.TryGetValue(w.Kind, out var all) ? all.FirstOrDefault(q => q.colour != null) : null;
        return Place.Hex(l?.colour ?? 0x56603d);
    }
    void NextColour(string id, int by) { if (Item(id) is { kind: "paint" } can) _say("paintColour", ((can.colour + by) % R.colours.Count + R.colours.Count) % R.colours.Count, id, null); }

    /// <summary>The swatch of the barn's colour card a can is held to, or looked at; -1: none.</summary>
    int Swatch(Vector3 from, Vector3? dir)
    {
        if (_sim.workshop is not { } w || R.card is not { } C) return -1;
        var mid = V(w.World(C.x, C.y, w.depth / 2 - 0.13));
        var inv = new Transform3D(new Basis(Vector3.Up, (float)w.yaw + Mathf.Pi), mid).AffineInverse();
        var p = inv * from;
        if (dir is Vector3 v)
        {
            var d = inv.Basis * v;
            if (d.Z >= -1e-4f || p.Z <= 0) return -1;
            float t = -p.Z / d.Z;
            if (t > C.reach) return -1;
            p += d * t;
        }
        else if (Math.Abs(p.Z) > C.touch) return -1;
        double pitch = C.swatch + C.gap, width = C.columns * pitch + C.gap, height = Math.Ceiling(R.colours.Count / (double)C.columns) * (pitch + 0.035) + C.gap + 0.09;
        for (int k = 0; k < R.colours.Count; k++)
        {
            double x = -width / 2 + C.gap + k % C.columns * pitch + C.swatch / 2, y = height / 2 - 0.09 - k / C.columns * (pitch + 0.035) - C.swatch / 2;
            if (Math.Abs(p.X - x) < pitch / 2 && Math.Abs(p.Y - y) < pitch / 2) return k;
        }
        return -1;
    }

    /// <summary>A rebuild kit worked at a machine lying in the barn, or in a stand.</summary>
    void Kit(int h, ItemState it, Vector3 from, Vector3? dir, bool down, double dt, string hold)
    {
        var kit = R.kits[it.kind];
        var m = default(PartHands.Met);
        bool any = dir is Vector3 v ? Parts.Look(from, v, 2.6f, out m) : Parts.Touch(from, 0.5f, out m, false, o => o.where != "held");
        if (!any || m.part is not { } o) { _hint[h] = $"{kit.name}: for {(kit.family == "engine" ? "an" : "a")} {kit.family} off her, washed and set down in the barn"; return; }
        string name = Loose.LabelOf(o), no = _sim.workshop?.RebuildRefusal(_sim, it, o) ?? (_sim.workshop == null ? "workshop" : null);
        if (no != null)
        {
            _hint[h] = $"{name}: " + no switch { "wrong" => $"this kit is for {(kit.family == "engine" ? "an" : "a")} {kit.family}", "down" => "set it down first", "workshop" => "bring it into the barn first", "dirty" => "wash it first, in the parts washer by the bench", _ => no };
            return;
        }
        _hint[h] = $"{name}: {hold}: fit {kit.name} ({it.amount / kit.time * 100:0} %)";
        if (!down) return;
        _say("rebuild", dt, o.id, null);
        Jobs[h] = new Job { Kind = it.kind, Act = "rebuild", At = m.at, N = m.n, On = true, Biting = true };
    }

    // ---- the jack ----

    /// <summary>Where a jack stands for a wheel (the web's jackPose): inboard of it, clear of its tyre, its handle out to her side; how high its head is; where its handle is gripped.</summary>
    (Transform3D at, float up, Vector3 grip)? JackPose(TruckState t, int wheel)
    {
        if (_design(t.id) is not Transform3D D || Loose.PlaceOf(t.spec, "wheel" + wheel) is not { } me) return null;
        var T = Data.SpecOf(t);
        float Rw = (float)T.wheel.radius, half = (float)T.wheel.width / 2, side = MathF.Sign((float)me.grip[0]), near = float.PositiveInfinity;
        foreach (var o in Data.Pack(t.spec).places)
        {
            if (o.wheel == null || MathF.Sign((float)o.grip[0]) != side) continue;
            float dz = (float)(o.grip[2] - me.grip[2]);
            if (Math.Abs(dz) > 0.05f && Math.Abs(dz) < Math.Abs(near)) near = dz;
        }
        float along = !float.IsFinite(near) ? 1 : Math.Abs(near) - 2 * Rw > 0.7f ? Math.Sign(near) : -Math.Sign(near);
        var hub = WorkSpots.Hub(t, wheel);
        float x = (float)T.axles.front.halfTrack * side, z = hub.Z + along * (Rw + 0.16f);
        var foot = D * new Vector3(x - side * (half + 0.12f), hub.Y - 0.06f, z);
        var away = D * new Vector3(x + side * (half + 1), hub.Y - 0.06f, z);
        float g = _ground(foot.X, foot.Z);
        var turn = new Basis(Vector3.Up, MathF.Atan2(-(away.Z - foot.Z), away.X - foot.X));
        var pos = new Vector3(foot.X, g, foot.Z);
        return (new Transform3D(turn, pos), Math.Max(0, foot.Y - g - 0.22f), pos + turn * new Vector3(0.88f, 0.24f, 0));
    }

    /// <summary>The wheel a carried jack would be set at.</summary>
    int _jackWheel = -1;
    void SetJack(int h, ItemState it, Vector3 from, Vector3? dir, bool click, TruckState t, string go)
    {
        _jackWheel = -1;
        if (Data.SpecOf(t).track != null) { _hint[h] = "She stands on tracks: no jack for her"; return; }
        if (_design(t.id) is not Transform3D D) return;
        double best = double.MaxValue;
        for (int i = 0; i < t.wheels.Count; i++)
        {
            var hub = D * WorkSpots.Hub(t, i);
            float far = hub.DistanceTo(from);
            double d = dir is Vector3 v ? (hub - from).AngleTo(v) : far;
            if (far > (dir != null ? 3.2f : 1.1f) || (dir != null && d > 0.3) || t.jacks?.ContainsKey(i) == true) continue;
            if (d < best) { best = d; _jackWheel = i; }
        }
        _hint[h] = _jackWheel < 0 ? "by a wheel: it stands under the axle there" : $"{go}: stand it under the axle here";
        if (_jackWheel >= 0 && click) { _say("jackOn", _jackWheel, it.id, null); Pulse(h, 0.6f, 0.05f); }
    }

    /// <summary>
    /// Which way a jack is worked now. A wheel on: up until it hangs clear; then, its nuts tight, down again. A wheel off: she
    /// is let down on the drum to have the jack for another corner; from there, up again; else as it last went.
    /// </summary>
    bool JackUp(TruckState t, int w, double up)
    {
        var p = Loose.PlaceOf(t.spec, "wheel" + w);
        bool gone = Loose.IsGone(t, p.id), loose = gone || Sim.Parts.BoltsOut(t, p.id) != 0;
        if (!loose)
        {
            // (Or at the top of its lift with the wheel still touching: a long, soft spring with its damper off.)
            if (Loose.WheelFree(t, p) || up >= Data.SpecOf(t).running.jack.most - 0.005) _lowering.Add((t.id, w));
            return !_lowering.Contains((t.id, w));
        }
        _lowering.Remove((t.id, w));
        if (!gone) { _drum.Remove((t.id, w)); return true; }
        if (up <= 0) _drum[(t.id, w)] = true;
        else if (up >= Data.SpecOf(t).running.jack.most - 0.005 || !_drum.ContainsKey((t.id, w))) _drum[(t.id, w)] = false;
        return _drum[(t.id, w)];
    }
    /// <summary>Corners being let down on their wheels; and those with the wheel off, whether last raised.</summary>
    readonly HashSet<(string, int)> _lowering = new();
    readonly Dictionary<(string, int), bool> _drum = new();

    // ---- things fitted on her, taken off again by an empty hand ----

    /// <summary>Where a thing fitted on a truck is (its grip, world), or null.</summary>
    Transform3D? FittedAt(ItemState it)
    {
        if (it.place != "fitted" || !_sim.trucks.TryGetValue(it.on ?? _t?.id ?? "", out var t) || _design(t.id) is not Transform3D D) return null;
        var W = Data.Pack(t.spec).works;
        switch (it.kind)
        {
            case "booster":
            {
                var L = W.locker;
                var at = D * new Vector3((float)L.x1 + 0.32f, 0.3f, (float)(L.z0 + L.z1) / 2);
                return new Transform3D(new Basis(Vector3.Up, D.Basis.GetEuler().Y), new Vector3(at.X, _ground(at.X, at.Z) - ToolModels.Bottom("booster"), at.Z));
            }
            case "gauge": case "tester":
            {
                if (it.cyl is not int c || c >= W.engine.injectors.Count) return null;
                // (Stood up in the hole, its face toward her left side.)
                var b = D.Basis * new Basis(Vector3.Up, Mathf.Pi / 2) * new Basis(Vector3.Right, -Mathf.Pi / 2);
                return new Transform3D(b, D * V(W.engine.injectors[c]) - b * ToolModels.Tip(it.kind));
            }
            case "drainPan":
            {
                if (OilChange.Places(t.spec) is not { } o) return null;
                var at = D * new Vector3((float)o.plug[0], 0.3f, (float)o.plug[2]);
                return new Transform3D(new Basis(Vector3.Up, D.Basis.GetEuler().Y), new Vector3(at.X, _ground(at.X, at.Z) - ToolModels.Bottom("drainPan") + 0.005f, at.Z));
            }
            case "jack": return it.wheel is int w ? JackPose(t, w)?.at : null;
        }
        return null;
    }
    Vector3? FittedGrip(ItemState it) => it.kind == "jack" ? it.wheel is int w && _sim.trucks.TryGetValue(it.on ?? "", out var t) ? JackPose(t, w)?.grip : null : FittedAt(it)?.Origin;

    /// <summary>(The checks:) where a jack's handle is, and what an empty hand's look would be on from an eye.</summary>
    public Vector3? JackGrip(ItemState it) => FittedGrip(it);
    public string WouldFit(Vector3 eye, Vector3 dir) { AimFitted(eye, dir); return _fitAimed; }

    string _fitAimed;
    bool _jackHeld, _jackUp;
    double _pressed = -1;
    /// <summary>Desktop: an empty hand's look is on a thing fitted on her (the click is then its).</summary>
    public bool DeskOnFitted => _fitAimed != null;

    void AimFitted(Vector3 eye, Vector3 dir)
    {
        _fitAimed = null;
        double best = 0.16;
        foreach (var it in _sim.items.Values)
        {
            if (it.place != "fitted" || it.kind == "batteries" || FittedAt(it) is not Transform3D at) continue;
            foreach (var p in new[] { at.Origin, FittedGrip(it) ?? at.Origin })
            {
                var to = p + (it.kind == "jack" ? Vector3.Up * 0.1f : Vector3.Zero) - eye;
                double a = to.AngleTo(dir);
                if (to.Length() < 2.8f && a < best) { best = a; _fitAimed = it.id; }
            }
        }
    }

    void WorkFitted(bool click, bool down, double dt)
    {
        var it = Item(_fitAimed);
        string go = Pad.I?.InUse == true ? "A" : "click";
        if (it == null) { _jackHeld = false; return; }
        if (it.kind != "jack") { _hint[1] = $"{NameOf(it.kind)}{Reading(it)} · {go}: take it"; if (click) Take(it.id, 1); return; }
        if (!_sim.trucks.TryGetValue(it.on, out var t) || it.wheel is not int w) return;
        double up = t.jacks != null && t.jacks.TryGetValue(w, out var u) ? u : 0;
        if (!down) _jackHeld = false;
        if (!_jackHeld) _jackUp = JackUp(t, w, up);
        bool gone = Loose.IsGone(t, "wheel" + w), done = up <= 0 && (_lowering.Contains((t.id, w)) || gone && !_jackHeld);
        _hint[1] = done ? $"bottle jack · {go}: take it away{(gone ? $" · hold the {go}: pump her up" : "")}" : $"bottle jack · hold the {go}: {(_jackUp ? "pump her up" : "let her down")}{(Shop1(t, w))}";
        // (With the wheel off, let down: a short click takes it, a held one works it.)
        if (gone && done)
        {
            if (click) _pressed = 0;
            if (_pressed >= 0)
            {
                _pressed += dt;
                if (!down) { _pressed = -1; Take(it.id, 1); }
                else if (_pressed > 0.35) { _pressed = -1; _jackHeld = _jackUp = true; }
            }
            if (!_jackHeld) return;
        }
        else if (done) { if (click) { _lowering.Remove((t.id, w)); Take(it.id, 1); } return; }
        else if (click) _jackHeld = true;
        if (!_jackHeld || !down) return;
        _say("jack", _jackUp ? dt : -dt, null, new double[] { w });
        Jobs[1] = new Job { Kind = "jack", Act = _jackUp ? "jackUp" : "jackDown", At = FittedAt(it)?.Origin ?? default, On = true, Biting = true };
    }
    string Shop1(TruckState t, int w) => Loose.IsGone(t, "wheel" + w) ? " (wheel off)" : Loose.WheelFree(t, Loose.PlaceOf(t.spec, "wheel" + w)) ? " (wheel clear of the ground)" : "";

    /// <summary>The place on her a look with the held tool would work (the checks), or null.</summary>
    public WorkSpots.Spot? WouldWork(Vector3 eye, Vector3 dir)
    {
        if (Item(_held[1]) is not { } it) return null;
        WorkSpots.Of(it.kind, _t, _design(_t.id) ?? Transform3D.Identity, _sim.workshop, it.plug != null, _spots);
        var s = Pick(eye, dir, out double off);
        if (s == null || !Bolts(it.kind) || Parts == null) return s;
        return Parts.BoltFor(it.kind, eye, dir) is { } b && Mathf.RadToDeg((b.at - eye).AngleTo(dir)) <= off ? null : s;
    }

    /// <summary>What a thing with a dial reads.</summary>
    string Reading(ItemState it)
    {
        if (it.kind is not ("gauge" or "tester") || it.place != "fitted" || !_sim.trucks.TryGetValue(it.on ?? "", out var t) || it.cyl is not int c) return "";
        if (it.kind == "gauge") return $" on cylinder {c + 1}: {it.peak:0} bar at its highest";
        return $" on lead {c + 1}: {(t.engine.cranking || t.engine.running ? Ignition.SparkAtLead(t, t.systems.volts) is var v && v > 0.6 ? "a fat blue spark" : v > 0.15 ? "a weak flicker" : "nothing" : "waiting for her to turn")}";
    }

    // ---- VR ----

    /// <summary>
    /// VR, each frame on foot: the grips take and let go, the triggers work what is held. `menu`: the panel's button went
    /// down. Returns, per hand, whether the toolkit has it.
    /// </summary>
    public bool[] UpdateXR(CabHands.Frame[] frames, Basis[] hands, TruckState t, double dt, Camera3D eye = null, bool menu = false)
    {
        _t = t;
        Settle(dt);
        _hasMet = false;
        _jackWheel = -1;
        var mine = new bool[2];
        if (menu && eye != null) Panel.Toggle(eye);
        for (int h = 0; h < 2; h++)
        {
            var f = frames[h];
            bool pressed = f.GripDown && !_gripWas[h], let = !f.GripDown && _gripWas[h], trig = f.TriggerDown && !_trigWas[h];
            _gripWas[h] = f.GripDown;
            _trigWas[h] = f.TriggerDown;
            if (!f.Tracked) { _pumping[h] = null; continue; }
            if (Panel.Shown && _held[h] == null)
            {
                // The panel pointed at, or touched: the grip or the trigger takes the thing into that hand, held while the grip is.
                string on = Panel.Point(h, f.RayOrigin, f.RayDir);
                if (on != null) { mine[h] = true; if (pressed || trig) { FromPanel(on, h); _stay[h] = !f.GripDown; } continue; }
            }
            if (Board != null && !f.GripDown && Board.Point(f.RayOrigin, f.RayDir, trig)) { mine[h] = true; continue; }
            if (_held[h] == null)
            {
                if (_pumping[h] != null) { mine[h] = PumpJack(h, f); continue; }
                if (eye != null && pressed && Shoulder(eye).DistanceTo(f.Grip) < 0.2f) { Panel.Toggle(eye); mine[h] = true; continue; }
                if (pressed && Nearest(f.Grip) is { } near)
                {
                    mine[h] = true;
                    if (near.kind == "jack" && near.place == "fitted") { _pumping[h] = near.id; _pumpAt[h] = _pumpFrom[h] = f.Grip; }
                    else { Take(near.id, h); _stay[h] = false; }
                }
                // (A trigger by the can in the other hand: another colour.)
                if (trig && _held[1 - h] != null && KindOf(_held[1 - h]) == "paint" && frames[1 - h].Grip.DistanceTo(f.Grip) < R.card.ring + 0.08) { NextColour(_held[1 - h], 1); mine[h] = true; }
                continue;
            }
            mine[h] = true;
            // (Taken off the panel by the trigger it stays in the hand till the grip has been closed on it, or closed again.)
            if (f.GripDown) _stay[h] = false;
            var it = Item(_held[h]);
            if (it == null) { if (let) _held[h] = null; continue; }
            var hold = new Transform3D(hands[h].Orthonormalized(), f.Grip);
            var tip = hold * ToolModels.Tip(it.kind);
            if (it.kind == "paint" && Swatch(tip, null) is >= 0 and var sw && sw != it.colour) { _say("paintColour", sw, it.id, null); Pulse(h, 0.4f, 0.03f); }
            if (let && !_stay[h])
            {
                bool fit = false;
                if (it.kind is "booster" or "batteries")
                {
                    WorkSpots.Of(it.kind, t, _design(t.id) ?? Transform3D.Identity, null, false, _spots);
                    fit = Pick(f.Grip, null, out _) is { Shut: null };
                }
                LetGo(h, fit);
                continue;
            }
            double tilt = Mathf.RadToDeg(hold.Basis.Y.AngleTo(Vector3.Up));
            Use(h, it.kind is "booster" or "batteries" or "jack" or "drainPan" ? f.Grip : tip, null, f.TriggerDown, trig, tilt, t, dt);
        }
        return mine;
    }
    readonly bool[] _stay = new bool[2];
    readonly string[] _pumping = new string[2];
    readonly Vector3[] _pumpAt = new Vector3[2], _pumpFrom = new Vector3[2];

    /// <summary>Behind the right shoulder, where a grip brings the panel.</summary>
    public static Vector3 Shoulder(Camera3D eye)
    {
        var e = eye.GlobalTransform;
        var fw = -e.Basis.Z;
        fw.Y = 0;
        fw = fw.LengthSquared() > 1e-6f ? fw.Normalized() : Vector3.Forward;
        return e.Origin - fw * 0.12f + fw.Cross(Vector3.Up) * 0.24f + Vector3.Down * 0.14f;
    }

    /// <summary>A hand on the jack's handle: its down strokes pump her up; the trigger lets her down; drawn out sideways with nothing on it, the jack comes away in the hand.</summary>
    bool PumpJack(int h, CabHands.Frame f)
    {
        var it = Item(_pumping[h]);
        if (!f.GripDown || it == null || it.place != "fitted" || !_sim.trucks.TryGetValue(it.on ?? "", out var t) || it.wheel is not int w) { _pumping[h] = null; return f.GripDown; }
        var J = Data.SpecOf(t).running.jack;
        double up = t.jacks != null && t.jacks.TryGetValue(w, out var u) ? u : 0;
        float dy = _pumpAt[h].Y - f.Grip.Y;
        _pumpAt[h] = f.Grip;
        _hint[h] = f.TriggerDown ? "bottle jack: letting her down" : $"bottle jack: work the handle up and down{Shop1(t, w)} · trigger: let her down{(up <= 0 ? " · draw it out: take it" : "")}";
        if (f.TriggerDown) { _say("jack", -1 / 72.0, null, new double[] { w }); Jobs[h] = new Job { Kind = "jack", Act = "jackDown", At = f.Grip, On = true, Biting = true }; }
        else if (dy > 0) { _say("jack", dy * J.perMetre / J.lift, null, new double[] { w }); Pulse(h, 0.25f, 0.015f); Jobs[h] = new Job { Kind = "jack", Act = "jackUp", At = f.Grip, On = true, Biting = true }; }
        var off = f.Grip - _pumpFrom[h];
        if (up <= 0 && new Vector2(off.X, off.Z).Length() > J.pullOut) { _pumping[h] = null; Take(it.id, h); }
        return true;
    }

    /// <summary>VR: what a grip here takes: a thing standing at home, or one fitted on her.</summary>
    ItemState Nearest(Vector3 grip)
    {
        ItemState best = null;
        float bd = (float)TL.reach;
        foreach (var it in _sim.items.Values)
        {
            Vector3? at = it.place == "fitted" ? it.kind == "batteries" ? null : FittedGrip(it) : it.place == "home" && it.id == it.kind && _home.TryGetValue(it.kind, out var home) ? home.Origin : null;
            if (at is not Vector3 p) continue;
            float d = p.DistanceTo(grip);
            if (it.place == "fitted" && it.kind == "jack") d -= 0.12f;
            if (d < bd) { bd = d; best = it; }
        }
        return best;
    }

    // ---- desktop ----

    /// <summary>Desktop: Tab, the number keys, Q, 1, and R for the paint can. True if it was one of them.</summary>
    public bool DeskKey(InputEvent e, Camera3D eye = null)
    {
        if (eye != null && Keys.Hit(e, "toolPanel")) { Panel.Toggle(eye); return true; }
        if (Panel.Shown && Keys.Hit(e, "putDown")) { Panel.Close(); return true; }
        if (KindOf(_held[1]) == "paint" && Keys.Hit(e, "turnPart")) { NextColour(_held[1], e is InputEventKey { ShiftPressed: true } ? -1 : 1); return true; }
        if (Keys.Hit(e, "putDown") && _held[1] != null) { LetGo(1, false); return true; }
        if (Keys.Hit(e, "emptyHands")) { if (_held[1] != null) LetGo(1, false); return true; }
        int i = Keys.ToolSlot(e);
        if (i < 0 || i >= HOTBAR.Length) return false;
        TakeKind(HOTBAR[i]);
        return true;
    }

    /// <summary>Desktop: put back what the hand holds (a controller's B). True if it held something.</summary>
    public bool PutBack()
    {
        if (Panel.Shown) { Panel.Close(); return true; }
        if (_held[1] == null) return false;
        LetGo(1, false);
        return true;
    }

    void TakeKind(string kind)
    {
        if (KindOf(_held[1]) == kind) LetGo(1, false);
        else if (Free(kind) is { } it) { if (_held[1] != null) LetGo(1, false); Take(it.id, 1); }
    }
    ItemState Free(string kind) => _sim.items.TryGetValue(kind, out var it) && !(it.place == "fitted" && (kind == "batteries" || Up(it))) ? it : null;

    static readonly string[] ROUND = HOTBAR.Concat(TOOLS).Concat(BENCH).Distinct().ToArray();
    /// <summary>Desktop: the mouse wheel or a controller's RB / LB: the next or last thing, with empty hands between the last and the first.</summary>
    public void Step(int dir)
    {
        var free = ROUND.Where(k => KindOf(_held[1]) == k || Free(k) is { place: "home" }).ToList();
        int at = _held[1] == null ? -1 : free.IndexOf(KindOf(_held[1])), n = free.Count + 1;
        int next = ((at + 1 + dir) % n + n) % n - 1;
        if (_held[1] != null) LetGo(1, false);
        if (next >= 0) Take(free[next], 1);
    }

    bool _boardClick;

    /// <summary>Desktop: the left button. True if the toolkit took it (a thing in hand, the panel, or a thing fitted on her looked at).</summary>
    public bool DeskButton(bool down)
    {
        if (Panel.Shown && down) { if (Panel.Hover is string on) FromPanel(on, 1); else Panel.Close(); return true; }
        if (_boardAimed) { if (down) _boardClick = true; return true; }
        if (_held[1] == null && _fitAimed == null) { _deskDown = false; return false; }
        if (down && !_deskDown) _deskClick = true;
        _deskDown = down;
        return true;
    }

    /// <summary>Desktop, each frame on foot: the held thing used where you look. `free`: nothing else is in hand.</summary>
    public void UpdateDesk(Vector3 eye, Basis look, TruckState t, double dt, bool free = true)
    {
        _t = t;
        Settle(dt);
        _hasMet = false;
        _jackWheel = -1;
        bool click = _deskClick;
        _deskClick = false;
        var dir = -look.Z;
        if (Panel.Shown) { Panel.Point(1, eye, dir); _fitAimed = null; _boardAimed = false; return; }
        _boardAimed = Board != null && Board.Point(eye, dir, _boardClick);
        _boardClick = false;
        if (_boardAimed) { _fitAimed = null; return; }
        if (_held[1] == null)
        {
            if (free) { if (!_jackHeld) AimFitted(eye, dir); } else _fitAimed = null;
            WorkFitted(click, _deskDown, dt);
            return;
        }
        _fitAimed = null;
        if (Item(_held[1]) is { kind: "paint" } can && Swatch(eye, dir) is >= 0 and var sw)
        {
            _hint[1] = $"the colour card: {R.colours[sw].name.ToLowerInvariant()} · {(Pad.I?.InUse == true ? "A" : "click")}: tint the can";
            if (click) _say("paintColour", sw, can.id, null);
            return;
        }
        Use(1, eye, dir, _deskDown, click, 0, t, dt);
    }

    // ---- drawing ----

    float _reach;
    Vector3 _reachAt;
    readonly HashSet<string> _seen = new();
    double _clock, _dentsNext;
    MeshInstance3D _ghost;
    int _wires;

    ToolModel ModelOf(ItemState it)
    {
        if (_models.TryGetValue(it.id, out var m)) return m;
        if (!ToolModels.Has(it.kind)) return null;
        m = ToolModels.Make(it.kind);
        _parent.AddChild(m.Root);
        return _models[it.id] = m;
    }

    /// <summary>Each frame: every thing where it is (home, a hand, on her), its moving pieces, the rings, leads and marks.</summary>
    public void Draw(TruckState t, Camera3D eye, bool xr, Basis[] hands, Vector3[] grips, double dt)
    {
        _t = t;
        _clock += dt;
        _seen.Clear();
        _wires = 0;
        foreach (var it in _sim.items.Values)
        {
            int hand = _held[0] == it.id ? 0 : _held[1] == it.id ? 1 : -1;
            Transform3D? at = hand >= 0 ? xr ? new Transform3D(hands[hand].Orthonormalized(), grips[hand]) : OnDesk(it, eye, dt)
                : it.place == "fitted" ? FittedAt(it)
                : it.place == "home" && it.id == it.kind && _home.TryGetValue(it.kind, out var home) ? home : null;
            if (at is not Transform3D pose) continue;
            if (ModelOf(it) is not { } m) continue;
            _seen.Add(it.id);
            m.Root.Visible = true;
            m.Root.GlobalTransform = pose;
            if (hand == 1) _tipAt = pose * ToolModels.Tip(it.kind);
            m.OnTop(hand >= 0 && !xr);
            Pieces(m, it, hand >= 0 ? Jobs[hand] : default, dt);
            if (hand >= 0 || it.place == "fitted") Leads(m, it, hand, t);
        }
        foreach (var (id, m) in _models)
        {
            if (_seen.Contains(id)) continue;
            m.Root.Visible = false;
            if (!_sim.items.ContainsKey(id)) { m.Root.QueueFree(); _models.Remove(id); break; }
        }
        _cable.Multimesh.VisibleInstanceCount = _wires;
        _fx.Update(Jobs, Struck, dt);
        // (The parts washer's brush: heard as a wire brush, softer.)
        if (Parts?.Washing is Vector3 wash && !Jobs[0].On) Jobs[0] = new Job { Kind = "brush", Act = "wash", At = wash, On = true };
        _heard.Update(Jobs, Struck, dt);
        Ghost(t);
        Rings(eye);
        Dents(dt);
        Panel.Draw(eye, xr, _sim, _held);
        if (Board == null && _sim.workshop != null) Board = new ShopBoard(_parent, _sim, (control, v, r) => _say(control, v, r, null));
        Board?.Draw(eye.GlobalPosition);
    }

    /// <summary>Desktop: low and to the right before the eyes; worked, it reaches out to what it is on.</summary>
    Transform3D OnDesk(ItemState it, Camera3D eye, double dt)
    {
        var E = eye.GlobalTransform;
        float low = Math.Min(-0.2f, -0.12f + ToolModels.Bottom(it.kind) * 0.3f);
        var rest = new Transform3D(E.Basis * new Basis(Vector3.Up, 0.12f), E * new Vector3(0.24f, low, -0.5f));
        var j = Jobs[1];
        bool at = j.Kind == it.kind && j.At != default && j.Act != "meter";
        _reach = Mathf.MoveToward(_reach, at ? 1 : 0, (float)dt * 5);
        if (at) _reachAt = _reachAt == default || _reach < 0.3f ? j.At : _reachAt.Lerp(j.At, 1 - MathF.Exp(-(float)dt * 18));
        if (_reach <= 0) return rest;
        var B = E.Basis;
        float swing = (float)(_clock * 8);
        if (j.Act == "pour") B *= new Basis(Vector3.Right, -1.1f);
        else if (j.Act == "bolt" && it.kind == "spanner") B *= new Basis(Vector3.Back, 0.35f * MathF.Sin((float)j.Part * Mathf.Tau * 2));
        else if (j.Act == "bolt" && it.kind == "screwdriver") B *= new Basis(Vector3.Back, (float)j.Part * 6);
        else if (it.kind == "brush") B *= new Basis(Vector3.Right, -0.9f);
        else if (it.kind == "grinder") B *= new Basis(Vector3.Right, -0.7f);
        float back = it.kind is "primer" or "paint" ? 0.2f : 0.01f;
        var goal = _reachAt - B * ToolModels.Tip(it.kind) + E.Basis.Z * back;
        if (it.kind is "primer" or "paint") goal += E.Basis * new Vector3(0.05f, -0.05f, 0);
        if (it.kind == "brush" && j.On) goal += E.Basis.X * 0.05f * MathF.Sin(swing * 2);
        if (it.kind is "hammer" && j.On) goal += E.Basis.Z * 0.1f * (float)(_strike[1] / R.hammer.strike);
        float k = _reach * _reach * (3 - 2 * _reach);
        return new Transform3D(rest.Basis.Orthonormalized().Slerp(B.Orthonormalized(), k), rest.Origin.Lerp(goal, k));
    }

    double _spin;
    void Pieces(ToolModel m, ItemState it, Job j, double dt)
    {
        _sim.trucks.TryGetValue(it.on ?? "", out var on);
        switch (it.kind)
        {
            case "grinder": if (j.On) { _spin += dt * 40; m.Turn("disc", Vector3.Up, _spin); } break;
            case "impact": if (j.On) { _spin += dt * 25; m.Turn("socket", Vector3.Back, _spin); } break;
            case "hammer": m.Turn("swing", Vector3.Right, j.On ? 0.9 * (_strike[_held[0] == it.id ? 0 : 1] / R.hammer.strike) : 0); break;
            case "brush": m.Move("stroke", new Transform3D(Basis.Identity, new Vector3(0, 0, j.On ? 0.02f * MathF.Sin((float)_clock * 18) : 0))); break;
            case "pump": m.Turn("treadle", Vector3.Right, j.On ? 0.25 * (0.5 + 0.5 * Math.Sin(_clock * 8)) : 0); break;
            case "oilcan": m.Move("thumb", new Transform3D(Basis.Identity, new Vector3(0, j.On ? -0.012f : 0, 0))); break;
            case "multimeter": m.Turn("needle", Vector3.Up, 0.7 - 1.4 * Math.Clamp(j.Act == "meter" ? j.Part : 0, 0, 30) / 30 - 0.7); if (m["probes"] is { } pr) pr.Visible = j.Act != "meter"; break;
            case "tyreGauge": m.Turn("needle", Vector3.Up, -4.4 * (j.Kind != null ? j.Part : 0)); break;
            case "gauge": m.Turn("needle", Vector3.Up, -4.4 * Math.Clamp(it.peak / 40, 0, 1)); break;
            case "tester": if (m["bulb"] is { } bulb) { bool lit = on != null && it.cyl is int && (on.engine.cranking || on.engine.running) && Ignition.SparkAtLead(on, on.systems.volts) > 0.15 && (_clock * 9) % 1 < 0.35; bulb.MaterialOverride = lit ? _lit : ToolModels.Plain; } break;
            case "drainPan": if (m["oil"] is { } oil) { oil.Visible = it.amount > 0.05; m.Move("oil", new Transform3D(Basis.Identity, new Vector3(0, (float)(0.06 * Math.Min(1, it.amount / Data.Config.oilChange.pan.litres)), 0))); } break;
            case "paint":
                if (m["tint"] is { } tint)
                {
                    tint.MaterialOverride = ToolModels.Tint;
                    ToolModels.Tint.AlbedoColor = Place.Hex(R.colours[it.colour].colour ?? 0x56603d);
                }
                break;
            case "jack":
            {
                float up = 0;
                if (on != null && it.wheel is int w && JackPose(on, w) is { } p) up = p.up;
                m.Move("ram", new Transform3D(Basis.Identity.Scaled(new Vector3(1, 1 + up / 0.2f, 1)), new Vector3(0, up, 0)));
                m.Move("saddle", new Transform3D(Basis.Identity, new Vector3(0, up, 0)));
                break;
            }
        }
    }
    readonly StandardMaterial3D _lit = new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.7f, 0.85f, 1) };

    /// <summary>A lead hung between two points, in short straight lengths.</summary>
    void Hang(Vector3 a, Vector3 b, float slack, float r, Color c)
    {
        const int N = 14;
        float len = a.DistanceTo(b), sag = MathF.Sqrt(Math.Max(0, slack * slack - len * len)) * 0.5f;
        Vector3 At(int i)
        {
            float s = i / (float)N;
            var p = a.Lerp(b, s) + Vector3.Down * (4 * s * (1 - s) * sag);
            p.Y = Math.Max(p.Y, Math.Min(Math.Min(a.Y, b.Y), _ground(p.X, p.Z) + 0.01f));
            return p;
        }
        var mm = _cable.Multimesh;
        var was = At(0);
        for (int i = 1; i <= N && _wires < mm.InstanceCount; i++)
        {
            var to = At(i);
            var d = to - was;
            float l = Math.Max(1e-4f, d.Length());
            var y = d / l;
            var x = (Math.Abs(y.Y) > 0.9f ? Vector3.Right : Vector3.Up).Cross(y).Normalized();
            mm.SetInstanceTransform(_wires, new Transform3D(new Basis(x * r, y * l, x.Cross(y) * r), (was + to) / 2));
            mm.SetInstanceColor(_wires++, c);
            was = to;
        }
    }
    static readonly Color RED = new(0.55f, 0.06f, 0.05f), BLACK = new(0.04f, 0.04f, 0.04f), ORANGE = new(0.75f, 0.3f, 0.05f);

    void Leads(ToolModel m, ItemState it, int hand, TruckState t)
    {
        var at = m.Root.GlobalTransform;
        if (it.plug != null && _sim.workshop?.LeadFrom(it) is { } s) { var from = V(s); Hang(from, at.Origin + at.Basis.Z * 0.08f, Math.Max(3, from.DistanceTo(at.Origin) * 1.25f), 0.006f, ORANGE); }
        if (hand >= 0 && Jobs[hand] is { Act: "pour" } j) { var tip = at * ToolModels.Tip(it.kind); Hang(tip, j.At, 0, 0.008f, it.kind == "water" ? new Color(0.6f, 0.75f, 0.8f) : it.kind == "jerry" ? new Color(0.72f, 0.52f, 0.16f) : new Color(0.55f, 0.36f, 0.08f)); }
        var truck = it.place == "fitted" && _sim.trucks.TryGetValue(it.on ?? "", out var on) ? on : t;
        bool clamps = it.kind == "booster" && it.place == "fitted" || it.kind == "multimeter" && hand >= 0 && Jobs[hand].Act == "meter";
        if (!clamps || Data.Pack(truck.spec).works.locker is not { } L || _design(truck.id) is not Transform3D D) return;
        float mx = (float)(L.x0 + L.x1) / 2, y = (float)L.y1 - 0.02f, wide = (float)(L.z1 - L.z0) * 0.26f;
        var a = at.Origin + at.Basis * new Vector3(-0.03f, 0, -0.04f);
        var b = at.Origin + at.Basis * new Vector3(0.03f, 0, -0.04f);
        var (p, q) = (D * new Vector3(mx, y, (float)L.z0 + wide - 0.07f), D * new Vector3(mx, y, (float)L.z1 - wide + 0.07f));
        float r = it.kind == "booster" ? 0.007f : 0.003f;
        Hang(a, p, a.DistanceTo(p) * 1.25f, r, RED);
        Hang(b, q, b.DistanceTo(q) * 1.25f, r, BLACK);
    }

    /// <summary>The pale jack where the one in hand would stand.</summary>
    void Ghost(TruckState t)
    {
        bool on = _jackWheel >= 0 && JackPose(t, _jackWheel) != null;
        if (on && _ghost == null)
        {
            _ghost = (MeshInstance3D)ToolModels.Make("jack").Root.GetChild(0).Duplicate();
            _ghost.MaterialOverride = _pale;
            _ghost.TopLevel = true;
            _parent.AddChild(_ghost);
        }
        if (_ghost == null) return;
        _ghost.Visible = on;
        if (on) _ghost.GlobalTransform = JackPose(t, _jackWheel).Value.at;
    }

    void Rings(Camera3D eye)
    {
        var mm = _rings.Multimesh;
        var S = TL.spots;
        int n = 0;
        var e = eye.GlobalPosition;
        float beat = 1 + (float)S.pulse * MathF.Sin((float)(_clock * Math.Tau / S.beat));
        string id = _held[1] ?? _held[0];
        if (id == null) _spots.Clear();
        WorkSpots.Spot? on = _spot[1] ?? _spot[0];
        foreach (var s in _spots)
        {
            float d = e.DistanceTo(s.At);
            if (d > S.near && s.Act != "plug" || d > 14 || n >= mm.InstanceCount) continue;
            var face = (e - s.At).Normalized();
            var side = Math.Abs(face.Dot(Vector3.Up)) > 0.95f ? Vector3.Right : Vector3.Up;
            var x = side.Cross(face).Normalized();
            bool aimed = on is { } a && a.Act == s.Act && a.N == s.N;
            float r = (float)S.ring * (s.Wide ? 1.6f : s.Act is "injector" or "gauge" ? 0.6f : 1) * Math.Clamp(d / 1.5f, 0.5f, 3) * (aimed ? 1.15f : beat);
            mm.SetInstanceTransform(n, new Transform3D(new Basis(x * r, face * r, x.Cross(face) * r), s.At));
            mm.SetInstanceColor(n++, new Color(Place.Hex(S.colour), s.Shut != null ? (float)S.faint : aimed ? 1 : 0.8f));
        }
        mm.VisibleInstanceCount = n;
        _tag.Visible = on != null;
        if (on is { } o)
        {
            _tag.Text = o.Shut != null ? $"{o.Name}\n{o.Shut}" : o.Name;
            float d = Math.Max(0.4f, e.DistanceTo(o.At));
            _tag.PixelSize = 0.0006f * d;
            _tag.GlobalPosition = o.At + Vector3.Up * (0.07f * d + 0.03f);
        }
    }

    readonly List<(double[] at, double[] n, double left)> _marks = new();
    /// <summary>With the hammer in hand: where the dents of what it is at stand, red the deepest.</summary>
    void Dents(double dt)
    {
        var mm = _dents.Multimesh;
        if (!_hasMet || KindOf(_held[1] ?? _held[0]) != "hammer" && KindOf(_held[0]) != "hammer" || _met.place == null || Parts == null) { mm.VisibleInstanceCount = 0; _dentsNext = 0; return; }
        if ((_dentsNext -= dt) > 0) return;
        _dentsNext = 0.2;
        _marks.Clear();
        var w = _met.part != null ? WorkTarget.Of(_met.part) : WorkTarget.On(_t, _met.place);
        Restore.DentMarks(w, new double[] { _met.own.X, _met.own.Y, _met.own.Z }, 0.7, mm.InstanceCount, _marks);
        var F = Parts.OwnFrame(_met);
        for (int i = 0; i < _marks.Count; i++)
        {
            var (at, _, left) = _marks[i];
            float r = 0.022f * (0.6f + 0.6f * (float)Math.Min(1, left));
            mm.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.One * r), F * V(at)));
            mm.SetInstanceColor(i, new Color(1, 0.82f, 0.3f, 0.85f).Lerp(new Color(1, 0.28f, 0.11f, 0.85f), (float)Math.Min(1, left)));
        }
        mm.VisibleInstanceCount = _marks.Count;
    }

    // ---- words ----

    /// <summary>The readout's line: what is in hand, how full, and what to do with it.</summary>
    public string Line(bool xr)
    {
        bool pad = !xr && Pad.I?.InUse == true;
        string note = _note != null && _now < _noteTill ? "\n" + _note : "";
        if (Panel.Shown) return $"\nyour tools: {(Panel.Hover is string on ? $"{NameOf(on)} · {(xr ? "grip" : pad ? "A" : "click")}: take it" : xr ? "point at one" : "look at one")} · {(xr ? "A" : pad ? "B" : "Tab")}: put the panel away{note}";
        if (_boardAimed && !xr) return $"\nthe order board · {(pad ? "A" : "click")}: the line you look at";
        string text = "";
        for (int h = 0; h < 2; h++)
        {
            var it = Item(_held[h]);
            if (it == null) { if (_hint[h] != null) text += "\n" + _hint[h]; continue; }
            string amount = Items.FullOf(it.kind) > 0 && it.kind is "jerry" or "water" or "engineOil" ? $" ({it.amount:0.0} L)" : it.kind == "drainPan" && it.amount > 0.05 ? $" ({it.amount:0.0} L of old oil)" : "";
            text += $"\n{NameOf(it.kind)}{amount}{(_hint[h] != null ? ": " + _hint[h] : "")}{(xr ? "" : $" · {(pad ? "B" : "Q")}: put it back")}";
        }
        if (text != "") return text + note;
        return (xr ? "\nright hand's A: your tools" : pad ? "\nRB / LB: a tool in hand" : "\nTab: your tools · 2 spanner · 3 penetrating oil · 5 to 9 the cans, booster, batteries") + note;
    }
}
