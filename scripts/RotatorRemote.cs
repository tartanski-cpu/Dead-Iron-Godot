using System;
using System.Text;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// A rotator's RADIO REMOTE (docs/ROTATOR.md): the box you carry to where you can see the casualty and work her
/// boom, lines and legs from. It hangs on her left side over the crane's buttons. It only sends the intents those
/// buttons send, with the line it is for; the model does the rest, and wants her engine running.
///
/// Desktop: look at it and click to take it; the arrows slew the boom and raise or lower it, Home / End run it out
/// and in, Page Up / Page Down wind the chosen line in and out, L the next line (left, right, both together, the tail winch), T its tackle (one, two or three
/// parts), O / I the legs out and in, Q hangs it back from wherever you are. Your click stays free for the hooks.
/// Controller: D-pad slew and raise, RT / LT wind in and out, X the next line; with LB held: D-pad up / down the
/// boom out and in, left / right the legs in and out, X the tackle.
/// Headset: grip it to take it, hold the grip to keep it. Its hand's stick slews and raises; the top face button
/// winds in, the lower one out; the stick pressed: the next line. With its trigger held: the stick up and down runs
/// the boom out and in, the face buttons put the legs out (top) and in, the stick pressed changes the tackle.
/// Its panel says what she is doing: boom length, angle and load, each line's pull, each leg's load.
/// Two draw calls (the box, its panel).
/// </summary>
public sealed class RotatorRemote
{
    /// <summary>The one of the truck you are at (null: she is no rotator): scripts/TruckRig.cs.</summary>
    public static RotatorRemote I;

    readonly Simulation _sim;
    readonly TruckState _t;
    readonly Player _p;
    readonly Node3D _body, _node;
    readonly Label3D _panel;
    readonly Vector3 _home;
    readonly Action<string, double, string, double[], int> _say;
    /// <summary>Whose hand it is in: -1 on her side, 0 left, 1 right, 2 the desktop's.</summary>
    public int Hand { get; private set; } = -1;
    public bool Held => Hand >= 0;
    /// <summary>What it can wind, in turn: each boom line, the two together (a level lift), then the lines that leave her elsewhere.</summary>
    readonly int[][] _sets;
    int _pick;
    int[] Chosen => _sets[_pick];
    bool _seen;
    readonly bool[] _gripWas = new bool[2];
    bool _clickWas;
    double _panelAt = -1;
    /// <summary>What each held function was last told: slew, luff, boom out, wind, legs.</summary>
    readonly int[] _was = new int[5];
    int[] _winding = Array.Empty<int>();
    static readonly (string plus, string minus)[] FN = { ("jibRight", "jibLeft"), ("jibUp", "jibDown"), ("jibOut", "jibIn"), ("hoistIn", "hoistOut"), ("legsOut", "legsIn") };
    const float REACH = 3.2f, GRAB = 0.25f;

    /// <summary>`side`: the middle of the crane's buttons on her side (body's frame), to hang over.</summary>
    public RotatorRemote(Simulation sim, TruckState t, Node3D body, Vector3 side, Player p, Action<string, double, string, double[], int> say)
    {
        _sim = sim; _t = t; _p = p; _body = body; _say = say;
        var boom = new System.Collections.Generic.List<int>();
        var rest = new System.Collections.Generic.List<int[]>();
        for (int k = 0; k < t.LineCount(); k++) if (Winch.OnBoom(t, k)) boom.Add(k); else rest.Add(new[] { k });
        var sets = boom.ConvertAll(k => new[] { k });
        if (boom.Count > 1) sets.Add(boom.ToArray());
        sets.AddRange(rest);
        _sets = sets.ToArray();
        _home = side + new Vector3(-0.05f, 0.36f, 0);
        var dark = new Color(0.02f, 0.02f, 0.02f);
        var yellow = new Color(0.6f, 0.32f, 0.01f);
        // The box, its top toward +y, you behind it at +z: two sticks, a row of keys, a bail round it, an aerial.
        var s = new RotatorRig.Shape().Box(-0.13f, 0.13f, -0.04f, 0.03f, -0.07f, 0.09f, yellow).Box(-0.095f, 0.095f, 0.03f, 0.034f, -0.06f, 0.028f, dark)
            .Box(-0.13f, 0.13f, 0.0f, 0.045f, 0.095f, 0.11f, dark).Bar(new Vector3(0.11f, 0.02f, -0.06f), new Vector3(0.11f, 0.13f, -0.075f), 0.005f, dark, 6);
        foreach (var x in new[] { -0.1f, 0.1f }) s.Bar(new Vector3(x, 0.03f, 0.06f), new Vector3(x, 0.07f, 0.06f), 0.008f, dark, 6).Bar(new Vector3(x, 0.066f, 0.06f), new Vector3(x, 0.082f, 0.06f), 0.014f, dark, 8);
        foreach (var x in new[] { -0.045f, 0f, 0.045f }) s.Box(x - 0.012f, x + 0.012f, 0.03f, 0.038f, 0.05f, 0.07f, dark);
        _node = s.Done("RotatorRemote");
        body.GetParent().AddChild(_node);
        _panel = new Label3D
        {
            PixelSize = 0.0002f, FontSize = 48, OutlineSize = 0, Modulate = new Color(0.75f, 1f, 0.6f), Shaded = false, DoubleSided = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Transform = new Transform3D(new Basis(Vector3.Right, -Mathf.Pi / 2), new Vector3(-0.088f, 0.036f, -0.016f)), Visible = false,
        };
        _node.AddChild(_panel);
    }

