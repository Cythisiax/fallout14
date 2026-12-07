using System;
using Content.Shared.Damage;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

// #Misfits Add - Gun-side damage, fire cost, and hitscan override for energy weapons.
// Allows each weapon to control its own beam color and damage independently of the cell.
// The cell provides charge; the weapon determines what fires.
// Also holds the gun-side firing modifiers: hitscan spread and armor piercing.

namespace Content.Shared._Misfits.Weapons;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class GunDamageBonusComponent : Component
{
    /// <summary>
    /// If set, the gun uses this hitscan prototype instead of whatever the cell provides.
    /// This controls beam visuals AND base damage — the cell only supplies charge.
    /// </summary>
    [DataField("hitscanProtoOverride"), AutoNetworkedField]
    public string? HitscanProtoOverride;

    /// <summary>
    /// Flat bonus damage added on top of the hitscan's base damage.
    /// Applied server-side when the hitscan hits a target.
    /// </summary>
    [DataField("bonusDamage"), AutoNetworkedField]
    public DamageSpecifier? BonusDamage;

    /// <summary>
    /// Multiplier applied to the inserted cell's FireCost.
    /// 1.0 = normal, 2.0 = double cost (half the shots).
    /// Applied when a cell is inserted; restored when ejected.
    /// </summary>
    [DataField("fireCostMultiplier"), AutoNetworkedField]
    public float FireCostMultiplier = 1.0f;

    /// <summary>
    /// Tracks the original FireCost of the currently inserted cell
    /// so it can be restored on ejection.
    /// </summary>
    [ViewVariables]
    public float? OriginalFireCost;
}

/// #Misfits Add - Gives a hitscan weapon shotgun behaviour by firing several rays in a spread.
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class HitscanSpreadComponent : Component
{
    /// Total angle the rays are spread across, in degrees.
    [DataField, AutoNetworkedField]
    public Angle Spread = Angle.FromDegrees(15);

    /// How many rays are fired, each deals the hitscan's full damage.
    [DataField, AutoNetworkedField]
    public int Count = 3;
}

/// #Misfits Add - Lets a round cut through part of the armour it hits, or lose ground to it.
/// Piercing is an explicit split of the incoming damage: the pierced fraction lands at full damage and
/// the rest is reduced by the armour's coefficient, instead of the whole hit being nudged by a shift.
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ArmorPiercingComponent : Component
{
    /// Damage split from -1 to 1. Positive values let that fraction of the hit ignore armour,
    /// negative values hand it back to the armour instead. Defaults to no piercing at all.
    [DataField, AutoNetworkedField]
    public float Piercing = 0f;
}

/// #Misfits Add - How ammo and gun armor piercing combine into the -1 to 1 range the damage split expects.
public static class ArmorPiercingHelpers
{
    /// <summary>
    /// Stacks every piercing source on a shot and clamps the result. Sources that are absent
    /// contribute nothing, so a gun with piercing is not cancelled out by plain ammunition.
    /// </summary>
    public static float Combine(float roundPiercing, float weaponPiercing)
    {
        return Math.Clamp(roundPiercing + weaponPiercing, -1f, 1f);
    }
}
