using System.Collections.Generic;
#pragma warning disable CS0649

namespace DeadIron.Sim;

/// <summary>
/// The tunable numbers the model reads that are the world's, not a vehicle's (the ground's mud,
/// the dig map, the tick...): the web game's CONFIG, from data/sim/config.json. As with the
/// vehicles, names are the JSON's own.
/// </summary>
public sealed class SimConfig
{
    public Tick tick;
    public TruckWorld truck;
    public DigConfig dig;
    public OilChangeConfig oilChange;
    public MadeConfig made;
    public DecayConfig decay;
    public PartsConfig parts;
    public Dictionary<string, CatalogueFamily> catalogue;
    public RestoreConfig restore;
    public HoistConfig hoist;
    public ShopConfig shop;
    public GeneratorConfig generator;
    public PaintConfig truckPaint;
    public TyresConfig tyres;
    public SceneryConfig scenery;
    public AudioConfig audio;
    public ToolsConfig tools;
    public GantryConfig gantry;
    public KitConfig kit;
    public ControlsConfig controls;
}

/// <summary>The recovery kit (the web game's CONFIG.kit): so far only the planks (sim/Planks.cs).</summary>
public sealed class KitConfig { public PlankConfig plank; public StrapConfig strap; public RopeConfig rope; public AnchorConfig anchor; public ShovelConfig shovel; public BagConfig bag; public Dictionary<string, int> perTruck; public Dictionary<string, LoadoutConfig> loadout; public double stowReach; }
/// <summary>The kinetic rope (CONFIG.kit.rope): its mass (kg), length (m), stiffness (N/m) and damping (N s/m), what it takes (N) new, worn to `worn` of that, fraying above `frayFrom` of it at `fray` a second; how near a tow hook its end must be.</summary>
public sealed class RopeConfig { public double mass, length, stiffness, damping, strength, worn, frayFrom, fray, hookReach; }
/// <summary>The tree strap and its snatch block (CONFIG.kit.strap): what it takes (N) new, worn to `worn` of that, fraying above `fatigueFrom` of it; how near the block the hook must be to pass the cable through (m), how near a trunk to rig it.</summary>
public sealed class StrapConfig { public double mass, rating, worn, fatigueFrom, fray, reeveReach, rigReach; }
/// <summary>The ground anchor (CONFIG.kit.anchor): kg; what it holds set (N), the share of it held just laid, how far it drags to set fully (m), its fastest drag (m/s), the line's stiffness against it (N/m), its hold by softness (points), by surface, and the pull (N) above which it turns to face it.</summary>
public sealed class AnchorConfig { public double mass, rated, setFrom, setLength, drag, give, turnFrom; public double[][] soil; public double[] surface; }
/// <summary>The shovel (CONFIG.kit.shovel): kg; a spadeful's depth at its middle and its radius (m); the least time between strokes (s); how far off you dig, and throw (m); the blade's distance from the hand (m).</summary>
public sealed class ShovelConfig { public double mass, depth, radius, stroke, digReach, throwReach, blade; }
/// <summary>The lifting bag (CONFIG.kit.bag), each number described in sim/LiftBag.cs; `large` laid over the rest for the large bag.</summary>
public sealed class BagConfig
{
    public double mass, length, diameter, flat, hose, cylinder, engineMost, relief, damping, grip, vent, look, reach, stackFrom, steady;
    public BagRoll roll;
    public BagConfig large;
}
public sealed class BagRoll { public double radius, length; }
/// <summary>What a kind goes out with (CONFIG.kit.loadout): here only her recovery kit, how many of each.</summary>
public sealed class LoadoutConfig { public Dictionary<string, int> kit; public string bagSize; }
public sealed class PlankConfig { public double mass, length, width, thick, mu, soft, spread, creep, maxSink, groundLoad, bridgeLoad, gap, crackRate, fatigueFrom, fatigue, snap, tuck; }

/// <summary>The barn's overhead crane (the web game's CONFIG.gantry; sim/Gantry.cs).</summary>
public sealed class GantryConfig
{
    public bool on;
    public GantryRunway runway;
    public GantryRange trolley;
    public GantrySpeed speed;
    public GantryCable cable;
    public GantryStart start;
    public GantryPendant pendant;
    public double drum, ease, rated, stretch, damping, swing, beam, reach, release, hold;
}
public sealed class GantryRunway { public double y, inset, from, to; }
public sealed class GantryRange { public double from, to; }
public sealed class GantrySpeed { public double bridge, trolley, hoist; }
public sealed class GantryCable { public double min, max; }
public sealed class GantryStart { public double x, z, cable; }
public sealed class GantryPendant { public double x, z, y, reach, grab; }

