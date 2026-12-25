using System.Collections.Generic;

namespace DeadIron.Sim;

// THE WORLD'S STATE, as plain data (the web game's sim/world.ts): what is saved, sent and drawn.
// Nothing here does anything; the model (Vehicle, Engine, Systems...) changes it, and only
// Simulation.Apply and Simulation.Step call the model. Arrays of doubles where the TypeScript has
// tuples (pos [x, y, z], quat [x, y, z, w]).

public sealed class WheelState
{
    public double pressure = 1, seized, omega, length, load, slip, sink, dug, soft, steer, bx, by;
    public bool contact = true;
    public WheelState Clone() => (WheelState)MemberwiseClone();
}

public sealed class EngineState
{
    public double rpm, catching, fuel, clutch = 1, torque, warm, phase, rough, solenoidWait, turbo;
    public long firing;
    public bool running, cranking, locked = true, injecting, hit = true, seized, engaged;
    /// <summary>How far her engine has warmed through (null: never yet stepped), what her burning and her soot have caught up with.</summary>
    public double? through, settled, sooted;
}

public sealed class SystemsState
{
    public double charge = 1, health = 1, volts, tank, primed = 1, bleedFlow, stopLever, stopFree, oilLevel = 0.9, oilPressure, coolant = 1, temp;
    public int bleedStrokes;
    public double? fuelSender, oilAge, filterAge, ether;
    /// <summary>Which injectors' nuts are undone (a bit each).</summary>
    public int crackedNuts;
    public bool boost, bleedOpen, stopSeized, stopOiled, cracked, sumpOpen, filterOff;
}

public sealed class WinchState
{
    public double cable, tension;
    /// <summary>"home", "held", "ground" or "anchored".</summary>
    public string hook = "home";
    public double[] hookPos;
    public string holder, anchor;
    public bool slipping;
    /// <summary>The cable run through a snatch block on a strapped tree (the web's `WinchState.via`), or null.</summary>
    public ViaState via;
    /// <summary>Parts of cable between the winch and its hook, through a tackle block (1: none): the hook gets that many times the tension.</summary>
    public int falls = 1;
    /// <summary>A heavy part hung on it (sim/Hoist.cs), or null.</summary>
    public HungLoad load;
    /// <summary>A rotator's other lines' own lever: 1 in, -1 out (her first is `winchLever`).</summary>
    public double lever;
}

/// <summary>A snatch block the cable runs through: the strap it hangs on, where it is (world), the most its two lines put on it this tick (N).</summary>
public sealed class ViaState { public string strap; public double[] at; public double load; }

/// <summary>Her spade anchor's state (sim/Spade.cs; the web game's SpadeState).</summary>
public sealed class SpadeState
{
    /// <summary>Where it is wound to: 0 folded up against her tail, 1 down; and where it is going (her tail button flips it).</summary>
    public double down, want;
    /// <summary>Where its blade bit the ground (world x, z), or null while it is not biting.</summary>
    public double[] at;
    /// <summary>How deep it has set (0 just let down .. 1 dug in), and what it held this tick (N).</summary>
    public double sink, load;
}

public sealed class JibState { public double slew, luff, turn, raise, brace, ext, tele; public double[] legs = new double[2];
    /// <summary>What each leg's foot carries (N), and the boom's load moment as a share of its rating (over 1 the cut-out has it).</summary>
    public double[] legLoad = new double[2]; public double moment; }

/// <summary>A part in one of her slots that is not simply her own as she came (sim/catalogue.ts FittedPart).</summary>
public sealed class FittedPart
{
    public string part;
    public double wear;
    public Dictionary<string, double> faults = new();
    /// <summary>How much dirt is still on it (null: as much as it is worn); the parts washer takes it off (sim/Workshop.cs).</summary>
    public double? grime;
    public FittedPart Copy() => new() { part = part, wear = wear, grime = grime, faults = new Dictionary<string, double>(faults) };
}

/// <summary>
/// How a part looks (the web's PartLook): its age (0 new .. 1 thirty years in a hedge), the tint it had faded to, and what
/// restoring has changed: its rust, how far it is rusted through, how much of its dents is left, its colour (`kind:n`, one of
/// the shop's, or `kind:#rrggbb`). `dents`: the wreck whose dents it wears (sim/Dents.cs). `kept`: off a truck never left out as a wreck.
/// </summary>
public sealed class PartLook
{
    public double age;
    public int livery;
    public string dents, paint;
    public double? rust, holes, dent;
    public bool kept;
    public PartLook Copy() => (PartLook)MemberwiseClone();
    public bool Same(PartLook o) => age == o.age && livery == o.livery && dents == o.dents && paint == o.paint && rust == o.rust && holes == o.holes && dent == o.dent && kept == o.kept;
}

public sealed class PartsOpen
{
    public bool locker, fuelCap, radCap, oilCap, tarp, drain;
    /// <summary>One of them by its name (the intent's).</summary>
    public bool Get(string id) => id switch { "locker" => locker, "fuelCap" => fuelCap, "radCap" => radCap, "oilCap" => oilCap, "tarp" => tarp, "drain" => drain, _ => false };
    public void Set(string id, bool on)
    {
        switch (id) { case "locker": locker = on; break; case "fuelCap": fuelCap = on; break; case "radCap": radCap = on; break; case "oilCap": oilCap = on; break; case "tarp": tarp = on; break; case "drain": drain = on; break; }
    }
}

/// <summary>A pull on her from outside (another truck's cable): where (world) and how hard (N).</summary>
public sealed class Pull { public double[] at, f; }

