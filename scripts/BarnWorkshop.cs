using Godot;
using DeadIron.Sim;

namespace DeadIron;

/// <summary>The barn as a workshop (docs/RESTORE.md; the rules are sim/Workshop.cs): its mains, its two work stands, its parts washer.</summary>
public partial class Barn
{
    Workshop _shop;

    public void AddWorkshop(Simulation sim)
    {
        sim.workshop = _shop = new Workshop(_toWorld.Origin.X, _toWorld.Origin.Z, _toWorld.Basis.GetEuler().Y, _toWorld.Origin.Y, Data.Config.made.barn);
    }
}
