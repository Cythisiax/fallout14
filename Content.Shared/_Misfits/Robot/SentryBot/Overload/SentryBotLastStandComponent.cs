// #Cythisiax Added - lets a badly hurt sentry bot pilot set off the core early as a last stand

using Content.Shared.Actions;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.Shared._Misfits.Robot.SentryBot.Overload;

/// <summary>
/// Put on the player sentry bot. Gives the pilot an action to start the core countdown early
/// once the bot has taken enough damage.
/// </summary>
[RegisterComponent]
public sealed partial class SentryBotLastStandComponent : Component
{
    /// <summary>
    /// How much of the dead damage limit the bot must have taken before the action works.
    /// 0.7 means 70 percent of the way to dead.
    /// </summary>
    [DataField]
    public float DamageFraction = 0.7f;

    /// <summary>
    /// How much faster the bot moves once the overload has started.
    /// </summary>
    [DataField]
    public float SpeedMultiplier = 2f;

    /// <summary>
    /// The action prototype handed to the pilot.
    /// </summary>
    [DataField]
    public string ActionId = "ActionSentryBotLastStand";

    [DataField]
    public EntityUid? ActionEntity;
}

/// <summary>
/// Marks a bot whose overload has started. Added from code only.
/// The fuse system skips bots with this so repairs cannot stop the countdown.
/// Sent to the client so its movement guess matches the faster server speed.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class SentryBotOverloadedComponent : Component
{
}

/// <summary>
/// Raised when the pilot uses the last stand action.
/// </summary>
public sealed partial class SentryBotLastStandEvent : InstantActionEvent
{
}
