// #Cythisiax Added - faction badge drawn on top of a faction robot's sprite
using System.Numerics;
using Robust.Shared.GameStates;

namespace Content.Shared._Misfits.RobotSlots;

/// <summary>
/// Draws a small faction badge as an extra layer on top of a robot body.
/// The server sets it and the client turns it into a sprite layer.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)] // #Cythisiax Fixed - client redraws the badge after each state update
public sealed partial class RobotFactionMarkComponent : Component
{
    /// <summary>
    /// Sprite file of the badge, like /Textures/_Misfits/Mobs/Silicon/robot_faction_marks.rsi
    /// </summary>
    [DataField, AutoNetworkedField]
    public string? Rsi;

    /// <summary>
    /// Which badge in that sprite file.
    /// </summary>
    [DataField, AutoNetworkedField]
    public string? State;

    /// <summary>
    /// Nudge from the middle of the sprite, in tiles, so the badge lands on the chassis.
    /// </summary>
    [DataField, AutoNetworkedField]
    public Vector2 Offset = Vector2.Zero;
}
