// How a hail weather looks, hard white blue ice stones that fall fast, bounce off the ground and skitter away.
// Used by the Hail weather and drawn with its own shader.

namespace Content.Shared.Weather;

public sealed partial class WeatherPrototype
{
    [ViewVariables(VVAccess.ReadWrite), DataField]
    public HailLook? Hail;
}

[DataDefinition]
public sealed partial class HailLook
{
    // how many stones are falling, 0 to 1
    [DataField]
    public float Density = 0.5f;

    // size of a normal stone in art pixels, far ones draw smaller and near ones bigger
    [DataField]
    public float StoneSize = 2f;

    [DataField]
    public float FallSpeed = 13f;

    // sideways push, hail stays nearly straight so keep this small
    [DataField]
    public float Wind = 0.5f;

    [DataField]
    public float Gust = 0.4f;

    // 0 to 1, how much the stones bounce and skitter after they land
    [DataField]
    public float Bounce = 0.7f;

    [DataField]
    public float Haze = 0.12f;

    // average lightning strikes per minute, 0 is no lightning
    [DataField]
    public float Flash;

    [DataField]
    public Color StoneColor = new(0.81f, 0.89f, 0.96f);

    [DataField]
    public Color HazeColor = new(0.54f, 0.59f, 0.64f);
}
