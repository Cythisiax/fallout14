// #Cythisiax Added - Floor cover for the train car so the ground under it doesn't show through.
using Robust.Shared.GameStates;

namespace Content.Shared._Misfits.Train;

/// <summary>
/// A plain floor picture laid over each train tile. Tiles of every grid get drawn before any entity,
/// so rails, junk and blood on the ground used to show on top of the train floor. This picture is an entity,
/// and the client pushes it to the top of the floor object layer so it hides all that.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class TrainFloorCoverComponent : Component
{
}
