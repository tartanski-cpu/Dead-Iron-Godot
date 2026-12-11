using System;
using System.Linq;
using Godot;

namespace DeadIron;

/// <summary>
/// A game controller on the desktop (an Xbox pad), read once a frame before anything else: the
/// web game's player/gamepad.ts, line for line, on Godot's joypad (its buttons in the browser's
/// standard order, so the layout reads the same).
///
/// THE MODIFIER (as the web game, owner 22 Nov 2026, "as Farming Simulator"): LB held turns the
/// other buttons into a second set. Read as `Combo` / `ComboDown` while LB is down, they are NOT
/// also seen as their own (`Pressed`, `Down`, `Released` say nothing of them then). LB on its own
/// keeps its plain job as a TAP: `Pressed(Lb)` is true when it is let go within `padTap` s with no
/// other button pressed meanwhile. The triggers and sticks are never changed by it.
///
/// What each button does is the game's (scripts/Drive.cs, Player.cs; the scheme is on F1).
/// </summary>
public partial class Pad : Node
{
    public enum Btn { A, B, X, Y, Lb, Rb, Lt, Rt, Back, Start, Ls, Rs, Up, Down, Left, Right }

    /// <summary>The one controller, read this frame (null before the game sets it up).</summary>
    public static Pad I { get; private set; }

    static readonly Btn[] COMBO = { Btn.A, Btn.B, Btn.X, Btn.Y, Btn.Rb, Btn.Back, Btn.Start, Btn.Ls, Btn.Rs, Btn.Up, Btn.Down, Btn.Left, Btn.Right };

    float _deadzone = 0.15f, _tap = 0.35f;
    float[] _now = new float[16], _before = new float[16];
    readonly float[] _axes = new float[4];
    double _modSince;
    bool _modUsed, _tapped;
    string _source = "";
    double _clock;

    /// <summary>A pad is connected and has been touched (its sticks may steer and look).</summary>
    public bool Active;
    /// <summary>When it was last used (s); when the keys or mouse were (s): which device is in your hands, for the prompts.</summary>
    public double LastUsed = -1, LastKeys;
    /// <summary>The pad was the last thing touched (the prompts name its buttons).</summary>
    public bool InUse => LastUsed > LastKeys;
    /// <summary>A made-up controller's buttons and sticks (--inputcheck): read in place of a real one.</summary>
    public float[] Fake;
    public readonly float[] FakeAxes = new float[4];

    public void Configure(Settings s)
    {
        _deadzone = s.F("padDeadzone", 0.15f);
        _tap = s.F("padTap", 0.35f);
    }

