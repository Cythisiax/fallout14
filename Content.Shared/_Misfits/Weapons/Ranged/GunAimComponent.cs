// #Cythisiax Added - where someone is pointing their gun, sent around so everyone sees the gun follow the aim

using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Misfits.Weapons.Ranged;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class GunAimComponent : Component
{
    /// <summary>
    /// World angle from the holder toward the mouse, 0 points east.
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public Angle Aim;

    /// <summary>
    /// True while they're in combat mode with a gun out.
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public bool Active;

    // server only, stops a client spamming aim updates
    [ViewVariables]
    public TimeSpan NextAccept;
}

/// <summary>
/// Client tells the server where it's aiming, sent a few times a second at most.
/// </summary>
[Serializable, NetSerializable]
public sealed class RequestGunAimEvent : EntityEventArgs
{
    public Angle Aim;
    public bool Active;
}