/// <summary>The cab controls' numbers the port reads (the web game's CONFIG.controls).</summary>
public sealed class ControlsConfig { public CarHandbrakeConfig carHandbrake; }
/// <summary>A car's handbrake (controls/CarHandbrake.ts): angles off and right up (rad), the ratchet's teeth, the grip's length (m), rad per pixel of mouse.</summary>
public sealed class CarHandbrakeConfig { public double rest, top, grip, mouse; public int teeth; }

/// <summary>Tools and supplies (the web game's CONFIG.tools: cans' litres and pour rates, reaches).</summary>
public sealed class ToolsConfig
{
    public Cans cans;
    public double reach, fitReach, pourReach, pourTilt, sprayReach, boosterSlipSpeed;
    public PumpTool pump;
    public GaugeTool tyreGauge;
    public SpannerReach spanner;
    public SpotsLook spots;
}
/// <summary>The rings where a held tool works on her (tools.spots).</summary>
public sealed class SpotsLook { public double near, ring, pulse, beat, faint, aimDeg; public int colour; }
public sealed class PumpTool { public double perSecond, perStroke, reach; }
public sealed class GaugeTool { public double bleed; }
public sealed class Cans { public double jerry, water, engineOil, radiator, sump; public CanPour pour; }
public sealed class CanPour { public double jerry, water, engineOil; }
public sealed class SpannerReach { public double reach, turnDeg; }

/// <summary>The sounds' thresholds the model itself reads (a primer stroke's worth, a seized lever's creak).</summary>
public sealed class AudioConfig { public AudioLayers layers; }
public sealed class AudioLayers { public FuelSounds fuel; }
public sealed class FuelSounds { public double stroke, creak; }

public sealed class Tick { public double rate, sleepAfter; public int substeps; }
public sealed class Surface { public double grip, side, angle, slide; }
public sealed class Soil { public double[] rate, mud, deep; public double spinFrom, spinMost, wet, wall, wallMost; }
public sealed class Turf { public double press, tear, rate; public Soil soil; }
public sealed class Mud
{
    public double muLoss, slipPeakSoft, anglePeakSoft, staticSink, maxSink, digRate, digFrom, recoverLength, dragSoft, dragSink, dragSpeed, churnSoft, churnSink;
    public string loose;
    public Turf turf;
}
public sealed class Shake { public double settleTime; }
public sealed class TruckWorld
{
    public double mass, slideFrom;
    public double[] slideSpeed;
    public WheelSpec wheel;
    public TyreSpec tyre;
    public Mud mud;
    public Surface[] surfaces;
    public Shake shake;
    public FuelSystem fuelSystem;
}
public sealed class DigConfig { public double cell, unit, tread, from, ahead, churnFrom, churnFull, slump, compact, compactDepth, hold, holdMax, berm, bermWidth; public int tile, maxTiles; }
public sealed class OilAge { public double byAge, perHour, sludge, clog; public Dictionary<string, double> start; }
public sealed class OilChangeConfig { public OilAge age; public OilDrain drain; public OilPan pan; public double reach; }
/// <summary>How fast the oil runs out (share of a sump a second): by the plug, by the filter's hole, and how much faster with her running.</summary>
public sealed class OilDrain { public double sump, filter, running; }
public sealed class OilPan { public double litres, under; }
/// <summary>The barn's plan (the web's CONFIG.made.barn), as much of it as the rules need.</summary>
public sealed class MadeConfig { public BarnPlan barn; }
public sealed class BarnPlan { public double width, depth; public SocketPlan sockets; }
public sealed class SocketPlan { public double y; public double[] back, sides; }
public sealed class DecayConfig
{
    public double own, missingFrom, missingMost, tyresFrom, tyresMost, soft, flat, brakesFrom, brakesMost;
    /// <summary>The colours a wreck's paint has faded to (each a tint on her own, r g b).</summary>
    public List<double[]> liveries;
    public List<DecayPart> parts, more;
    public double[] rust;
    public double fade, mossFrom, mossSize, mossMost, holesFrom;
    public WreckConfig wreck;
}
/// <summary>A wreck's dents and glass (CONFIG.decay.wreck): how many, how wide and deep (new .. oldest), how near the outside they must be.</summary>
public sealed class WreckConfig { public double[] dents, radius, depth; public double skin, glassFrom, glassMost, grime, glassClear, wellRadius; public List<string> wellClear; }
public sealed class DecayPart { public string id; public double from, most; }
public sealed class PartsConfig { public List<string> leftOff; public double handMost, oneHand, reach, fitReach, look, boltReach, focusReach, boltLook, boltAngle; public double[] boltTime; public ImpactConfig impact; public CargoConfig cargo; }
public sealed class ImpactConfig { public double[] time; public double tight; }
public sealed class CargoConfig { public double high; }
/// <summary>A family of the parts catalogue (CONFIG.catalogue): its name, what can be wrong with one, and its variants (kg, £).</summary>
public sealed class CatalogueFamily { public string name; public List<string> faults; public double worn; public Dictionary<string, CatalogueVariant> variants; }
public sealed class CatalogueVariant { public double mass, price; }
public sealed class Tread { public string label; public double[] grip; public double mud, rolling; public double? cut, snow, sand; }
public sealed class TyresConfig { public Dictionary<string, Tread> treads; public TyreSquash squash; public Dictionary<string, TyreStep> sizes, widths; public TyrePriceStep priceStep; }
public sealed class TyreStep { public double radius, width; }
public sealed class TyrePriceStep { public double size, width; }

