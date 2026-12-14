using System;
using System.Collections.Generic;
using System.Linq;

namespace DeadIron.Sim;

/// <summary>
/// The old mechanic's opinion: the web game's src/sim/hints.ts `mechanicHint`, line for line, for
/// what the port's model has so far (owner, Nov 2026, after she boiled and stopped on him: "maybe
/// there should be some kind of cheat mode").
///
/// The game itself never says what is wrong: the gauges, the smoke and the sound are the readouts.
/// This is the cheat, and you have to ask for it. It reads the truck's real state and says, in the
/// order a mechanic would think of them, the one thing most in the way now: what to notice, and what
/// to do about it. Ask again after you have done it.
///
/// Not yet carried across (their parts of the model are not in the port): engines and gearboxes out,
/// wheels off and tyres, coil springs, tracks, the lorry's deck, the oil change's drain pan.
/// </summary>
public static class Hints
{
    /// <summary>The kinds whose bonnet is one lid.</summary>
    static readonly HashSet<string> CARS = new() { "scout", "laird", "thane", "brock", "colossus" };

    public static (string notice, string todo) Mechanic(TruckState t, Dictionary<string, ItemState> items)
    {
        var s = t.systems;
        var e = t.engine;
        var T = Data.SpecOf(t);
        var K = T.cooling;
        var E = T.engine;
        var F = T.fuelSystem;
        bool petrol = Ignition.IsPetrol(T);
        bool car = CARS.Contains(t.spec);
        bool tilt = T.cabTilt != null;
        double Fault(string slot, string f) => Parts.FaultIn(t, slot, f);
        bool boosterOn = items != null && items.Values.Any(b => b.kind == "booster" && b.place == "fitted" && (b.on ?? t.id) == t.id);
        // (How upright she is: 1 on her wheels, 0 on her side.)
        if (1 - 2 * (t.quat[0] * t.quat[0] + t.quat[2] * t.quat[2]) < 0.5)
            return ("She is on her side. Nothing else matters until she is back on her wheels.",
                "Bring the other truck round to the side her wheels are on, a cable's length off. Take its winch hook to her high side (the chassis rail, or the edge of the cab roof) and wind in until she drops onto her wheels. Then look to her fuel: lying over lets air into the line.");
        if (e.running && t.gear != 0 && t.throttle > 0.2 && Math.Abs(t.speed) < 0.4 && t.wheels.Count(w => w.contact && w.sink > 0.3) >= 2)
            return ("She is down to her axles and going nowhere: more throttle only digs her deeper.",
                "Ease off. She will not drive out of this. Another truck on firm ground, its winch hook on her tow hook, and draw her out the way she went in, helping gently with her own wheels in low range. Or her own winch, if there is a tree ahead of her.");
        if (e.running && t.gear != 0 && t.throttle > 0.2 && t.wheels.Any(w => w.seized > 0.3))
            return ("A rear brake has rusted on: that wheel is being dragged, not turning freely.", "Low range, and drive her forward and back a few lengths: it wears free. Mind the heat.");
        if (t.parts.tarp) return ("She is still under her tarpaulin.", "Take hold of it and pull it off.");
        if (t.gone.Contains("radiator"))
            return ("She has no radiator: there is nothing to hold her water, and she will boil in a minute or two if she is run.",
                "Put one of her size in (off another truck that takes it, or a new one from the board in the barn), bolt it on with the spanner, then take its cap off and fill it from a can of water.");
        if (e.seized || s.temp >= K.boilAt)
            return ($"She has boiled: the temperature gauge is hard over ({Math.Round(s.temp)} C) and there is steam at the radiator. {(s.coolant < 0.9 ? "She was low on water." : "She was labouring: worked hard with her revs low for too long. Change down and keep her revs up.")}",
                "Leave her stopped until the gauge comes back to the middle. Then take the radiator cap off (top of the radiator, at the front) and fill her from the can of water on the bench.");
        bool leaking = !t.gone.Contains("radiator") && Fault("radiator", "leak") > 0.05;
        string leakTodo = (tilt ? "Tip her cab" : "Look under her nose") + ": water drips from the bottom of the radiator. Change it for a sound one of her size (off another truck, or from the board in the barn) and fill it; or carry water and keep topping her up, and nurse her home on the WATER gauge.";
        string bowl = tilt ? "Tip her cab: under the fuel filter, on her left," : car ? "Bonnet up: under the fuel filter, on her left," : "Left bonnet panel up: under the fuel filter";
        if (petrol && Fault("carburettor", "gummed") > 0.2 && (e.running || e.rpm > 60))
            return (e.running ? "She will not idle: she misses and dies at tick-over, though she runs if you keep her opened up. Her carburettor is gummed up: old fuel gone to varnish in its jets." : "She turns and has her spark, but she is slow to fill her carburettor and slow to fire: it is gummed up with old fuel.",
                "Her carburettor off (bonnet up, two bolts, the spanner), into the parts washer in the barn until it is clean, then rebuilt with a carburettor kit from the shelves (its jets and gaskets). Or a new one from the board.");
        if (Fault("gearbox", "jammed") > 0)
            return ("The gear lever will not go into any gear: it is solid, however you push it. The gear selector on top of the gearbox has rusted.",
                "Penetrating oil on the selector (under her, on top of the gearbox: crouch by her side), give it a moment, then work the gear lever, again and again, until it frees.");
        if (e.running && Fault("gearbox", "stripped") > 0)
            return ("She revs in gear and goes nowhere, and the gearbox rattles: its teeth are stripped. Nothing drives her, in any gear.",
                "A new gearbox is a workshop job, not one for out here. Get her home another way: the Carrier to winch her onto its deck, or a tow on a rope or a winch cable, in neutral. In the barn: her engine out, then her gearbox (four bolts on the sides of its case), a new one from the board in its place, and her engine back.");
        if (e.running)
        {
            if (s.sumpOpen || s.filterOff) return ($"Stop her! Her {(s.sumpOpen ? "sump plug is out" : "oil filter is off")} and she is pumping her oil out onto the ground.", "Pull the stop knob. Her sump plug back in with the spanner (low on the sump, under the engine), a new oil filter on if hers is off, then fill her at the oil filler.");
            if (Systems.WaterInFuel(t) > 0)
                return ("She runs rough, missing and puffing white, and dies when you ask her to work. There is water in her fuel.",
                    $"{bowl} is a glass bowl: the clear layer at its bottom is water. Open the drain tap under it by hand until amber fuel runs, shut it, then bleed the air out at the filter's screw and prime.");
            if (Ignition.TooRich(t)) return ("She runs lumpy and puffs black: she is warm and her choke is still out.", "Push the choke back in.");
            if (petrol && Fault("distributor", "cap") > 0.1) return ("She runs, but rough, missing in spells: the spark is going to earth through a cracked distributor cap.", "Change the distributor when you can.");
            if (Fault("engine", "compression") > 0.3) return ("She runs, but she is weak on the hills, smokes grey and is drinking oil: a worn engine, low on compression.", "Keep an eye on the dipstick and top her up. Warm, she will start again; cold, she wants the spray. A new engine is the cure.");
            if (leaking && s.coolant < 0.9) return ($"She is losing water{(s.temp > 90 ? ", fast now she is hot" : "")}: the radiator leaks.", leakTodo);
            if (s.temp > 97)
                return ($"She is running hot ({Math.Round(s.temp)} C) and climbing.",
                    s.coolant < 0.9 ? "Ease off, or stop and let her tick over. She wants water: radiator cap off, fill her from the can on the bench." : "She is labouring: change down so her revs come up, or ease off. Her water is full: an old radiator, a worn engine or low oil make her run hotter.");
            if (Systems.AirInLine(T, s) > 0) return ("She hunts: the revs wander up and down. There is still air in the fuel line.", "Open the bleed screw on the fuel filter with the spanner and pump the primer until the fuel runs solid, with no froth. Then shut the screw.");
            if (s.health < 0.5) return ("She runs, but on old batteries that will not turn her again." + (boosterOn ? " The booster pack is still clamped on." : ""), "Fit the charged pair from the bench before you go, or do not let her stall.");
            if (s.coolant < 0.7) return ("She runs. Nobody has looked in the radiator, and she is low.", "Before the hill: radiator cap off, fill her from the can of water on the bench.");
            if (s.oilPressure < 0.8 && s.oilLevel < 0.2) return ("Stop her now! The oil pressure has gone: she is almost out of oil and running dry, her bearings are going and she will seize.", "Pull the stop knob. Look for what took her oil: under her, a wet sump plug. Top her up at the oil filler from the can of oil, then start her and watch the OIL dial come up.");
            if (Fault("engine", "leak") > 0.1 && s.oilLevel < 0.8) return ("She is losing oil: it drips from under her, from the sump plug, and the level on the dipstick is falling.", "Drain pan under her sump, the sump plug out with the spanner and back in (its washer is gone, the oil runs out: a new washer in the plug as you do it), then fresh oil at the filler to the dipstick. Or keep topping her up and nurse her home.");
            if (s.oilLevel < 0.65) return ("She runs. The oil is low on the dipstick.", "Oil filler on top of the engine: top her up from the can of oil on the bench.");
            if ((s.oilAge ?? 0) > 0.7) return ("She runs. Her oil is black on the dipstick and her oil pressure is down: it has not been changed in years.", "An oil change when you can: a drain pan under her, the sump plug out with the spanner, a new filter, the plug back in, fresh oil at the filler. The sheet on the barn wall has it.");
            return ("Nothing wrong with her that I can see.", "Drive her. Low range and four-wheel drive before the mud, not in it.");
        }
        if (!t.master) return ("Nothing happens at all: the battery master switch is off.", "Switch it on (left of the steering wheel).");
        var supply = Systems.StarterOn(T, s, 0);
        if (supply.volts < T.electrics.dropOutVolts || (!s.boost && s.charge < 0.45))
            return ("Listen to the starter: a click, or a slow groan, and the voltmeter sagging. The batteries are flat.",
                "Battery locker, her right side under the back of the cab. Clamp the booster pack on from the bench to get her going, or better, fit the charged pair.");
        var motor = Systems.StarterOf(t);
        string where = tilt ? "Tip her cab, and it is low on the right of the engine" : car ? "Bonnet up: it is low on the right of the engine, at the back" : "Right bonnet panel up: it is low on the engine, at the back";
        string swap = $"{where}. Two bolts with the spanner, lift it out, and fit a sound one of her size: off another truck that takes it, or from the board in the barn. Or tow her, or roll her downhill in gear, and she will bump-start.";
        if (motor == null) return ("Nothing at all when you press the starter, not even a click: she has no starter motor.", swap);
        if (motor.loose) return ("The starter whirs on its own and the engine does not turn: it is not bolted up to her.", "Put its two bolts back in with the spanner.");
        if (motor.seized) return ("One heavy clunk from the starter, the voltmeter sags and stays down, and nothing turns. Her batteries are good: the starter motor itself has seized.", swap);
        if (motor.weak > 0.6) return ("She turns over slowly, groaning, and never fast enough to fire, yet the voltmeter hardly dips: the batteries are good. The starter motor is worn out.", swap);
        string newEngine = "Not mended out here. A new engine, lifted in with a wrecker's crane; or she goes home on a lorry, or on a tow in neutral.";
        if (Fault("engine", "water") >= E.drown.lockAt)
            return Engine.DrownOpen(t)
                ? (petrol ? "Her plugs are out: turn her over and the water comes out of the plug holes." : "Her injectors are cracked: turn her over and the water spits out round them.", "Keep cranking in short bursts until no more water comes, then " + (petrol ? "put the plugs back in" : "do the injectors up again with the spanner") + ", and start her.")
                : ("The starter clunks in and nothing turns, not a fraction: she has drunk water through her air intake and it is in her cylinders. Water will not squeeze: she is locked.",
                    petrol ? "Bonnet up, take her plugs out with the spanner, and turn her over on the starter: the water blows out of the plug holes. Then the plugs back in." : "Bonnet up and crack her injectors with the spanner (click on them), then turn her over on the starter: the water blows out round them. Then do them up again and start her. Next time, ford slowly: the bow wave is what reaches the intake.");
        if (Fault("engine", "water") > 0 && Engine.DrownOpen(t))
            return (petrol ? "Her plugs are still out." : "Her injectors are still cracked: she will not fire like that.", petrol ? "Turn her over a few more times to clear the last of the water, then put the plugs back in." : "A few more turns to clear the last of the water, then do the injectors up with the spanner.");
        if (!petrol && s.cracked) return ("Her injectors are cracked open: nothing will fire.", "Do them up with the spanner (bonnet up, click on them).");
        if (Fault("engine", "seized") > 0.5)
            return ("The starter clunks in and strains, the voltmeter sags, and nothing turns. The batteries and the starter are sound: the engine itself will not turn. (Tow her in gear and her wheels drag; in neutral she rolls.) It has seized.", newEngine);
        if ((s.ether ?? 0) > E.ether.knockAbove) return ("There is a lot of starting spray in her now: crank her like this and she will knock hard.", "Let it blow away a minute. A second or two of spray is plenty: knocking hammers her rings.");
        if (petrol)
        {
            string ignitionLeft = "Bonnet up: on her left, the distributor on the block (its brown cap on top), the coil on the bulkhead behind it, the four plugs along the head.";
            if (Parts.PartIn(t, "coil") == null || Parts.PartIn(t, "distributor") == null || Parts.PartIn(t, "plugs") == null) return ("She cranks and never fires: part of her ignition is not there.", $"{ignitionLeft} Put back what is missing: off another petrol engine, or from the board.");
            if (Fault("coil", "dead") > 0.5) return ("She cranks well and never so much as coughs, not even on starting spray. No spark: clip the spark tester on a plug lead and crank, and it stays dark on every lead. The ignition coil is dead.", $"{ignitionLeft} Change the coil (two screws, the screwdriver) for a sound one from the board.");
            if (Fault("distributor", "points") > 0.25) return ("She cranks well and will not fire: the spark tester on a plug lead shows nothing, or the faintest flicker. The distributor's contact points are dirty and burnt.", $"{ignitionLeft} Hold the screwdriver to the distributor for a few seconds to clean the points; or change the distributor.");
            if (Fault("distributor", "cap") > 0.25) return ("She cranks and coughs now and then, or catches and runs very rough: the spark tester flickers and misses. The distributor's cap is cracked and the spark goes to earth.", $"{ignitionLeft} Change the distributor (two bolts, the spanner) for a sound one: off another petrol engine, or from the board.");
            if (Fault("plugs", "fouled") > 0.2) return ("She cranks and will not fire, yet the spark tester flashes bright on every lead: the spark is getting there and the plugs are not using it. They are fouled.", $"{ignitionLeft} Take the plugs out with the spanner (all four: the set comes out together) and fit a new set from the board.");
            if (Ignition.ChokeWanted(t)) return ("She cranks and coughs but will not catch: she is cold and her choke is in.", "Pull the choke out (the knob on the dash that is the stop on a diesel) and crank. Push it back in once she is warm.");
            if (s.tank <= 0.5) return ("She cranks and there is no fuel getting to her: look down the filler, the tank is dry.", "Pour in a can of fuel, then crank: her pump fills the carburettor in a few seconds.");
            if (s.primed < F.fireAt) return ("Her carburettor's bowl is dry: she has been standing.", "Keep cranking a few seconds and her fuel pump fills it; or work the pump's hand primer (low on the engine, her left) first.");
        }
        if (t.stop && !s.stopSeized && !petrol) return ("She cranks but makes no smoke: no fuel is being injected. The engine stop knob is pulled out.", "Push the stop knob in (red knob on the dash), then try the starter.");
        if (s.bleedOpen) return ("The bleed screw on the fuel filter is open.", "Shut it with the spanner before you try the starter.");
        if (s.sumpOpen || s.filterOff) return ($"Her {(s.sumpOpen ? "sump plug is out" : "oil filter is off")}{(s.oilLevel > 0.02 ? ": her oil is running out" : ", and she is dry of oil")}.", "Her sump plug back in with the spanner (low on the sump, under the engine), a new oil filter on if hers is off, then fill her at the oil filler.");
        if (s.tank <= 0.5 && s.primed < F.fireAt) return ("She cranks well but there is no smoke at the stack: no fuel is reaching her. Look down the fuel filler: the tank is dry.", "Pour in the jerry can from the bench. Then open the bleed screw on the fuel filter with the spanner and pump the primer until fuel runs solid, and shut the screw.");
        if (s.primed < F.fireAt) return ("There is fuel in the tank but air in the line: she cranks with no smoke.", (tilt ? "Tip her cab forward (the button behind the cab, her left side). " : "Left bonnet panel up. ") + "Spanner on the bleed screw on top of the fuel filter, open it, pump the primer lever (low on the engine) until the fuel runs solid, shut the screw.");
        if (s.stopSeized) return ("She cranks well, no smoke, and yet the bleed screw gives solid fuel. The stop lever on the injection pump (red knob, left side of the engine) is rusted solid at stop.", "A squirt of penetrating oil on it from your backpack, then work it back and forth by hand until it swings free.");
        if (s.stopLever > 0.5) return ("The stop lever on the pump is over at stop.", "Push the stop knob in on the dash.");
        if (Systems.WaterInFuel(t) > 0)
            return ("She cranks well and smokes white at the stack, yet never fires (or catches and dies): what reaches the pump is water, not diesel.",
                $"{bowl} is a glass bowl: the clear layer at its bottom is water. Open the drain tap under it by hand until amber fuel runs, shut it, then bleed the air out at the filter's screw and prime.");
        if (t.parts.drain) return ("The drain tap under the fuel filter is open: fuel is running out and air is getting in.", "Shut it, then bleed the air out at the filter's screw and prime.");
        if (leaking) return ("There is a wet patch under her nose, and the radiator level keeps falling: it leaks.", leakTodo);
        if (Fault("engine", "compression") > 0.3 && e.warm < 0.6)
            return ("She spins over quick and light, too easily, and smokes white at the stack, yet she will not catch: the diesel is reaching her but she cannot squeeze the air hot enough to light it. Her compression is low: the engine is worn.",
                $"A short squirt of starting spray into the air cleaner ({(tilt ? "behind her cab" : "on top of the engine")}) while someone cranks: a second or two, no more, or she knocks and wears further. The compression gauge, screwed in at an injector while she is cranked, says how bad each cylinder is. {newEngine.Replace("Not mended out here. ", "The cure: ")}");
        return ("She should go.", "Hold the starter until she fires.");
    }
}
