// #Cythisiax Added - the maths for a held gun swinging toward where you aim
// shared so the client drawing and the barrel tip lookup on both sides turn the gun the exact same way

using System.Numerics;
using Content.Shared.Hands.Components;

namespace Content.Shared._Misfits.Weapons.Ranged;

public static class GunSwayMath
{
    // how far the gun can swing off the way you're facing, side views get more room than front and back
    public const float MaxSideSwing = 38f;
    public const float MaxFrontSwing = 22f;

    /// <summary>
    /// Facing quarter as the sprite picks it, 0 south, 1 east, 2 north, 3 west.
    /// screenAngle is the holder's world rotation plus the camera turn.
    /// </summary>
    public static int Quarter(Angle screenAngle)
    {
        // same nudge the sprite code uses so we land on the same facing it draws
        const double bias = -0.05;
        var a = screenAngle.Reduced().FlipPositive();
        var mod = (Math.Floor(a.Theta / MathHelper.PiOver2) % 2) - 0.5;
        return (int) Math.Round((a.Theta + mod * bias) / MathHelper.PiOver2) % 4;
    }

    /// <summary>
    /// Which way the gun points on screen when it isn't swung, as a vector angle where 0 is right.
    /// </summary>
    public static Angle FacingAngle(int quarter)
    {
        return quarter switch
        {
            0 => new Angle(-MathHelper.PiOver2),
            1 => new Angle(0),
            2 => new Angle(MathHelper.PiOver2),
            _ => new Angle(Math.PI),
        };
    }

    /// <summary>
    /// How much to turn the gun on screen, counter clockwise is positive.
    /// aimScreen is the aim as a vector angle on screen.
    /// </summary>
    public static float Swing(int quarter, Angle aimScreen)
    {
        var diff = (float) Angle.ShortestDistance(FacingAngle(quarter), aimScreen).Theta;
        var max = MathHelper.DegreesToRadians(quarter is 1 or 3 ? MaxSideSwing : MaxFrontSwing);

        // aiming way behind you just holds the gun at the limit, the body turns to face it anyway
        return Math.Clamp(diff, -max, max);
    }

    /// <summary>
    /// Roughly where the hand holding the gun sits on screen, in tiles from the middle of the mob.
    /// The gun turns around this point so it pivots at the grip instead of the belly.
    /// </summary>
    public static Vector2 Pivot(int quarter, HandLocation hand)
    {
        var right = hand != HandLocation.Left;
        return quarter switch
        {
            // facing the camera your right hand is on the left of the screen
            0 => new Vector2(right ? -0.18f : 0.18f, -0.16f),
            1 => new Vector2(0.08f, -0.14f),
            2 => new Vector2(right ? 0.18f : -0.18f, -0.12f),
            _ => new Vector2(-0.08f, -0.14f),
        };
    }

    /// <summary>
    /// Spins a point on screen around the pivot.
    /// </summary>
    public static Vector2 RotateAround(Vector2 point, Vector2 pivot, float angle)
    {
        return pivot + new Angle(angle).RotateVec(point - pivot);
    }

    // how big the held gun art is drawn next to the body, the item sprites are a bit big at full size
    public const float HeldScale = 0.85f;

    /// <summary>
    /// The aim pose. The gun's own item sprite drawn pointing straight at the mouse, mirrored when aiming left
    /// so it's never upside down. All on screen, in tiles from the middle of the mob.
    /// </summary>
    public struct AimPose
    {
        public float Rotation;   // layer turn, counter clockwise
        public Vector2 Scale;    // layer scale, y goes negative when mirrored
        public Vector2 Offset;   // layer offset so the grip lands in the hand
        public Vector2 Tip;      // where the barrel tip ends up
        public bool Flipped;
    }

    /// <summary>
    /// Where the hand is while aiming, held a little out in front toward the aim.
    /// </summary>
    public static Vector2 AimHand(Angle aimScreen)
    {
        return new Vector2(0f, -0.1f) + aimScreen.ToVec() * 0.14f;
    }

    /// <summary>
    /// Works out the aim pose from the table's icon numbers. False if the table has none.
    /// </summary>
    public static bool TryAimPose(MuzzlePointPrototype table, Angle aimScreen, out AimPose pose)
    {
        pose = default;
        if (table.IconState == null || table.Icon.Count < 5)
            return false;

        var artAngle = MathHelper.DegreesToRadians(table.Icon[0]);
        var tip = new Vector2(table.Icon[1], table.Icon[2]);
        var grip = new Vector2(table.Icon[3], table.Icon[4]);
        var aim = (float) aimScreen.Theta;

        // aiming into the left half mirrors the art across its own barrel line so the top stays up
        var flipped = Math.Cos(aim) < -0.01;
        var scale = new Vector2(HeldScale, flipped ? -HeldScale : HeldScale);
        var rotation = flipped ? aim + artAngle : aim - artAngle;

        var turn = new Angle(rotation);
        var hand = AimHand(aimScreen);

        pose.Rotation = rotation;
        pose.Scale = scale;
        pose.Offset = hand - turn.RotateVec(grip * scale);
        pose.Tip = pose.Offset + turn.RotateVec(tip * scale);
        pose.Flipped = flipped;
        return true;
    }

    /// <summary>
    /// Layer offset that makes a turn around the sprite middle look like a turn around the pivot.
    /// </summary>
    public static Vector2 PivotOffset(Vector2 pivot, float angle)
    {
        return pivot - new Angle(angle).RotateVec(pivot);
    }
}