/// <summary>The trees as solid things: a trunk's radius by the tree's size, and the least size that is solid.</summary>
public sealed class SceneryConfig { public double plantTrunk, plantAnchorSize; }
/// <summary>Drawing only: a tyre's loaded foot (the web game's CONFIG.tyres.squash).</summary>
public sealed class TyreSquash { public double foot, low, most, ease; }

/// <summary>Restoration (the web game's CONFIG.restore; sim/Restore.cs): the cells, each tool's reach and time a cell (s), what it costs a second (£), the rust field.</summary>
public sealed class RestoreConfig
{
    public double cell, nudge, holeShare, saveable, smallHoles, chargeEvery, flatDone, rebuilt, rerust, done, shellDone, cans, reach;
    /// <summary>This port's own: the share of a part's holed squares that may be left when she is painted (a few lie behind an edge where no tool can be seen to reach).</summary>
    public double strays;
    public WorkTool brush, primer, paint, grinder, welder, patch;
    public HammerTool hammer;
    public RustFieldConfig field;
    public ProneConfig prone;
    public ThickConfig thick;
    public List<PaintColour> colours;
    public WashConfig wash;
    public Dictionary<string, RebuildKit> kits;
    public StandConfig stand;
    public CardConfig card;
    public WorkFx fx;
}
/// <summary>The colour card on the barn's wall (m), and how close a hand touches a swatch or the can's ring.</summary>
public sealed class CardConfig { public double x, y, swatch, gap, reach, touch, ring; public int columns; }
/// <summary>Drawing only: what flies off the metal, bits a second (restore.fx).</summary>
public sealed class WorkFx { public int most; public double sparkSize, dustSize; public FxGrinder grinder; public FxBrush brush; public FxSpray spray; public FxWelder welder; public FxHammer hammer; public FxFiller filler; }
public sealed class FxGrinder { public double sparks, speed, dust; }
public sealed class FxBrush { public double dust, thick, bare; }
public sealed class FxSpray { public double mist, over; }
public sealed class FxWelder { public double spatter, smoke, glare; }
public sealed class FxHammer { public double chips; }
public sealed class FxFiller { public double crumbs; }
public sealed class WorkTool { public double radius, time, cost; }
public sealed class HammerTool { public double radius, time, reach, slab, dentFull, dentLeft, strike; public int blows; public DentMarks marks; }
public sealed class DentMarks { public double near, min, hit; }
public sealed class RustFieldConfig { public double coarse, coarseScale, fineScale, ragged, rim; }
public sealed class ProneConfig { public double strength, mean, edge, edgeWeight, bottom, bottomWeight, lowFrom, lowTo, low, chips; public BloomConfig bloom; }
public sealed class BloomConfig { public double from, most; }
public sealed class ThickConfig { public double from, share, most, brush; }
public sealed class PaintColour { public string name; public int? colour; }
public sealed class WashConfig { public double time, reach, clean; }
public sealed class RebuildKit { public string family, name; public List<string> fixes; public double time; }
public sealed class StandConfig { public double height, step, most, reach, grab; public double[][] barn; }
/// <summary>A heavy part on a crane's hook (the web game's CONFIG.hoist; sim/Hoist.cs).</summary>
public sealed class HoistConfig { public double swingDamp, groundGrip, guideStiff, guideDamp, guideMost, guideFor, seatReach, seatSpeed, eyeReach; }
/// <summary>What power a tool draws and from where (CONFIG.generator, the part the barn's sockets need).</summary>
public sealed class GeneratorConfig { public double volts; public double lead; public Dictionary<string, PowerTool> tools; }
public sealed class PowerTool { public double watts, minVolts; public bool mainsOnly; }
/// <summary>Drawing only: her paint (CONFIG.truckPaint).</summary>
public sealed class PaintConfig { public double weathering; public int rust, moss; }
/// <summary>What things cost (the web game's CONFIG.shop; sim/Shop.cs), and the colours each kind is sold in.</summary>
public sealed class ShopConfig
{
    public double budget;
    public Dictionary<string, double> kit;
    public ShopPart part;
    public ShopUsed used;
    public Dictionary<string, int> @base;
    public Dictionary<string, List<Livery>> liveries;
}
public sealed class ShopPart { public double perKg, least, recon, reconAge; }
public sealed class ShopUsed { public double price, grime, second; public double[] wear; }
public sealed class Livery { public string name; public int? colour; public int[] camo; }
