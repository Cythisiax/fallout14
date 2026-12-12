// #Cythisiax Added - Marks a map entity as a side map so the side map system can pause and wake it.
namespace Content.Server._Misfits.Train;

/// <summary>
/// Put on the map entity of a loaded side map. Tracks when someone was last there.
/// </summary>
[RegisterComponent]
public sealed partial class SideMapComponent : Component
{
    [ViewVariables]
    public string Prototype = string.Empty;

    [ViewVariables(VVAccess.ReadWrite)]
    public bool PauseWhenEmpty = true;

    [ViewVariables(VVAccess.ReadWrite)]
    public TimeSpan Grace = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Last time a player or a train was on the map. Kept as plain game time on purpose, it should not
    /// shift while the map is paused.
    /// </summary>
    [ViewVariables]
    public TimeSpan LastBusy;
}
