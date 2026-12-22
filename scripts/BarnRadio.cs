using Godot;

namespace DeadIron;

/// <summary>
/// The barn's own radio, on its back wall by the board (the web game's view/barnRadio.ts; docs/RUMOURS.md):
/// always on channel 16, its red lever up for on. Switched on, it brings word of old trucks while you are in or
/// by the barn. Desktop: look at it from within 2.4 m and click (or E). Headset: a trigger pulled with the hand
/// at the lever. The set itself is in the barn's still mesh; the display and the lever are drawn here (two draw
/// calls, only near).
/// </summary>
public sealed class BarnRadio
{
    /// <summary>In the barn's frame, as the web game hangs it (CONFIG.cb.barn: x 3, 1.25 m up, on the back wall, facing in).</summary>
    static readonly Vector3 PIN = new(2.87f, 1.23f, 7.44f);
    const float REACH = 2.4f, GRAB = 0.16f;

    readonly RadioScreen _screen;
    readonly MeshInstance3D _lever;
    readonly Transform3D _rest;
    readonly Barn _barn;
    readonly bool[] _was = new bool[2];
    /// <summary>The radio's lever in the world, for a hand or the look.</summary>
    public Vector3 At => _barn.GlobalTransform * PIN;
    public bool Aimed { get; private set; }

    /// <summary>The lever among the barn's exported pieces: the small one at its place.</summary>
    public static MeshInstance3D FindLever(Node3D src)
    {
        foreach (var n in src.FindChildren("static*", "MeshInstance3D", true, false))
            if (n is MeshInstance3D m && m.Mesh != null)
            {
                var b = TruckMerge.LocalTo(m, src) * m.Mesh.GetAabb();
                if (b.Size.Length() < 0.2f && b.GetCenter().DistanceTo(PIN) < 0.08f) return m;
            }
        return null;
    }

    public BarnRadio(Barn barn)
    {
        _barn = barn;
        _lever = barn.RadioLever;
        if (_lever != null)
        {
            _lever.Name = "RadioLever";
            _lever.VisibilityRangeEnd = 25;
            barn.AddChild(_lever);
            _rest = _lever.Transform;
        }
        // (Its display 17 by 8 cm, 3 cm in and 4 cm down from the face's top left as you look at it: the barn's +x is on your left.)
        var mid = new Vector3(3f + 0.19f - 0.03f - 0.085f, 1.25f + 0.1f - 0.04f - 0.04f, 7.435f);
        _screen = new RadioScreen(barn, new Transform3D(new Basis(Vector3.Up, Mathf.Pi), mid), new Vector2(0.17f, 0.08f));
    }

    public void Show(bool on, bool message)
    {
        _screen.Show(on, 16, message);
        if (_lever == null) return;
        // (A quarter turn up from where it hangs exported, off.)
        var turn = new Transform3D(new Basis(Vector3.Back, on ? -Mathf.Pi / 2 : 0), Vector3.Zero);
        _lever.Transform = new Transform3D(Basis.Identity, PIN) * turn * new Transform3D(Basis.Identity, -PIN) * _rest;
    }

    /// <summary>Desktop, each frame on foot: whether the look is on it.</summary>
    public void Aim(Vector3 eye, Vector3 look)
    {
        // (Anywhere on the set will do, not the lever alone.)
        var mid = _barn.GlobalTransform * new Vector3(3f, 1.25f, 7.44f);
        var to = mid - eye;
        float along = to.Dot(look);
        Aimed = to.Length() < REACH && along > 0 && (to - look * along).Length() < 0.19f;
    }
    public void NotAimed() => Aimed = false;

    /// <summary>VR: a trigger pulled with that hand at the lever.</summary>
    public bool Hand(int h, Vector3 grip, bool trigger)
    {
        bool hit = trigger && !_was[h] && grip.DistanceTo(At) < GRAB;
        _was[h] = trigger;
        return hit;
    }
}
