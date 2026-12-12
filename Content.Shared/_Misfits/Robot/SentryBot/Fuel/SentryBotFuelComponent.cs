// #Cythisiax Added - makes the player Sentry Bot run on a fusion core with low fuel and empty fuel effects
using Robust.Shared.GameStates;

namespace Content.Shared._Misfits.Robot.SentryBot.Fuel;

/// <summary>
/// Put this on the player Sentry Bot so its fusion core matters.
/// Low fuel gives the pilot a warning and an empty core slows the bot and stops its guns.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class SentryBotFuelComponent : Component
{
    /// <summary>Which item slot holds the fusion core.</summary>
    [DataField]
    public string CellSlotId = "cell_slot";

    /// <summary>Fraction of the core left when the pilot gets the low fuel warning.</summary>
    [DataField]
    public float LowFraction = 0.2f;

    /// <summary>Charge left below this counts as empty, because the drain stops when it can no longer take a full tick.</summary>
    [DataField]
    public float EmptyBelow = 2f;

    /// <summary>Speed multiplier while the core is empty.</summary>
    [DataField]
    public float EmptySpeedMultiplier = 0.25f;

    /// <summary>Extra charge taken from the core for each gun shot.</summary>
    [DataField]
    public float ChargePerShot = 0.25f;

    /// <summary>Extra charge taken from the core for each missile launch.</summary>
    [DataField]
    public float ChargePerMissile = 40f;

    /// <summary>True when there is no core or it is drained, shared with the client so shooting and speed predict right.</summary>
    [DataField, AutoNetworkedField]
    public bool Empty;

    /// <summary>Set once the low fuel warning was shown, cleared when a fresh core goes in.</summary>
    [ViewVariables]
    public bool LowWarned;
}
