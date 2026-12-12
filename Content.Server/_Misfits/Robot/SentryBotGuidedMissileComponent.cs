// #Cythisiax Added - makes a Sentry Bot missile blow up where it was aimed instead of flying on forever

using System.Numerics;
using Robust.Shared.Map;

namespace Content.Server._Misfits.Robot;

/// <summary>
/// Put on a missile when it is fired. Once it has flown as far as the aimed spot it detonates there,
/// even if it never hit anything on the way.
/// </summary>
[RegisterComponent]
public sealed partial class SentryBotGuidedMissileComponent : Component
{
    /// <summary>
    /// The map the missile was fired on.
    /// </summary>
    [ViewVariables]
    public MapId Map;

    /// <summary>
    /// Where the missile left the launcher.
    /// </summary>
    [ViewVariables]
    public Vector2 Start;

    /// <summary>
    /// How far the missile flies before it goes off.
    /// </summary>
    [ViewVariables]
    public float Distance;
}
