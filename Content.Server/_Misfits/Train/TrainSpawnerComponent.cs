// #Cythisiax Added - Wendover train. Marker that loads the train car once the round is going.
using Robust.Shared.Audio;
using Robust.Shared.Utility;

namespace Content.Server._Misfits.Train;

/// <summary>
/// Put this on the first marker of a route. A little after the round starts it loads the train car
/// on top of itself and sends it down the route.
/// The marker also needs a TrainWaypointComponent so it counts as the first stop.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class TrainSpawnerComponent : Component
{
    /// <summary>
    /// The train car map file to load.
    /// </summary>
    [DataField]
    public ResPath GridPath = new("/Maps/Misfits/Train/wendover_train.yml");

    /// <summary>
    /// Top speed of the train, in tiles per second. A normal brahdo runs at 5.
    /// </summary>
    [DataField]
    public float Speed = 10f;

    /// <summary>
    /// How fast it picks up speed after leaving a stop, in tiles per second gained each second.
    /// </summary>
    [DataField]
    public float Acceleration = 1f;

    /// <summary>
    /// How many tiles out from a stop the train starts slowing down.
    /// </summary>
    [DataField]
    public float BrakeDistance = 50f;

    /// <summary>
    /// Slowest it ever crawls while moving, so it never stalls just short of a stop.
    /// </summary>
    [DataField]
    public float MinSpeed = 0.75f;

    /// <summary>
    /// Which tile of the train car gets lined up on top of each marker.
    /// For the 20 by 4 car this is tile 10 of the upper inside row. Put the marker on the north track row
    /// and the inside sits on both track rows with the walls on the platform edges.
    /// </summary>
    [DataField]
    public Vector2i AnchorTile = new(10, 2);

    /// <summary>
    /// How long after the round starts before the train shows up.
    /// </summary>
    [DataField]
    public TimeSpan StartDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Horn played on the train every time it pulls away from a stop.
    /// </summary>
    [DataField]
    public SoundSpecifier? DepartSound;

    /// <summary>
    /// If true the train runs the route as a one way loop. After the last marker it jumps back to the first
    /// one and keeps going the same way. If false it turns round at each end of the line.
    /// </summary>
    [DataField]
    public bool Loop;

    /// <summary>
    /// When the train should be loaded. Empty once it has been.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan? SpawnAt;

    /// <summary>
    /// The train this marker made, if it is still around.
    /// </summary>
    [ViewVariables]
    public EntityUid? Train;
}
