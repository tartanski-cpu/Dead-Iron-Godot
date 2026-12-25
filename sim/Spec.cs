using System.Collections.Generic;
#pragma warning disable CS0649 // (filled in from JSON)

namespace DeadIron.Sim;

// A VEHICLE AS DATA. These classes are a vehicle pack's description (data/sim/vehicles/<kind>.json,
// written by the web game's `npm run golden`: docs/port/ there), read as it is. Field names are
// the JSON's own (camelCase), so the model reads `T.engine.idleRpm` exactly as the TypeScript does.
// Only what the ported model reads is here; anything else in the file is ignored. No kind of
// vehicle has code of her own: everything that differs is in her file (the owner's rule for add-on
// vehicle packs).

public sealed class VehiclePack
{
    public string kind;
    public VehicleSpec spec;
    public Works works;
    public List<Place> places;
    public List<SlotDef> slots;
    public List<double[]> damageSkin;
}

public sealed class Works { public WorksEngine engine; public WorksWheel wheel; public WorksIgnition ignition; public WorksLocker locker; public WorksTransfer transfer; public double[] filler; }
/// <summary>The battery locker's box, and where the prop shafts leave her transfer box (the gear selector and the handbrake's drum are by them).</summary>
public sealed class WorksLocker { public double x0, x1, y0, y1, z0, z1; }
public sealed class WorksTransfer { public double[] front, rear; }
public sealed class WorksIgnition { public double[] coil; public List<double[]> plugs; }
/// <summary>Her wheel as drawn: the rim's radius (m).</summary>
public sealed class WorksWheel { public double rim; }
public sealed class WorksEngine { public double[] intake, fan, oilFiller, distributor, stop, primer, bleedScrew, radiatorCap; public bool intakeOutside; public List<double[]> injectors; }
/// <summary>A place on her where a part comes off (the web game's PartPlace, sim/parts.ts).</summary>
public sealed class Place
{
    public string id, label, fixing, drawn;
    public double mass;
    public bool addon, open, cab;
    public int? side, wheel;
    /// <summary>A spring's or a shock absorber's corner; how many of its bolts stay on her frame while the axle moves (`still`).</summary>
    public int? corner, still;
    /// <summary>Its lifting eye (an engine, a gearbox), and how low its foot is (y).</summary>
    public double? foot;
    public double[] eye, grip;
    public List<double[]> bolts = new();
    public List<string> under, on;
}
public sealed class SlotDef { public string id; public string family; public List<string> tags; }

public sealed class VehicleSpec
{
    /// <summary>Her cab tips forward to open the engine (the Drover's): she has no bonnet panels.</summary>
    public CabTilt cabTilt;
    public string id, name;
    /// <summary>Where she carries each kind of her recovery kit (design frame, the web game's `kitStow`), and whether her planks lie flat on a roof rack (`kitFlat`).</summary>
    public Dictionary<string, double[]> kitStow;
    public bool kitFlat;
    /// <summary>Her load floor (design frame: half its width x, its height y, from and to along z), or her stores deck; null for none.</summary>
    public FloorSpec loadFloor, stores;
    /// <summary>Her tailpipe's mouth (design frame).</summary>
    public double[] exhaust;
    public double mass, drag;
    public double[] com;
    public Inertia inertia;
    public Axles axles;
    public TrackSpec track;
    public WheelSpec wheel;
    public Suspension suspension;
    public Steering steering;
    public EngineSpec engine;
    public Electrics electrics;
    public FuelSystem fuelSystem;
    public CoolingSpec cooling;
    public OilSpec oil;
    public ClutchSpec clutch;
    public Gearbox gearbox;
    public DiffLockSpec diffLock;
    public Brakes brakes;
    public TyreSpec tyre;
    public Running running;
    public Body body;
    public WaterSpec water;
    public WinchSpec winch;
    public Crane crane;
    /// <summary>A rotator's winches beside her first (docs/ROTATOR.md); null for any other truck.</summary>
    public WinchSpec[] lines;
    public Snorkel snorkel;
    public Dictionary<string, double[]> towPoints;
    public Dictionary<string, string> slots;
    public object trailer, deck;
    /// <summary>Her spade anchor at her tail (sim/Spade.cs), or null.</summary>
    public SpadeSpec spade;
    /// <summary>Central tyre inflation (a big truck's own: the cab's AIR lever), null for none.</summary>
    public Ctis ctis;
    /// <summary>Her dials' scales and warnings (config.ts `truck.dash`).</summary>
    public DashSpec dash;
    public bool noWinch;
    /// <summary>Her driver's eyes (design frame).</summary>
    public double[] driverEye;
    public double deckGrip;
}

