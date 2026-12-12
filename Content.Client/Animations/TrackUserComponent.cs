using System.Numerics;

namespace Content.Client.Animations;

/// <summary>
/// Entities with this component tracks the user's world position every frame.
/// </summary>
[RegisterComponent]
public sealed partial class TrackUserComponent : Component
{
    public EntityUid? User;

    /// <summary>
    /// Offset in the direction of the entity's rotation.
    /// </summary>
    public Vector2 Offset = Vector2.Zero;

    // #Cythisiax Added - plain world space offset so muzzle flashes can sit at the barrel tip while following the shooter
    /// <summary>
    /// Offset in plain world space, added on top of <see cref="Offset"/> when set.
    /// </summary>
    public Vector2 WorldOffset = Vector2.Zero;
}
