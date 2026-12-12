// #Cythisiax Added - Wendover train. A marker the train drives to, in order.
using Robust.Shared.Audio;

namespace Content.Server._Misfits.Train;

/// <summary>
/// One stop on a train route. Mappers drop these on the track and number them with Order.
/// The train drives from one to the next and then turns back at either end.
/// If the next marker is on a different map, or Jump is on, the train just pops over there instead of driving.
/// That is how it gets through the tunnel to another map.
/// </summary>
[RegisterComponent]
public sealed partial class TrainWaypointComponent : Component
{
    /// <summary>
    /// Which route this marker belongs to. Only markers with the same route name are used together.
    /// </summary>
    [DataField]
    public string Route = "Wendover";

    /// <summary>
    /// Where this marker sits in the route. Lower numbers come first. Gaps are fine.
    /// </summary>
    [DataField]
    public int Order;

    /// <summary>
    /// How long the train waits here before moving on. Zero means it rolls straight through.
    /// </summary>
    [DataField]
    public TimeSpan Dwell = TimeSpan.Zero;

    /// <summary>
    /// When on, the train pops straight to this marker instead of driving to it.
    /// </summary>
    [DataField]
    public bool Jump;

    /// <summary>
    /// Played on the train when it gets here, if set.
    /// </summary>
    [DataField]
    public SoundSpecifier? ArriveSound;

    /// <summary>
    /// Region name shown to everyone on board when the train jumps here, like the warp points do.
    /// </summary>
    [DataField]
    public LocId? Region;

    /// <summary>
    /// When the train gets here on its way back, it parks for good instead of carrying on.
    /// It only leaves again when the round is about to end. Used for the Wendover station.
    /// </summary>
    [DataField]
    public bool HoldOnReturn;

    /// <summary>
    /// The spot the train drives to just before the round ends. It times its trip so it gets here
    /// right as the round ends, then jumps to the end of round station. Used for the west bridge.
    /// </summary>
    [DataField]
    public bool RoundEndLaunch;
}
