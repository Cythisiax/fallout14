// #Cythisiax Added - Wendover train. Where the train docks after the round ends, the free for all station.
namespace Content.Server._Misfits.Train;

/// <summary>
/// Put this marker on the track at the end of round station. When the round end screen pops up,
/// every train on the same route jumps here with everyone on board and stays parked for good.
/// The marker tile lines up with the same train car tile as a normal route marker does.
/// </summary>
[RegisterComponent]
public sealed partial class TrainRoundEndDestinationComponent : Component
{
    /// <summary>
    /// Which route's trains come here.
    /// </summary>
    [DataField]
    public string Route = "Wendover";

    /// <summary>
    /// Region name shown to the riders when they arrive.
    /// </summary>
    [DataField]
    public LocId? Region;
}
