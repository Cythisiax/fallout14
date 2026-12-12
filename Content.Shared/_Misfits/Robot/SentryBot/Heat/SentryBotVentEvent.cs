// #Cythisiax Added - action event for the Sentry Bot heat vent
// Lives in Shared so the action prototype can find it on both sides.

using Content.Shared.Actions;

namespace Content.Shared._Misfits.Robot.SentryBot.Heat;

/// <summary>
/// Raised when the Sentry Bot pilot uses the vent action.
/// </summary>
public sealed partial class SentryBotVentEvent : InstantActionEvent { }
