using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;

namespace DeadIron;

/// <summary>
/// Every desktop key in one place: the web game's core/keybindings.ts, the same actions on the
/// same keys (physical keys, so W A S D stay put on any layout). Each becomes a Godot input action
/// "k_&lt;name&gt;" (registered once by `Register`); the game asks `Down` / `Hit` / `JustPressed`.
/// `Live`: the action does something in this build (the help on F1 lists the rest as to come).
/// The controller's buttons for the same actions are in `PadHelp` (and worked in Drive.cs, Player.cs).
/// </summary>
public static class Keys
{
    public enum Where { Foot, Seat, Both, Fly }

    public sealed record Binding(string Name, Key[] Codes, Where Where, string Description, bool Live, KeyLocation Location = KeyLocation.Unspecified);

    static Binding K(string n, Key k, Where w, string d, bool live = true) => new(n, new[] { k }, w, d, live);
    static Binding K(string n, Key[] k, Where w, string d, bool live = true) => new(n, k, w, d, live);

    public static readonly Binding[] ALL =
    {
        K("forward", Key.W, Where.Both, "Walk forward; driving: accelerator; on a control: push it"),
        K("back", Key.S, Where.Both, "Walk back; driving: foot brake; on a control: pull it back"),
        K("left", Key.A, Where.Both, "Step left; driving: steer left; on the gear lever: across"),
        K("right", Key.D, Where.Both, "Step right; driving: steer right; on the gear lever: across"),
        K("fast", Key.Shift, Where.Foot, "Run (hold); keep running straight on: sprint"),
        K("crouch", Key.C, Where.Foot, "Crouch: press once, again to stand"),
        K("lie", Key.Z, Where.Foot, "Lie down on your back (again, or Jump: get up)"),
        K("jump", Key.Space, Where.Foot, "Jump"),
        K("use", Key.E, Where.Foot, "Use what you look at, as the left click (hold to pour)"),
        K("board", Key.F, Where.Both, "Get in (stand by a door); in the seat: get out"),
        K("putDown", Key.Q, Where.Both, "Put back what you carry; in the cab: let go of the controls"),
        K("emptyHands", Key.Key1, Where.Foot, "Hot bar 1: empty your hands"),
        K("tools", new[] { Key.Key2, Key.Key3, Key.Key5, Key.Key6, Key.Key7, Key.Key8, Key.Key9 }, Where.Foot, "Hot bar: spanner, oil, diesel, water, engine oil, booster,\n                batteries (again: put back; the mouse wheel: each in turn)"),
        K("toolPanel", Key.Tab, Where.Foot, "Your tools: every tool, can and kit (look at one and click; again: put the panel away)"),
        K("drone", Key.Key4, Where.Foot, "The drone", false),
        K("turnPart", Key.R, Where.Foot, "A part in hand, or in a work stand: turn it (Shift: roll it over); paint can: next colour"),
        K("tag", Key.T, Where.Foot, "Tag what you look at", false),
        K("craneFwd", Key.Up, Where.Foot, "Crane remote: run the crane away from you"),
        K("craneBack", Key.Down, Where.Foot, "Crane remote: run the crane toward you"),
        K("craneLeft", Key.Left, Where.Foot, "Crane remote: run the crane left"),
        K("craneRight", Key.Right, Where.Foot, "Crane remote: run the crane right"),
        K("craneUp", new[] { Key.Pageup, Key.Equal }, Where.Foot, "Crane remote: wind the hook up"),
        K("craneDown", new[] { Key.Pagedown, Key.Minus }, Where.Foot, "Crane remote: let the hook down"),
        K("boomOut", Key.Home, Where.Foot, "Rotator's remote: run the boom out (the arrows and Page Up / Down as the crane's)"),
        K("boomIn", Key.End, Where.Foot, "Rotator's remote: run the boom in"),
        K("nextLine", Key.L, Where.Foot, "Rotator's remote: the next of her winch lines"),
        K("tackle", Key.T, Where.Foot, "Rotator's remote: that line in one, two or three parts"),
        K("legsOut", Key.O, Where.Foot, "Rotator's remote: her legs out and down"),
        K("legsIn", Key.I, Where.Foot, "Rotator's remote: her legs up and in"),
        K("teleportPrev", Key.Left, Where.Both, "Teleport into the previous free seat", false),
        K("teleportNext", Key.Right, Where.Both, "Teleport into the next free seat", false),
        K("map", Key.M, Where.Both, "The paper map (again: put it away)"),
        K("notebook", Key.Period, Where.Both, "Your notebook: what the radio has told you of old trucks (again: put it away)"),
        K("compass", Key.K, Where.Foot, "Your hand compass (again: put it away)"),
        K("plan", Key.G, Where.Foot, "Your map rolled out as a table (again: roll it up)"),
        K("view", Key.V, Where.Both, "Your view: your own eyes or from behind (yourself on foot, her in the seat); mouse wheel nearer, further"),
        K("menu", Key.N, Where.Both, "The menu", false),
        K("hint", Key.H, Where.Foot, "Ask the old mechanic what is in the way (again: put his card away)"),
        K("recover", Key.Backspace, Where.Both, "Hold: back to the yard", false),
        K("jetSuit", Key.X, Where.Foot, "The jet suit", false),
        K("talk", Key.B, Where.Both, "Talk on the radio", false),
        K("starter", Key.E, Where.Seat, "The starter (hold)"),
        K("handbrake", Key.Space, Where.Seat, "Handbrake on / off"),
        new Binding("gearUp", new[] { Key.Shift }, Where.Seat, "Next gear up (R N 1 2 3 4)", true, KeyLocation.Left),
        K("gearDown", Key.C, Where.Seat, "Next gear down"),
        K("range", Key.R, Where.Seat, "High / low range (in neutral or stopped)"),
        K("fourWD", Key.T, Where.Seat, "Four-wheel drive in / out"),
        K("diffLock", Key.K, Where.Seat, "Differential lock"),
        K("horn", Key.H, Where.Seat, "The horn (hold)", false),
        K("lights", Key.L, Where.Seat, "Headlamps on / off (they want the master switch on)"),
        K("dome", Key.Semicolon, Where.Seat, "The cab light", false),
        K("workLights", Key.P, Where.Seat, "Work lights", false),
        K("master", Key.I, Where.Seat, "Battery master switch (\"ignition\")"),
        K("stop", Key.O, Where.Seat, "Engine stop knob, pull / push (\"off\")"),
        K("winchIn", Key.Z, Where.Seat, "Winch in (hold)"),
        K("winchOut", Key.X, Where.Seat, "Winch out (hold)"),
        K("airUp", Key.U, Where.Seat, "A big truck's AIR lever: tyres up", false),
        K("airDown", Key.Y, Where.Seat, "A big truck's AIR lever: tyres down", false),
        K("handThrottleUp", Key.Bracketright, Where.Seat, "Hand throttle up a notch"),
        K("handThrottleDown", Key.Bracketleft, Where.Seat, "Hand throttle down a notch"),
        K("lean", Key.G, Where.Seat, "Lean out of the window (hold)", false),
        K("lookAhead", Key.Tab, Where.Seat, "Look ahead again"),
        K("toggleHelp", Key.F1, Where.Both, "The controls on / off"),
        K("toggleOverlay", Key.F3, Where.Both, "The engineer's readout on / off"),
        K("flyMode", Key.J, Where.Fly, "Walk / free-fly camera (debug)"),
        K("up", Key.Space, Where.Fly, "Up (free-fly)"),
        K("down", Key.C, Where.Fly, "Down (free-fly)"),
        K("bench", Key.B, Where.Foot, "The 60 s bench drive (this build's test)"),
    };

