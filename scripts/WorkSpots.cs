using System;
using System.Collections.Generic;
using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>
/// WHERE EACH TOOL WORKS ON HER (the web game's app/workSpots.ts): every place, whatever is or is not wrong with her, so
/// that the rings never tell. `Shut`: what must be opened before it is reached. The bolts of her parts are not here: they
/// are scripts/PartHands.cs's.
/// </summary>
public static class WorkSpots
{
    /// <summary>`Act`: what the tool does there (scripts/Toolkit.cs); `N`: which one of several; `Reach`: a VR hand's (m); `Wide`: a big thing, looked at loosely; `Feel`: got at by feel, behind or under other things.</summary>
    public struct Spot { public string Act, Name, How, Shut; public Vector3 At; public int N; public float Reach; public bool Wide, Feel; }

    static Vector3 V(double[] p) => new((float)p[0], (float)p[1], (float)p[2]);

    /// <summary>A wheel's hub (design frame) where it is now on its spring.</summary>
    public static Vector3 Hub(TruckState t, int i)
    {
        var p = Loose.PlaceOf(t.spec, "wheel" + i);
        return p == null ? Vector3.Zero : V(p.grip) + Vector3.Up * (float)Loose.LiveOffset(t, p);
    }

    public static void Of(string kind, TruckState t, Transform3D design, Workshop shop, bool plugged, List<Spot> o)
    {
        o.Clear();
        var T = Data.SpecOf(t);
        if (shop != null && Data.Config.generator.tools.ContainsKey(kind) && !plugged)
            for (int k = 0; k < shop.sockets.Count; k++)
                o.Add(new Spot { Act = "plug", N = k, At = V(shop.SocketAt(k)), Name = "Wall socket", How = "plug it in", Reach = 0.3f, Wide = true });
        if (T.trailer != null) return;
        var W = Data.Pack(t.spec).works;
        var E = W.engine;
        bool petrol = Ignition.IsPetrol(T), engine = !t.gone.Contains("engine"), either = t.bonnet[0] || t.bonnet[1];
        string bonnet = T.cabTilt != null ? "tip her cab forward" : "open her bonnet", left = t.bonnet[0] ? null : T.cabTilt != null || t.spec != "ranger" ? bonnet : bonnet + " (her left side)", any = either ? null : bonnet;
        void Add(string act, Vector3 at, string name, string how, string shut = null, float reach = 0.12f, int n = 0, bool wide = false, bool feel = false) =>
            o.Add(new Spot { Act = act, At = design * at, Name = name, How = how, Shut = shut, Reach = reach, N = n, Wide = wide, Feel = feel });
        void Wheels(string act, string how, float reach)
        {
            if (T.track != null) return;
            for (int i = 0; i < t.wheels.Count; i++)
            {
                if (t.gone.Contains("wheel" + i)) continue;
                var h = Hub(t, i);
                Add(act, h + new Vector3(MathF.Sign(h.X) * 0.1f, 0.06f, 0), "Tyre valve", how, null, reach, i, true);
            }
        }
        var L = W.locker;
        var batteries = L != null ? new Vector3((float)L.x1 - 0.1f, (float)L.y1 - 0.06f, (float)(L.z0 + L.z1) / 2) : Vector3.Zero;
        string locker = t.parts.locker ? null : "open the battery locker";
        var oil = OilChange.Places(t.spec);
        switch (kind)
        {
            case "multimeter": Add("meter", batteries, "Batteries", "hold the meter by them to read them", locker, 0.45f, 0, true); break;
            case "booster": Add("locker", batteries, "Batteries", "clamp the leads on", locker, 0.6f, 0, true); break;
            case "batteries": Add("locker", batteries, "Battery locker", "the charged pair goes in", locker, 0.6f, 0, true); break;
            case "jerry": Add("pour", V(W.filler) + Vector3.Up * 0.02f, "Fuel filler", "pour", t.parts.fuelCap ? null : "take its cap off", 0.3f, 0, true); break;
            case "water": if (!t.gone.Contains("radiator")) Add("pour", V(E.radiatorCap), "Radiator", "pour", t.parts.radCap ? null : "take its cap off", 0.3f, 0, true); break;
            case "engineOil": if (engine) Add("pour", V(E.oilFiller) + Vector3.Up * 0.02f, "Oil filler", "pour", t.parts.oilCap ? null : "take its cap off", 0.3f, 0, true); break;
            case "spanner":
                if (T.track is { } R)
                    for (int s = 0; s < 2; s++)
                        Add("tension", new Vector3((s == 1 ? 1 : -1) * (float)(R.halfTrack + R.width / 2 + 0.03), 0.72f, (float)R.stations[0] - 0.62f), "Track tensioner", t.slack?.on[s] == true ? "do it up" : "back it off", null, 0.2f, s);
                if (W.transfer?.rear is { } hb && T.track == null) Add("handbrake", V(hb) + new Vector3(0, -0.06f, 0.16f), "Handbrake adjuster", "a turn takes up its slack", null, 0.14f, 0, false, true);
                if (oil is { } op && engine) Add("sump", V(op.plug), "Sump plug", t.systems.sumpOpen ? "back in" : "out: her oil drains", null, 0.12f, 0, false, true);
                if (!petrol && engine)
                {
                    Add("bleed", V(E.bleedScrew) + Vector3.Up * 0.02f, "Bleed screw", t.systems.bleedOpen ? "shut it" : "open it", left);
                    int nuts = t.systems.crackedNuts != 0 ? t.systems.crackedNuts : t.systems.cracked ? (1 << T.engine.cylinders) - 1 : 0;
                    for (int i = 0; i < E.injectors.Count; i++) Add("injector", V(E.injectors[i]), "Injector nut", (nuts & (1 << i)) != 0 ? "do it up" : "crack it open", any, 0.07f, i);
                }
                break;
            case "screwdriver": if (petrol && engine && E.distributor != null && !t.gone.Contains("distributor")) Add("points", V(E.distributor), "Distributor", "clean its points", any); break;
            case "oilcan":
                if (!petrol && engine) Add("stopOil", V(E.stop) + new Vector3(-0.07f, 0.08f, 0), "Stop lever", "a squirt, then work it by hand", left, 0.2f);
                if (T.track == null && W.transfer?.front is { } sel) Add("selectorOil", V(sel) + new Vector3(-0.1f, 0.15f, -0.2f), "Gear selector", "a squirt", null, 0.2f, 0, false, true);
                if (T.track is { } R2)
                    for (int s = 0; s < 2; s++)
                        Add("wheelOil", new Vector3((s == 1 ? 1 : -1) * (float)(R2.halfTrack + R2.width / 2), (float)T.wheel.radius + 0.05f, (float)R2.stations[R2.stations.Length / 2]), "Road wheels", "a squirt on their hubs", null, 0.4f, s, true);
                break;
            case "spray": if (engine) Add("ether", V(E.intake), "Air intake", "a second or two while she cranks", E.intakeOutside ? null : any, 0.2f); break;
            case "gauge": case "tester":
                if (engine && (kind == "gauge" || petrol))
                    for (int i = 0; i < E.injectors.Count; i++) Add("gauge", V(E.injectors[i]), petrol ? "Plug" : "Injector", kind == "gauge" ? "screw it in, then crank her" : "clip it on the lead, then crank her", any, 0.12f, i);
                break;
            case "drainPan": if (oil is { } pp && engine) Add("pan", new Vector3((float)pp.plug[0], 0.05f, (float)pp.plug[2]), "Under her sump", "set it down", null, 0.45f, 0, true, true); break;
            case "oilFilter": if (oil is { } fp && engine) Add("filter", V(fp.filter), "Oil filter", t.systems.filterOff ? "screw the new one on" : "unscrew the old one", null, 0.3f, 0, false, true); break;
            case "pump": Wheels("pump", "pump it up", 0.5f); break;
            case "tyreGauge": Wheels("valve", "let air out", 0.14f); break;
            case "link":
                if (T.track is { } R3)
                    for (int s = 0; s < 2; s++)
                        Add("link", new Vector3((s == 1 ? 1 : -1) * (float)(R3.halfTrack + R3.width / 2), 0.35f, (float)R3.stations[0] - 0.5f), "Track", "join it", null, 0.5f, s, true);
                break;
        }
        if (kind == "spanner" && !petrol && engine && t.systems.bleedOpen)
            Add("look", V(E.primer), "Priming lever", "pump it by hand until clear fuel comes", left, 0);
    }
}
