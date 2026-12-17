using System;
using Godot;

namespace DeadIron;

/// <summary>
/// Grab-the-world (VR), the web game's player/worldGrab.ts (Workboat World's locomotion): squeeze a
/// grip on a free hand and pull, and you move with the hand, as if you had hold of the world: in all
/// three directions, so pulling down crouches you (to look under a truck) and up lifts you. With
/// both hands, pulling and twisting turns you about the point between them.
///
/// Each hand is anchored where it took hold; every frame you are moved by the anchor less where the
/// hand is now, which puts the hand back on its anchor (your hands move with you). Whenever the set of
/// gripping hands changes every gripping hand is anchored again, so letting go of one never jerks you.
/// Positions are in whatever frame you are moved in (the world on foot; her rigid seat in a cab).
/// </summary>
public class WorldGrab
{
    readonly Vector3?[] _anchors = new Vector3?[2];
    float _twoHandHeading;
    /// <summary>True on the frame a hand takes hold (for a tick in the hand).</summary>
    public readonly bool[] Started = new bool[2];

    public struct Move
    {
        /// <summary>Move yourself by this (m, in the frame).</summary>
        public Vector3 D;
        /// <summary>Turn yourself about the vertical through Pivot by this (rad, about +Y).</summary>
        public float Turn;
        public Vector3 Pivot;
    }

    /// <summary>Let go of everything (put somewhere else: boarding, getting out).</summary>
    public void Reset() { _anchors[0] = _anchors[1] = null; }

    public bool Holding => _anchors[0] != null || _anchors[1] != null;

    static float Heading(Vector3 v) => MathF.Atan2(v.X, v.Z);
    static float WrapPi(float a) => MathF.Atan2(MathF.Sin(a), MathF.Cos(a));

    /// <summary>The gripping hands' positions in the frame (null: not gripping), and the move they make.</summary>
    public Move Update(Vector3? left, Vector3? right)
    {
        var hands = new[] { left, right };
        var o = new Move();
        Started[0] = Started[1] = false;
        if ((hands[0] != null) != (_anchors[0] != null) || (hands[1] != null) != (_anchors[1] != null))
        {
            for (int h = 0; h < 2; h++)
            {
                if (hands[h] != null && _anchors[h] == null) Started[h] = true;
                _anchors[h] = hands[h];
            }
            if (left != null && right != null) _twoHandHeading = Heading(right.Value - left.Value);
            return o;
        }
        if (left is Vector3 l && right is Vector3 r && _anchors[0] is Vector3 al && _anchors[1] is Vector3 ar)
        {
            // Two hands: turn so the line between them keeps its heading, about their midpoint,
            // then move so the midpoint stays where it took hold.
            var mid = (l + r) * 0.5f;
            o.Turn = WrapPi(_twoHandHeading - Heading(r - l));
            o.Pivot = mid;
            o.D = (al + ar) * 0.5f - mid;
            return o;
        }
        for (int h = 0; h < 2; h++)
            if (_anchors[h] is Vector3 a && hands[h] is Vector3 c) o.D += a - c;
        return o;
    }
}
