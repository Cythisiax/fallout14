// #Cythisiax Added - keeps the heat gauge state for player Sentry Bots
// Added by the server from code when a SentryBotChassis starts, so no prototype edit is needed.

using Robust.Shared.GameStates;

namespace Content.Shared._Misfits.Robot.SentryBot.Heat;

/// <summary>
/// Heat gauge for a Sentry Bot. Every shot adds heat, heat drains when the gun is idle.
/// At max heat the gun locks out until it cools to a safe level.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class SentryBotHeatComponent : Component
{
    /// <summary>Top of the gauge.</summary>
    [DataField]
    public float MaxHeat = 100f;

    /// <summary>
    /// Heat added per shot. Zero means work it out from the gun fire rate so a full
    /// burst lasts about BurstSeconds.
    /// </summary>
    [DataField]
    public float HeatPerShot;

    /// <summary>How many seconds of nonstop fire it takes to overheat when HeatPerShot is zero.</summary>
    [DataField]
    public float BurstSeconds = 3.5f;

    /// <summary>Heat lost per second while the gun is idle.</summary>
    [DataField]
    public float CoolRate = 16.7f;

    /// <summary>Seconds after the last shot before cooling starts.</summary>
    [DataField]
    public float CoolDelay = 0.5f;

    /// <summary>Fraction of max heat the gun must cool to before it works again after overheating.</summary>
    [DataField]
    public float SafeFraction = 0.3f;

    /// <summary>How long a vent takes to dump all the heat, in seconds.</summary>
    [DataField]
    public float VentTime = 1f;

    /// <summary>How many tiles the steam cloud spreads to.</summary>
    [DataField]
    public int SteamSpread = 6;

    /// <summary>How long the steam cloud lasts, in seconds.</summary>
    [DataField]
    public float SteamDuration = 3f;

    /// <summary>Current heat. Only the server cares about this number.</summary>
    [ViewVariables]
    public float Heat;

    /// <summary>True while the gun is locked out from overheating.</summary>
    [DataField, AutoNetworkedField]
    public bool Overheated;

    /// <summary>True while a vent is dumping heat, the gun stays locked for that moment.</summary>
    [DataField, AutoNetworkedField]
    public bool Venting;

    /// <summary>When cooling is allowed to start again.</summary>
    [ViewVariables]
    public TimeSpan NextCoolTime = TimeSpan.Zero;

    /// <summary>The granted vent action.</summary>
    [DataField]
    public EntityUid? VentActionEntity;

    /// <summary>Last alert level shown, so the alert only updates when it changes.</summary>
    [ViewVariables]
    public short LastAlertLevel = -1;
}