public sealed class Inertia { public double pitch, yaw, roll; }
public sealed class Axle { public double z, halfTrack; }
public sealed class Axles { public Axle front, rear, rear2; }
public sealed class TrackSpec
{
    public double[] stations;
    public double halfTrack, width, inertia, steerRatio, leverCurve, steerTorque, trainDrag, offRolling, walkOn, walkSteer, walkSpeed,
        throwScrub, throwTime, wheelSeized, oilFrees, spread, sideMu, scrub, tear, press, brake, hand;
}
public sealed class WheelSpec { public double radius, width, inertia; public double? design, patch; }
public sealed class Spring { public double stiffness, damping; }
public sealed class Suspension { public double sideways, maxLength, minLength, bumpStiffness, bumpDamping; public double? lift; public Spring front, rear; }
public sealed class Steering { public double maxDeg, rate; }
public sealed class Turbo { public double gain, spoolRpm, fullRpm, rise, fall; }
public sealed class StarterSpec { public double torque, freeRpm, fireRpm, fireTime; }
public sealed class FirstStart { public double warmTime, missCold, coolTime; }
public sealed class Worn { public double[] dealt; public double dragLess, fireRise, power, missCold, oilUse, smoke; }
public sealed class OldSmoke { public double clean, haze, puff, step, lag, early, sound, coldSound, petrol, clear, loadStep, held, coldHeld, coldPuff; }
public sealed class Ether { public double fireRpm, fireLess, torque, use, evaporate, knockAbove, wear, can; }
public sealed class Drown { public double ingest, lockAt, bendRpm, bend, expel; }
public sealed class Spark { public double lowVolts, noVolts, fires; }
public sealed class Choke { public double coldBelow, coldFire, richSmoke, richMiss, coldEven, coldThin; }
public sealed class Carb { public double refill, gumFill, gumMiss, gumClears; }
public sealed class IgnitionSpec { public Spark spark; public Choke choke; public Carb carb; public PointsSpec points; public IgnitionDealt dealt; }
/// <summary>How fast the screwdriver cleans the points (share a second); how bad each ignition fault is dealt.</summary>
public sealed class PointsSpec { public double clean; }
public sealed class IgnitionDealt { public double[] points, cap, fouled, gummed; }
public sealed class CompressionBar { public double sound, fullAt; }
public sealed class EngineSpec
{
    public double[][] torqueCurve;
    public double idleRpm, maxRpm, droopRpm, stallRpm, inertia, friction, frictionPerRpm, stoppedDrag, seizedDrag;
    public int cylinders;
    public string fuel;
    public Turbo turbo;
    public StarterSpec starter;
    public FirstStart firstStart;
    public Worn worn;
    public OldSmoke oldSmoke;
    public Ether ether;
    public Drown drown;
    public CompressionBar compressionBar;
    public IgnitionSpec ignition;
}
public sealed class Flat { public double health; public double[] charge; }
public sealed class Electrics { public double[] restVolts; public double @internal, internalPower, dropOutVolts, clickPeriod, crankDrain, chargeRate, chargeRpm, chargeVolts; public Flat flat; }
public sealed class AirSpec { public double missBase, missLoad, spell; }
public sealed class FuelWater { public double reach, drowned, missBase, missLoad, drain, drainFuel, drainAir; public double[] dealt; }
public sealed class StopWork { public double dry, oiled; }
public sealed class Burn { public double bsfc, idleBurn, density; }
public sealed class FuelSystem
{
    public double capacity, start, abandonedTank, stuckSender, line, stroke, shutLimit, fireAt, solidAt, selfPurge, dryDraw, bsfc, idleBurn;
    public double? density;
    public AirSpec air;
    public FuelWater water;
    public StopWork stopWork;
    public Burn petrol;
}
public sealed class CoolDesign { public double ambient, temp, refKw; }
public sealed class CoolAir { public double ramFull, power; }
public sealed class Labour { public double power, most; }
public sealed class CoolLeak { public double cold, hot; public double[] dealt; }
public sealed class CoolingSpec
{
    public double ambient, capacity, speedUp, shaftToCoolant, frictionToCoolant, idleHeat, worn, wornShare, oilShare, oldOilFriction, clogged, stoppedUa,
        levelPower, boilAt, boilOff, derateTo, seizeAt, restartBelow, start;
    public double[] thermostat, derate;
    public CoolDesign design;
    public CoolAir air;
    public Labour labour;
    public CoolLeak leak;
}
public sealed class OilLeak { public double standing, running; }
public sealed class OilSpec { public double reliefBar, barAtIdle, buildTime, hotThin, lowLevel, start, starveBelow, starveHeat, scuffRate, scuffFriction; public OilLeak leak; }
public sealed class ClutchSpec { public double capacity, takeUpTime, biteRpm, biteBand, releaseAboveIdle, throttleOn, brakeOut; }
public sealed class Gearbox { public double[] gears; public double lowRange, axle; }
public sealed class DiffLockSpec { public bool front; }
public sealed class Brakes { public double front, rear, hand, seized, freeAfter, adjust; public double[] bite, slack; }
public sealed class TyreSpec { public double mu, slipPeak, anglePeak, lowSpeed, minSide, bristleStiffness, bristleRelax, rolling, flatDrop, flatGripLoss, flatDrag, footprint, rim, tunedWidth; }
public sealed class Chew { public double from, rate; }
public sealed class Puncture { public double leak, hit, soft, span, give, pull, pullFull, angle, side; public double[] hole, stony, fast; public Chew chew; }
public sealed class Broken { public double drop, stiffer; }
public sealed class Coils { public double sag, wearSag, damperGone, leaking, damperWear; public Broken broken; public CoilsDealt dealt; }
/// <summary>How bad a sagged spring or a leaking shock absorber is dealt (between the two numbers).</summary>
public sealed class CoilsDealt { public double[] sagged, leaking; }
/// <summary>A jack (truck.running.jack): m/s up and down, how far up and under, its stiffness and damping (her weight a metre), its foot below the axle.</summary>
public sealed class JackSpec { public double lift, lower, most, under, stiffness, damping, foot, perMetre, pullOut; }
public sealed class RunningDealt { public double[] perished; }
public sealed class JamSpec { public double oiled, dry; }
public sealed class Running { public JackSpec jack; public JamSpec jam; public RunningDealt dealt; public double perishedLeak, drum, drumGrip; public Puncture puncture; public Coils coils; }
public sealed class Rub { public double[] ends; public double half, sides, length, mid, y; }
public sealed class AxleEnd { public double inboard, tube; }
public sealed class Body { public Rub rub; public double[][] points; public double[] posts; public double postRadius, stiffness, damping, mu, grip; public AxleEnd axleEnd; }
public sealed class WaterSpec { public double @float, bottom, top, drag, bow, bowDepth; }
/// <summary>A winch: where its cable leaves her (`fairlead`; a crane's by the jib's head, a rotator's other boom line `boomX` m to the right of the head's middle), its hook's rest, and its ratings.</summary>
public sealed class WinchSpec { public string id, label; public double? boomX; public double[] fairlead, hookRest; public double maxCable, minCable, speed, speedRpm, pull, stiffness, damping, hookReach, efficiency; }
/// <summary>A spade anchor (sim/Spade.cs): the arms' pivot and the blade's edge from it (design frame, folded), how far it swings down (rad), seconds to wind, what it holds (N) set from `setFrom` of that to all of it over `setLength` m ploughed, its spring, its drag going forward, its hold by softness [soft, share] and by surface.</summary>
public sealed class SpadeSpec { public double[] pivot, tip, surface; public double down, wind, rated, setFrom, setLength, stiffness, damping, plough; public double[][] soil; }
public sealed class Snorkel { public double[] head; }
/// <summary>Her dials (config.ts `truck.dash`): the rev counter's top, the warning lamps' points, the tyre gauge's scale, the inclinometer's damping.</summary>
public sealed class DashSpec { public double revMax, tempWarn, oilWarn, lit, glow, nightBelow, tyreBar, inclineEase; }
/// <summary>Central tyre inflation: let down at `deflate` of full pressure a second to `floor`; pumped up at `inflate` a second at `ratedRpm` (config.ts `ctis`).</summary>
public sealed class Ctis { public double inflate, deflate, floor, ratedRpm; }
/// <summary>A cab-over's cab tipping forward off her engine: `hinge` [y, z] in her design frame, `deg` how far, `rate` deg/s (config.ts `cabTilt`).</summary>
public sealed class CabTilt { public double[] hinge; public double deg, rate; }
public sealed class Extend { public double most, rate; }
public sealed class Legs { public double[] at; public double reach, drop, rate, set, stiffness, damping, mu;
    /// <summary>Where along her a second pair stands (a rotator's), or null for the one pair.</summary>
    public double? frontZ; }
public sealed class Crane
{
    public double[] pivot, luffDeg;
    /// <summary>Her first line's place across the boom's head (m from its middle, + right); the boom's own mass (kg), which moves with it (0: not modelled); the load moment (N m about the slewing ring) at which its cut-out stops it (0: none).</summary>
    public double headX, boomMass, moment;
    public double length, slewMaxDeg, startDeg, stowDeg, slewRate, luffRate, hookDrop, hookSpeed;
    public bool hand;
    public Extend extend;
    public Legs legs;
}

/// <summary>A floor on her (the web's `loadFloor`): half its width, its height, and its span along her (design frame).</summary>
public sealed class FloorSpec { public double x, y; public double[] z; }
