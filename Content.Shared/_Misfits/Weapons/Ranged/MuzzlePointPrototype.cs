// Misfits - barrel tip positions for gun in-hand sprites, so muzzle flashes come out the end of the barrel.
// The data file is made by Tools/_Misfits/gen_muzzle_points.py, one prototype per RSI folder.
using Robust.Shared.Prototypes;

namespace Content.Shared._Misfits.Weapons.Ranged;

/// <summary>
/// Barrel tip spots for one RSI. The id is the RSI path under Textures, for example
/// Objects/Weapons/Guns/Pistols/mk58.rsi
/// </summary>
[Prototype("muzzlePointTable")]
public sealed partial class MuzzlePointPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    /// In-hand state name to 12 numbers. Four facings in RSI order S N E W, three numbers each
    /// x and y in tiles from sprite centre on screen (+y is up) and dx, the way the barrel points (+1 east, -1 west).
    /// </summary>
    /// <summary>
    /// Gun prototypes that use this sprite, so the server can find the table without seeing sprites.
    /// </summary>
    [DataField("guns")]
    public List<string> Guns = new();

    [DataField("points")]
    public Dictionary<string, List<float>> Points = new();

    // #Cythisiax Added - the plain item sprite, drawn turned toward the mouse while aiming
    /// <summary>
    /// Item sprite state used for the aim pose.
    /// </summary>
    [DataField("iconState")]
    public string? IconState;

    /// <summary>
    /// Five numbers, barrel angle in the art in degrees (0 right, 45 up right), then barrel tip x y and grip x y,
    /// all in tiles from the sprite centre with +y up.
    /// </summary>
    [DataField("icon")]
    public List<float> Icon = new();
}