    public override void _EnterTree()
    {
        I = this;
        // (First of everything each frame: the readers see this frame's buttons.)
        ProcessPriority = -1000;
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventKey || e is InputEventMouseButton) LastKeys = _clock;
    }

    public override void _Process(double delta)
    {
        _clock += delta;
        Read();
        double now = _clock;
        if (_now.Select((v, i) => (v, i)).Any(p => p.v > 0.5f && p.i != (int)Btn.Lt && p.i != (int)Btn.Rt) || _axes.Any(v => Math.Abs(v) > 0.5f) || Value(Btn.Rt) > 0.3f || Value(Btn.Lt) > 0.3f) LastUsed = now;
        bool lbNow = Raw(Btn.Lb, _now), lbBefore = Raw(Btn.Lb, _before);
        if (lbNow && !lbBefore) { _modSince = now; _modUsed = false; }
        if (lbNow && COMBO.Any(b => Raw(b, _now) && !Raw(b, _before))) _modUsed = true;
        _tapped = !lbNow && lbBefore && !_modUsed && now - _modSince <= _tap;
    }

    static bool Raw(Btn b, float[] arr) => arr[(int)b] > 0.5f;

    static readonly JoyButton[] MAP =
    {
        JoyButton.A, JoyButton.B, JoyButton.X, JoyButton.Y, JoyButton.LeftShoulder, JoyButton.RightShoulder,
        JoyButton.Invalid, JoyButton.Invalid, JoyButton.Back, JoyButton.Start, JoyButton.LeftStick, JoyButton.RightStick,
        JoyButton.DpadUp, JoyButton.DpadDown, JoyButton.DpadLeft, JoyButton.DpadRight,
    };

    void Read()
    {
        _before = _now;
        _now = new float[16];
        if (Fake != null)
        {
            Array.Copy(Fake, _now, 16);
            Array.Copy(FakeAxes, _axes, 4);
            _source = "fake";
            Active = true;
            return;
        }
        var pads = Input.GetConnectedJoypads();
        if (pads.Count == 0)
        {
            Array.Clear(_axes);
            Active = false;
            if (_source != "") _source = "gone";
            return;
        }
        int dev = pads[0];
        for (int i = 0; i < 16; i++)
            if (MAP[i] != JoyButton.Invalid) _now[i] = Input.IsJoyButtonPressed(dev, MAP[i]) ? 1 : 0;
        _now[(int)Btn.Lt] = Input.GetJoyAxis(dev, JoyAxis.TriggerLeft);
        _now[(int)Btn.Rt] = Input.GetJoyAxis(dev, JoyAxis.TriggerRight);
        _axes[0] = Input.GetJoyAxis(dev, JoyAxis.LeftX);
        _axes[1] = Input.GetJoyAxis(dev, JoyAxis.LeftY);
        _axes[2] = Input.GetJoyAxis(dev, JoyAxis.RightX);
        _axes[3] = Input.GetJoyAxis(dev, JoyAxis.RightY);
        // A controller that has just come, or come back after dropping out (a wireless pad's
        // hiccup): a button already held is NOT a press (the web game, owner 28 Nov 2026: a thumb
        // resting on Y threw him out of the seat).
        string source = $"{dev}:{Input.GetJoyName(dev)}";
        if (source != _source)
        {
            Array.Copy(_now, _before, 16);
            _source = source;
        }
        if (_now.Any(v => v > 0.3f) || _axes.Any(v => Math.Abs(v) > 0.4f)) Active = true;
    }

    /// <summary>LB is held: the other buttons are its combos.</summary>
    public bool Mod => _now[(int)Btn.Lb] > 0.5f;
    /// <summary>LB held and this button went down this frame.</summary>
    public bool Combo(Btn b) => Mod && _now[(int)b] > 0.5f && !(_before[(int)b] > 0.5f);
    /// <summary>LB held and this button held.</summary>
    public bool ComboDown(Btn b) => Mod && _now[(int)b] > 0.5f;
    /// <summary>How far a button or trigger is pressed, 0..1.</summary>
    public float Value(Btn b) => _now[(int)b];
    /// <summary>Held (a button LB makes a combo of: not while LB is held; LB itself: always).</summary>
    public bool Down(Btn b) => !(Mod && COMBO.Contains(b)) && Value(b) > 0.5f;
    /// <summary>Went down this frame (not as a combo); LB: tapped, let go this frame.</summary>
    public bool Pressed(Btn b) => b == Btn.Lb ? _tapped : Down(b) && !(_before[(int)b] > 0.5f);
    /// <summary>Let go this frame.</summary>
    public bool Released(Btn b) => Value(b) <= 0.5f && _before[(int)b] > 0.5f;
    /// <summary>Any button went down this frame (combos too).</summary>
    public bool AnyPressed => Enumerable.Range(0, 16).Any(i => _now[i] > 0.5f && !(_before[i] > 0.5f));

    /// <summary>A stick, its slack round the middle taken out: x right, y FORWARD (up the pad), each -1..1.</summary>
    public Vector2 Stick(bool left)
    {
        int i = left ? 0 : 2;
        float Shape(float v) => Math.Abs(v) < _deadzone ? 0 : Math.Sign(v) * (Math.Abs(v) - _deadzone) / (1 - _deadzone);
        return new Vector2(Shape(_axes[i]), -Shape(_axes[i + 1]));
    }
}
