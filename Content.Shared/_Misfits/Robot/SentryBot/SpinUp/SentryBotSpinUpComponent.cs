// #Cythisiax Added - makes the sentry bot minigun start slow and speed up while the trigger is held
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.Shared._Misfits.Robot.SentryBot.SpinUp;

/// <summary>
/// Put this on a gun that should spin up. Fire rate starts low and climbs while firing,
/// then winds back down after the trigger is released. Only guns with this component are touched.
/// </summary>
[RegisterComponent]
public sealed partial class SentryBotSpinUpComponent : Component
{
    /// <summary>
    /// Shots per second right when the gun starts firing.
    /// </summary>
    [DataField]
    public float MinFireRate = 3f;

    /// <summary>
    /// Shots per second once fully spun up.
    /// </summary>
    [DataField]
    public float MaxFireRate = 10f;

    /// <summary>
    /// Seconds of nonstop fire to go from slowest to fastest.
    /// </summary>
    [DataField]
    public float SpinUpTime = 2f;

    /// <summary>
    /// Seconds to go from fastest back to slowest after firing stops.
    /// </summary>
    [DataField]
    public float WindDownTime = 1.5f;

    /// <summary>
    /// If no shot happened within this many seconds the trigger counts as released.
    /// </summary>
    [DataField]
    public float ReleaseGrace = 0.5f;

    /// <summary>
    /// How spun up the gun is right now, from 0 (slow) to 1 (full speed).
    /// </summary>
    [ViewVariables]
    public float Level;

    /// <summary>
    /// The level that was last pushed into the gun fire rate.
    /// </summary>
    [ViewVariables]
    public float AppliedLevel;

    /// <summary>
    /// When the level was last brought up to date.
    /// </summary>
    [ViewVariables]
    public TimeSpan LastUpdate = TimeSpan.Zero;

    /// <summary>
    /// When the gun last actually fired.
    /// </summary>
    [ViewVariables]
    public TimeSpan LastShot = TimeSpan.Zero;
}