    static bool _done;

    /// <summary>Make each binding a Godot input action (once).</summary>
    public static void Register()
    {
        if (_done) return;
        _done = true;
        foreach (var b in ALL)
        {
            string a = "k_" + b.Name;
            if (!InputMap.HasAction(a)) InputMap.AddAction(a, 0.5f);
            foreach (var k in b.Codes)
                InputMap.ActionAddEvent(a, new InputEventKey { PhysicalKeycode = k, Location = b.Location });
        }
    }

    /// <summary>Held now.</summary>
    public static bool Down(string action) => Input.IsActionPressed("k_" + action);
    /// <summary>Went down this frame (in _Process).</summary>
    public static bool JustPressed(string action) => Input.IsActionJustPressed("k_" + action);
    /// <summary>This event is the action's key going down (not a repeat).</summary>
    public static bool Hit(InputEvent e, string action) => e is InputEventKey && e.IsActionPressed("k_" + action, false);

    /// <summary>Which of the hot bar's keys this event is (0-based into `tools`), or -1.</summary>
    public static int ToolSlot(InputEvent e)
    {
        if (e is not InputEventKey k || !k.Pressed || k.Echo) return -1;
        var codes = ALL.First(b => b.Name == "tools").Codes;
        return System.Array.IndexOf(codes, k.PhysicalKeycode);
    }

