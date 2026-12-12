// #Cythisiax Added - Side maps like the Glowing Sea and War Zone that load next to a game map at round start.
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._Misfits.Train;

/// <summary>
/// A map that gets loaded on its own at round start next to the main game map, without becoming part of the station.
/// The train and warps reach it. It naps (pauses) whenever nobody is on it so it costs nothing.
/// </summary>
[Prototype("sideMap")]
public sealed partial class SideMapPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    /// The map file to load.
    /// </summary>
    [DataField(required: true)]
    public ResPath Path;

    /// <summary>
    /// Game map ids this side map goes with. It only loads when one of these is the round's map.
    /// </summary>
    [DataField(required: true)]
    public List<string> GameMaps = new();

    /// <summary>
    /// Whether to pause the map while nobody is on it.
    /// </summary>
    [DataField]
    public bool PauseWhenEmpty = true;

    /// <summary>
    /// How long the map stays awake after the last player or train leaves.
    /// </summary>
    [DataField]
    public TimeSpan Grace = TimeSpan.FromSeconds(30);
}
