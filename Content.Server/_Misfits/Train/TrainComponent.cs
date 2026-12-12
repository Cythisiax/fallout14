// #Cythisiax Added - Wendover train. Lives on the train car grid and keeps track of where it is going.
using Robust.Shared.Audio;

namespace Content.Server._Misfits.Train;

/// <summary>
/// Added to the train car grid when it gets loaded. Holds where it is headed, whether it is waiting
/// at a stop, and where it is in the round end plan.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class TrainComponent : Component
{
    [ViewVariables]
    public string Route = "Wendover";

    /// <summary>
    /// Top speed in tiles per second.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite)]
    public float Speed = 10f;

    /// <summary>
    /// How fast it picks up speed after leaving a stop, in tiles per second gained each second.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite)]
    public float Acceleration = 1f;

    /// <summary>
    /// How many tiles out from a stop the train starts slowing down.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite)]
    public float BrakeDistance = 50f;

    /// <summary>
    /// Slowest it ever crawls while moving, so it never stalls just short of a stop.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite)]
    public float MinSpeed = 0.75f;

    /// <summary>
    /// How fast it is going right now.
    /// </summary>
    [ViewVariables]
    public float CurrentSpeed;

    [ViewVariables]
    public Vector2i AnchorTile = new(10, 2);

    [ViewVariables]
    public SoundSpecifier? DepartSound;

    /// <summary>
    /// The marker the train is driving to, or sitting at while it waits.
    /// </summary>
    [ViewVariables]
    public EntityUid? Target;

    /// <summary>
    /// One means heading up the route, minus one means heading back down it.
    /// </summary>
    [ViewVariables]
    public int Direction = 1;

    /// <summary>
    /// Set while the train is parked at a stop. When the time is up it leaves.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite), AutoPausedField]
    public TimeSpan? DwellUntil;

    /// <summary>
    /// Parked at the station on the way back. It sits there until the round end countdown says it is time to go.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite)]
    public bool Holding;

    /// <summary>
    /// Driving to, or parked at, the round end launch spot, waiting for the round to end.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite)]
    public bool Launching;

    /// <summary>
    /// The train made it to the end of round station. It never moves again.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite)]
    public bool Finished;

    /// <summary>
    /// While the riders' screens are black, this is where the train is about to pop to.
    /// </summary>
    [ViewVariables]
    public EntityUid? JumpTarget;

    /// <summary>
    /// When the jump happens, a moment after the screens go black.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan? JumpAt;

    /// <summary>
    /// Region name to show once the jump lands.
    /// </summary>
    [ViewVariables]
    public LocId? JumpRegion;

    /// <summary>
    /// True when the pending jump is the round end one, so the train stops for good afterwards.
    /// </summary>
    [ViewVariables]
    public bool JumpFinishes;

    /// <summary>
    /// Runs the route as a one way loop instead of turning round at the ends.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite)]
    public bool Loop;

    /// <summary>
    /// The train has been round the loop at least once, so the next stop that says hold on return parks it.
    /// </summary>
    [ViewVariables(VVAccess.ReadWrite)]
    public bool HeadingHome;

    /// <summary>
    /// The round ended while the train was mid jump. It heads to the end of round station once it lands.
    /// </summary>
    [ViewVariables]
    public bool RoundEndPending;

    /// <summary>
    /// Next time a parked or launching train looks at the round end countdown.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan NextLaunchCheck;
}