public sealed class TruckState
{
    public string spec, id;
    public double[] pos = new double[3], quat = { 0, 0, 0, 1 }, vel = new double[3], angVel = new double[3];
    public string driver, passenger;
    public double steer, steerActual, throttle, brake, handThrottle, winchLever, ctis, speed;
    public double? handPull, wading, cargo;
    public bool handbrake = true, fourWD, diffLock, master, lights, starter, stop;
    public int gear, range = 1;
    public double[] levers;
    public List<string> gone = new();
    public Dictionary<string, int> unbolted = new();
    public Dictionary<string, FittedPart> fit;
    public EngineState engine;
    public SystemsState systems;
    public PartsOpen parts = new();
    /// <summary>The bonnet's two lift-up side panels, open or shut: her left (the fuel side), her right.</summary>
    public bool[] bonnet = new bool[2];
    /// <summary>Her two doors open: her left, her right.</summary>
    public bool[] doors = new bool[2];
    /// <summary>Parts of her that look other than she does, by place; "shell" is her own look (sim/Loose.cs OwnLook).</summary>
    public Dictionary<string, PartLook> looks;
    /// <summary>Restoration under way on her, by place (sim/Restore.cs).</summary>
    public Dictionary<string, WorkMap> work;
    /// <summary>The colour she was bought in (`kind:n`), or null.</summary>
    public string paint;
    /// <summary>Jacks under her axle ends, by wheel: how far each is up past where she rests on her wheels (m).</summary>
    public Dictionary<int, double> jacks;
    /// <summary>Her tail open (the Ranger's tailgate let down, the Scout's tail door, the Laird's drop door and lifting window together).</summary>
    public bool gate;
    public List<WheelState> wheels = new();
    public WinchState winch;
    /// <summary>Her spade anchor at her tail, wound down or up (sim/Spade.cs). Made on first use.</summary>
    public SpadeState spade;
    public JibState jib;
    /// <summary>A rotator's winches beside her first, in the order of her spec's `lines`; null for any other truck.</summary>
    public List<WinchState> lines;
    /// <summary>How many winch lines she has, and one of them (0 her first).</summary>
    public int LineCount() => 1 + (lines?.Count ?? 0);
    /// <summary>One of her cables runs through this strap's snatch block; one of her hooks is on this truck.</summary>
    public bool Through(string strap) { for (int k = 0; k < LineCount(); k++) if (Line(k).via?.strap == strap) return true; return false; }
    public bool Holds(string truck) { for (int k = 0; k < LineCount(); k++) if (Line(k) is { hook: "anchored", anchor: not null } w && w.anchor.StartsWith(truck + "/")) return true; return false; }
    /// <summary>One of her hooks lifts this truck by its slings.</summary>
    public bool Slings(string truck) { for (int k = 0; k < LineCount(); k++) if (Line(k) is { hook: "anchored", anchor: not null } w && w.anchor.StartsWith(truck + "/sling")) return true; return false; }
    public WinchState Line(int k) => k == 0 ? winch : lines[k - 1];
    /// <summary>When her cab last began to tip or come down (world time, s); null never: a press while it moves is not taken (simulation.ts `cabTilt`).</summary>
    public double? cabMoved;
    /// <summary>Her cab light switched on at its lens (domeLight.ts; it lights only with the master switch on).</summary>
    public bool dome;
    /// <summary>Her cab radio's channel (the web's `cb`); null: 16, where every set starts.</summary>
    public int? cb;
    /// <summary>
    /// A wreck put on the map by the game (sim/Rumours.cs): what she is there for, "project" (nearly whole, to be
    /// brought home) or "donor" (stripped, worth her parts); null for your own trucks. Another kind of job is another word here.
    /// </summary>
    public string wreck;
    /// <summary>Where she was left, as the radio says it: "track", "trees", "open" or "shed".</summary>
    public string wreckAt;
    /// <summary>Somebody has been in her seat: her handbrake is theirs to work (sim/Rumours.cs `Tow`).</summary>
    public bool manned;
    /// <summary>A wreck in the slings: seconds her wheels have been clear of the ground (sim/Rumours.cs `Tow`); 0 once let go.</summary>
    public double hung;
    /// <summary>The old shed she stands in (x, z, yaw), or null.</summary>
    public double[] shed;
    /// <summary>How she has decayed (sim/Decay.cs); null for a truck that is nobody's wreck.</summary>
    public Decay decay;
    public Pull pulled;
    /// <summary>A rotator's lines on her (sim/Vehicle.cs), each by `truck#line`: several may pull at once.</summary>
    public Dictionary<string, Pull> pulls;
    /// <summary>A kinetic rope's pull on her this tick (sim/Rope.cs), or null.</summary>
    public Pull snatch;
    /// <summary>Lifting bags' pushes on her this tick (the web's `haul`, its bags' part: sim/LiftBag.cs); null none.</summary>
    public List<Pull> haul;
    /// <summary>On the barn's overhead crane's hook (sim/Gantry.cs): the wire's top, its length and where it takes her, set each tick by the crane; null off it.</summary>
    public Slung slung;
    /// <summary>Where each of her body's touching points gripped the ground (x, z), by point; null where it touches nothing.</summary>
    public List<double[]> scrape;
    /// <summary>A tracked vehicle's sprockets' own speeds while a track is off.</summary>
    public double[] sprockets;
    /// <summary>Her two track tensioners backed off (left, right), and how long each slack track has been scrubbing sideways (s).</summary>
    public TrackSlack slack;
}

/// <summary>A tracked vehicle's tensioners: a slack track goes back on, and comes off.</summary>
public sealed class TrackSlack { public bool[] on = new bool[2]; public double[] scrub = new double[2]; }
