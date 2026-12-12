// Marker component for player-controlled Sentry Bot chassis.
// Presence on an entity grants the missile launch action through SentryBotMissileLauncherSystem.
// #Cythisiax Edited - overheat now lives in the heat gauge system under SentryBot/Heat, which this also switches on.

using Content.Shared.Actions;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.Shared._Misfits.Robot;

/// <summary>
/// Marks this entity as a player-controlled Sentry Bot chassis.
/// Enables overheat cooldown announcements when the main weapon runs dry,
/// and grants the missile launch action on initialisation.
/// </summary>
[RegisterComponent]
public sealed partial class SentryBotChassisComponent : Component
{
    // #Cythisiax Edited - overheat is now a real heat gauge (see SentryBotHeatComponent)
    // This old value is no longer used but stays so existing prototypes still load.
    [DataField]
    public float OverheatDuration = 5f;

    /// <summary>
    /// Stores the spawned missile launch action entity so the system
    /// can reference it after it has been granted.
    /// </summary>
    [DataField]
    public EntityUid? MissileLaunchActionEntity;

    // --- Missile targeting delay state ---

    /// <summary>
    /// Whether the sentry bot is currently in a targeting lock-on phase.
    /// </summary>
    [ViewVariables]
    public bool IsTargeting;

    /// <summary>
    /// The coordinates the missile will be fired at once the lock-on delay expires.
    /// </summary>
    [ViewVariables]
    public EntityCoordinates TargetCoords;

    /// <summary>
    /// When the targeting delay expires and the missile fires.
    /// </summary>
    [ViewVariables]
    public TimeSpan MissileLaunchTime = TimeSpan.Zero;

    /// <summary>
    /// How long (in seconds) the targeting lock-on takes before the missile fires.
    /// </summary>
    [DataField]
    public float TargetingDelay = 4f;
}