    static string Name(Key k) => k switch
    {
        Key.Shift => "Shift", Key.Space => "Space", Key.Bracketleft => "[", Key.Bracketright => "]", Key.Semicolon => ";",
        Key.Period => ".", Key.Up => "↑", Key.Down => "↓", Key.Left => "←", Key.Right => "→", Key.Pageup => "Page Up",
        Key.Pagedown => "Page Down", Key.Equal => "=", Key.Minus => "-", Key.Backspace => "Backspace", Key.Tab => "Tab",
        >= Key.Key0 and <= Key.Key9 => ((int)(k - Key.Key0)).ToString(),
        _ => OS.GetKeycodeString(k),
    };

    /// <summary>An action's keys as a player reads them ("Z", "2 3 5 6 7 8 9").</summary>
    public static string Names(string action) => string.Join(" ", ALL.First(b => b.Name == action).Codes.Select(Name).Distinct());

    public const string PadHelp =
@"CONTROLLER in the cab (as the web game)
  Left stick    steer
  Right stick   look (click: look ahead)
  RT / LT       accelerator / foot brake
  RB / LB tap   gear up / down
  A             press or take the control you look at
  B             handbrake
  Y             let go of a lever, then out
                (moving: hold Y)
  X hold        winch in
  D-pad down    winch out (hold)
  D-pad up      high / low range
  D-pad < / >   four-wheel drive / diff lock
  View          camera: cab, behind her, round her,
                fly-past (round her: right stick swings it)
  RS held + RT / LT   zoom the camera outside
  Menu          this help
  LB held + A   starter (hold)
  LB held + B   master switch
  LB held + X   headlamps
  LB held + Y   engine stop
  LB + D-pad up / down   hand throttle
CONTROLLER on foot
  Left stick    walk (right over: run, sprint)
  Right stick   look
  A             use (hold to pour)
  Y             get in
  B             put back what you carry
  X             jump
  RS click      crouch (LB + RS: lie down)
  View          yourself from behind, or your own eyes
  RB / LB tap   next / last thing from the mat
  D-pad up      this help
  D-pad down    ask the old mechanic
WITH A ROTATOR'S REMOTE in hand
  D-pad         slew, raise and lower the boom
  RT / LT       wind the line in / out
  X             next line (LB + X: its tackle)
  LB + D-pad    boom out / in, legs out / in";

    /// <summary>The help on F1, in two columns: the keys that work, by where; the controller, then the keys kept for what is to come.</summary>
    public static (string keys, string pad) Help()
    {
        var sb = new StringBuilder();
        void Part(string title, Where w)
        {
            sb.AppendLine(title);
            foreach (var b in ALL.Where(b => b.Live && b.Where == w)) sb.AppendLine($"  {Names(b.Name),-13} {b.Description}");
        }
        sb.AppendLine("KEYS, the web game's (F1 hides this)");
        sb.AppendLine("Click the window to take the mouse, Esc to let it go.");
        Part("Anywhere", Where.Both);
        Part("On foot", Where.Foot);
        Part("In the seat (click a control: a switch pressed, a hand on a lever or the wheel)", Where.Seat);
        sb.Append("Debug: J free-fly (Space up, C down)");
        var to = new StringBuilder(PadHelp);
        to.AppendLine();
        to.AppendLine();
        to.AppendLine("Keys kept for what is not ported yet:");
        string line = " ";
        foreach (var b in ALL.Where(b => !b.Live))
        {
            string item = $" {Names(b.Name)} {b.Name} ·";
            if (line.Length + item.Length > 46) { to.AppendLine(line); line = " "; }
            line += item;
        }
        to.Append(line.TrimEnd('·', ' '));
        return (sb.ToString(), to.ToString());
    }
}
