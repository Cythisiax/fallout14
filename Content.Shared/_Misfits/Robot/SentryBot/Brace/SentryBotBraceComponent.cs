// #Cythisiax Added - brace mode for the player Sentry Bot, locks the treads for better aim and more reflect
using Content.Shared.Actions;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Misfits.Robot.SentryBot.Brace;

/// <summary>
/// Holds the brace mode state for a Sentry Bot.
/// While braced the bot cannot move, shoots tighter and reflects more shots.
/// The data is networked so the client can predict the movement lock and the gun spread.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class SentryBotBraceComponent : Component
{
    /// <summary>
    /// Which part of the brace cycle the bot is in right now.
    /// </summary>
    [DataField, AutoNetworkedField]
    public SentryBotBraceState State = SentryBotBraceState.Idle;

    /// <summary>
    /// When the current bracing or unbracing wait finishes.
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public TimeSpan StateEndTime = TimeSpan.Zero;

    /// <summary>
    /// Seconds it takes to lock the treads down.
    /// </summary>
    [DataField]
    public float BraceTime = 1f;

    /// <summary>
    /// Seconds it takes to free the treads again.
    /// </summary>
    [DataField]
    public float UnbraceTime = 2f;

    /// <summary>
    /// Reflect chance while fully braced.
    /// </summary>
    [DataField]
    public float BracedReflectProb = 0.7f;

    /// <summary>
    /// The gun spread is multiplied by this while fully braced, lower means tighter.
    /// </summary>
    [DataField]
    public float SpreadMultiplier = 0.4f;

    /// <summary>
    /// The reflect chance the bot had before bracing, saved so it can be put back exactly.
    /// Empty when nothing is saved.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float? OriginalReflectProb;

    /// <summary>
    /// The granted brace toggle action.
    /// </summary>
    [DataField]
    public EntityUid? ActionEntity;
}

[Serializable, NetSerializable]
public enum SentryBotBraceState : byte
{
    Idle,
    Bracing,
    Braced,
    Unbracing,
}

/// <summary>
/// Raised when the player presses the brace toggle action.
/// </summary>
public sealed partial class SentryBotBraceToggleEvent : InstantActionEvent { }
