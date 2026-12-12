// #Cythisiax Added - describes how a ballistic muzzle flash looks, it only sits on the flash effect prototypes
// the client reads these numbers and draws the flash with a shader instead of a sprite

using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.Shared._Misfits.Weapons.Ranged;

[RegisterComponent]
public sealed partial class MuzzleFlashLookComponent : Component
{
    /// <summary>
    /// How long the flame lasts in seconds, a quick white pop then it goes orange and dies.
    /// </summary>
    [DataField]
    public float FlashTime = 0.07f;

    /// <summary>
    /// How long the little smoke puff hangs around in seconds.
    /// </summary>
    [DataField]
    public float SmokeTime = 0.6f;

    /// <summary>
    /// How far the flame shoots out in tiles.
    /// </summary>
    [DataField]
    public float Length = 0.9f;

    /// <summary>
    /// How wide the flame is at its fattest in tiles.
    /// </summary>
    [DataField]
    public float Width = 0.4f;

    /// <summary>
    /// The hot white yellow middle of the flash.
    /// </summary>
    [DataField]
    public Color CoreColor = new(1f, 0.97f, 0.75f);

    /// <summary>
    /// The orange outer flame.
    /// </summary>
    [DataField]
    public Color FlameColor = new(1f, 0.6f, 0.15f);

    /// <summary>
    /// How many spark streaks fly off, 0 to 6.
    /// </summary>
    [DataField]
    public int Sparks = 3;

    /// <summary>
    /// How thick the smoke is, 0 for none and 1 for full.
    /// </summary>
    [DataField]
    public float Smoke = 0.6f;

    /// <summary>
    /// Colour of the smoke puff.
    /// </summary>
    [DataField]
    public Color SmokeColor = new(0.62f, 0.62f, 0.6f);

    /// <summary>
    /// Tint for a light that goes with the flash, not drawn by the overlay yet.
    /// </summary>
    [DataField]
    public Color LightTint = new(1f, 0.7f, 0.3f);
}
