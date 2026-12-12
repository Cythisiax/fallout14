// #Cythisiax Added - marks a flamer projectile as one bead of a flame stream
// the client hides its sprite and draws every bead from one shooter as a single flowing jet of fire

namespace Content.Shared._Misfits.Weapons.Ranged.Flamer;

[RegisterComponent]
public sealed partial class FlameStreamParticleComponent : Component
{
    /// <summary>
    /// How fat the stream gets, 1 is a normal flamer.
    /// </summary>
    [DataField]
    public float Width = 1f;

    /// <summary>
    /// Colour set for the flames, fire, green or blue.
    /// </summary>
    [DataField]
    public string Palette = "fire";
}
