// #Cythisiax Added - finds the barrel tip of a gun someone is holding, used by both the server and the client
// so bullets, lasers and the muzzle flash all come out the end of the barrel instead of your belly.
// The numbers come from muzzle_points.yml, made by Tools/_Misfits/gen_muzzle_points.py from the in hand sprites.

using System.Numerics;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Item;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Shared._Misfits.Weapons.Ranged;

public sealed class MuzzleTipSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedTransformSystem _xform = default!;

    // same nudge the sprite code uses so we pick the same facing it draws
    private const double DirectionBias = -0.05;

    // gun prototype id to its barrel table, rebuilt when prototypes reload
    private readonly Dictionary<string, MuzzlePointPrototype> _byGun = new();
    private bool _built;

    /// <summary>
    /// #Cythisiax Added - the barrel table for a gun, used by the client to draw the aim pose.
    /// </summary>
    public bool TryGetTable(EntityUid gunUid, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out MuzzlePointPrototype? table)
    {
        table = null;
        if (!_built)
            RebuildLookup();

        return MetaData(gunUid).EntityPrototype is { } proto && _byGun.TryGetValue(proto.ID, out table);
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnReload);
    }

    private void OnReload(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<MuzzlePointPrototype>())
            _built = false;
    }

    // built the first time it's needed so prototypes are surely loaded by then
    private void RebuildLookup()
    {
        _built = true;
        _byGun.Clear();
        foreach (var table in _proto.EnumeratePrototypes<MuzzlePointPrototype>())
        {
            foreach (var gun in table.Guns)
            {
                _byGun[gun] = table;
            }
        }
    }

    /// <summary>
    /// Finds the barrel tip of a held gun. Gives the holder, the tip as a world offset from the holder,
    /// the way a flash should point and a size scale for the flash.
    /// eyeRot is the camera turn, the server doesn't know it so it passes zero.
    /// </summary>
    public bool TryGetTip(EntityUid gunUid, Angle aim, Angle eyeRot,
        out EntityUid holder, out Vector2 worldOffset, out Angle flashAngle, out float scale)
    {
        holder = default;
        worldOffset = Vector2.Zero;
        flashAngle = aim;
        scale = 1f;

        if (!_containers.TryGetContainingContainer((gunUid, null, null), out var container))
            return false;

        holder = container.Owner;

        if (!_hands.IsHolding(holder, gunUid, out var hand))
            return false;

        if (!TryComp(gunUid, out ItemComponent? item))
            return false;

        if (!_built)
            RebuildLookup();

        if (MetaData(gunUid).EntityPrototype is not { } gunProto ||
            !_byGun.TryGetValue(gunProto.ID, out var table))
        {
            return false;
        }

        // #Cythisiax Added - guns with an aim pose are drawn pointing right at the target, so the tip comes from that pose
        var screenAim = aim + eyeRot;
        if (GunSwayMath.TryAimPose(table, screenAim, out var pose))
        {
            worldOffset = (-eyeRot).RotateVec(pose.Tip);
            flashAngle = aim;
            scale = Math.Clamp(0.8f + ((pose.Tip - GunSwayMath.AimHand(screenAim)).Length() - 0.2f) * 1.5f, 0.8f, 1.3f);
            return true;
        }

        // held prefix is "wielded" while wielded so this picks inhand or wielded-inhand, same as the sprite
        var side = hand.Location == HandLocation.Left ? "left" : "right";
        var plain = $"inhand-{side}";
        var state = item.HeldPrefix == null ? plain : $"{item.HeldPrefix}-{plain}";

        if (!table.Points.TryGetValue(state, out var points) && !table.Points.TryGetValue(plain, out points))
            return false;

        if (points.Count < 12)
            return false;

        // which way the holder is drawn on screen, same maths as the sprite uses
        var screenAngle = (_xform.GetWorldRotation(holder) + eyeRot).Reduced().FlipPositive();
        var mod = (Math.Floor(screenAngle.Theta / MathHelper.PiOver2) % 2) - 0.5;
        var quarter = (int) Math.Round((screenAngle.Theta + mod * DirectionBias) / MathHelper.PiOver2) % 4;

        // sprite order is S E N W but the table is S N E W
        var facing = quarter switch
        {
            0 => 0,
            1 => 2,
            2 => 1,
            _ => 3,
        };

        var i = facing * 3;
        var screenTip = new Vector2(points[i], points[i + 1]);
        var barrelScreen = new Vector2(points[i + 2], 0f);

        // the held gun swings toward the aim on screen, turn the tip and barrel the same way so shots leave the drawn barrel
        var swing = GunSwayMath.Swing(quarter, aim + eyeRot);
        screenTip = GunSwayMath.RotateAround(screenTip, GunSwayMath.Pivot(quarter, hand.Location), swing);
        barrelScreen = new Angle(swing).RotateVec(barrelScreen);

        // table is in screen space so turn it back into world space
        var unrotate = -eyeRot;
        worldOffset = unrotate.RotateVec(screenTip);
        var barrelAngle = unrotate.RotateVec(barrelScreen).ToAngle();

        // aiming roughly down the barrel means follow the barrel a bit, otherwise just use the aim
        var diff = Angle.ShortestDistance(barrelAngle, aim);

        flashAngle = Math.Abs(diff.Theta) <= MathHelper.PiOver3
            ? new Angle(barrelAngle.Theta + diff.Theta * 0.5)
            : aim;

        // longer barrel means bigger flash, pistol about 0.8 and long guns up to 1.3
        scale = Math.Clamp(0.8f + (Math.Abs(screenTip.X) - 0.2f) * 1.5f, 0.8f, 1.3f);
        return true;
    }
}