    void Take(int hand) { Hand = hand; _clickWas = true; Array.Clear(_was); }

    /// <summary>Hung back on her side, everything it was holding let go. True if it was in a hand.</summary>
    public bool PutBack()
    {
        if (Hand < 0) return false;
        Work(0, 0, 0, 0, 0);
        Hand = -1;
        return true;
    }

    /// <summary>Tells her what each function should do now (-1, 0, 1), when it changes.</summary>
    void Work(int slew, int luff, int run, int wind, int legs)
    {
        Span<int> now = stackalloc int[] { slew, luff, run, wind, legs };
        for (int i = 0; i < 5; i++)
        {
            if (now[i] == _was[i]) continue;
            string fn = (now[i] != 0 ? now[i] : _was[i]) > 0 ? FN[i].plus : FN[i].minus;
            if (i != 3) _say(fn, now[i] != 0 ? 1 : 0, null, null, 0);
            else
            {
                if (_was[i] == 0) _winding = Chosen;
                foreach (int k in _winding) _say(fn, now[i] != 0 ? 1 : 0, null, null, k);
            }
            _was[i] = now[i];
        }
    }

    void NextLine()
    {
        Work(_was[0], _was[1], _was[2], 0, _was[4]);
        _pick = (_pick + 1) % _sets.Length;
        _panelAt = -1;
    }

    void Tackle()
    {
        int f = Math.Max(1, _t.Line(Chosen[0]).falls);
        foreach (int k in Chosen) _say("falls", f % 3 + 1, null, null, k);
    }

    public Vector3 HomeAt() => _body.GlobalTransform * _home;

    /// <summary>Desktop: the click, looking at it on her side. True if it took it.</summary>
    public bool DeskClick()
    {
        if (Hand >= 0 || !_seen) return false;
        Take(2);
        return true;
    }

    /// <summary>Each frame on foot at the desk. `on`: the mouse is the game's.</summary>
    public void UpdateDesk(bool on)
    {
        var eye = _p.Eye.GlobalTransform;
        var to = HomeAt() - eye.Origin;
        _seen = on && Hand < 0 && to.Length() < REACH && Mathf.RadToDeg((-eye.Basis.Z).AngleTo(to)) < 5;
        if (Hand != 2) return;
        static int D(string plus, string minus) => (Keys.Down(plus) ? 1 : 0) - (Keys.Down(minus) ? 1 : 0);
        int slew = D("craneRight", "craneLeft"), luff = D("craneFwd", "craneBack"), run = D("boomOut", "boomIn"), wind = D("craneUp", "craneDown"), legs = D("legsOut", "legsIn");
        if (Keys.JustPressed("nextLine")) NextLine();
        if (Keys.JustPressed("tackle")) Tackle();
        var pad = Pad.I;
        if (pad?.Active == true)
        {
            int P(Pad.Btn a, Pad.Btn b) => (pad.Down(a) ? 1 : 0) - (pad.Down(b) ? 1 : 0);
            int C(Pad.Btn a, Pad.Btn b) => (pad.ComboDown(a) ? 1 : 0) - (pad.ComboDown(b) ? 1 : 0);
            slew += P(Pad.Btn.Right, Pad.Btn.Left); luff += P(Pad.Btn.Up, Pad.Btn.Down); wind += P(Pad.Btn.Rt, Pad.Btn.Lt);
            run += C(Pad.Btn.Up, Pad.Btn.Down); legs += C(Pad.Btn.Right, Pad.Btn.Left);
            if (pad.Pressed(Pad.Btn.X)) NextLine();
            if (pad.Combo(Pad.Btn.X)) Tackle();
        }
        Work(Math.Sign(slew), Math.Sign(luff), Math.Sign(run), Math.Sign(wind), Math.Sign(legs));
    }

    /// <summary>Each frame on foot in the headset: which hands it has. `f`: the hands left free by what came before it.</summary>
    public bool[] UpdateXR(CabHands.Frame[] f)
    {
        var mine = new bool[2];
        if (Hand == 2) PutBack();
        for (int h = 0; h < 2; h++)
        {
            bool grip = f[h].Tracked && f[h].GripDown;
            if (Hand < 0 && grip && !_gripWas[h] && f[h].Grip.DistanceTo(HomeAt()) < GRAB) Take(h);
            _gripWas[h] = grip;
        }
        if (Hand < 0) return mine;
        mine[Hand] = true;
        var hand = Hand == 0 ? _p.Left : _p.Right;
        if (!hand.GetIsActive()) { Work(0, 0, 0, 0, 0); return mine; }
        if (hand.GetFloat("grip") < 0.4f) { PutBack(); return mine; }
        Hold(hand.GetVector2("primary"), hand.GetFloat("trigger") > 0.6f, hand.IsButtonPressed("by_button"), hand.IsButtonPressed("ax_button"), hand.IsButtonPressed("primary_click"));
        return mine;
    }

    /// <summary>What the hand holding it does with its stick and buttons.</summary>
    public void Hold(Vector2 stick, bool shift, bool top, bool low, bool click)
    {
        static int S(float v) => Math.Abs(v) < 0.45f ? 0 : Math.Sign(v);
        // (One way at a time: a thumb pushing up wanders sideways.)
        int x = Math.Abs(stick.X) > Math.Abs(stick.Y) ? S(stick.X) : 0, y = Math.Abs(stick.Y) >= Math.Abs(stick.X) ? S(stick.Y) : 0;
        int b = (top ? 1 : 0) - (low ? 1 : 0);
        if (click && !_clickWas) { if (shift) Tackle(); else NextLine(); }
        _clickWas = click;
        if (shift) Work(0, 0, y, 0, b); else Work(x, y, 0, b, 0);
    }

    /// <summary>Each frame, after her body is placed: drawn on her side or in the hand, its panel kept up to date.</summary>
    public void Draw()
    {
        Transform3D at;
        if (Hand < 0) at = _body.GlobalTransform * new Transform3D(new Basis(Vector3.Up, -Mathf.Pi / 2) * new Basis(Vector3.Right, Mathf.Pi / 2), _home);
        else if (Hand == 2) at = _p.Eye.GlobalTransform * new Transform3D(new Basis(Vector3.Right, 0.9f), new Vector3(-0.36f, -0.26f, -0.62f));
        else at = (Hand == 0 ? _p.Left : _p.Right).GlobalTransform * new Transform3D(new Basis(Vector3.Right, 0.35f), new Vector3(Hand == 0 ? 0.13f : -0.13f, 0.03f, -0.04f));
        _node.GlobalTransform = at;
        _panel.Visible = Hand >= 0;
        if (Hand >= 0 && _sim.time - _panelAt > 0.2 || _panelAt < 0) { _panelAt = _sim.time; _panel.Text = Panel(); }
    }

    static string Tonnes(double newtons) => $"{newtons / 9810:0.0} t";

    /// <summary>What its panel says.</summary>
    string Panel()
    {
        var j = _t.jib;
        var C = Data.SpecOf(_t).crane;
        var s = new StringBuilder();
        s.Append(!_t.engine.running ? "ENGINE STOPPED" : j.moment > 1 ? "OVERLOAD: lower, boom up" : j.moment > 0.85 ? "near her limit" : "ready");
        s.Append($"\nboom {C.length + j.ext:0.0} m  {j.luff * 180 / Math.PI:0} deg  load {j.moment * 100:0} %");
        for (int k = 0; k < _t.LineCount(); k++)
        {
            var w = _t.Line(k);
            int parts = Math.Max(1, w.falls);
            s.Append($"\n{(Array.IndexOf(Chosen, k) >= 0 ? ">" : "  ")} {(k == 0 ? "left" : k == 1 ? "right" : "tail"),-6} {Tonnes(w.tension * parts)}{(parts > 1 ? $"  x{parts}" : "")}  {w.cable / parts:0.0} m{(w.slipping ? " SLIP" : "")}");
        }
        s.Append("\nlegs ");
        foreach (var l in j.legLoad) s.Append($" {l / 9810:0.0}");
        return s.ToString();
    }

    /// <summary>The readout's lines: what it does while you hold it, or what a click would do.</summary>
    public string Line(bool xr, bool pad)
    {
        if (Hand < 0) return _seen ? $"\nher remote control: {(pad ? "A" : "click")} to take it" : "";
        string p = Panel().Replace("\n", " · ").Replace(" >", " ▸");
        string how = xr ? "stick: slew, raise · top / lower button: wind in, out · stick pressed: next line · trigger held: boom out / in, legs, tackle · let go: hung back"
            : pad ? "D-pad: slew, raise · RT / LT: wind in, out · X: next line · LB + D-pad: boom out / in, legs · LB + X: tackle · B: hang it back"
            : "← → slew · ↑ ↓ raise, lower · Home / End boom out, in · Page Up / Down wind in, out · L next line · T tackle · O / I legs out, in · Q hang it back";
        return $"\nHer remote: {p}\n{how}";
    }
}
