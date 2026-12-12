// How a sandstorm looks, used by the sand weathers.
// Grains and dust streaks blow sideways across the screen and a brown haze hangs over everything.

namespace Content.Shared.Weather;

public sealed partial class WeatherPrototype
{
    [ViewVariables(VVAccess.ReadWrite), DataField]
    public SandstormLook? Sandstorm;
}

[DataDefinition]
public sealed partial class SandstormLook
{
    [DataField]
    public float Density = 0.5f;

    [DataField]
    public float GrainSize = 1f;

    // tiles per second, negative blows left
    [DataField]
    public float Wind = 2.5f;

    [DataField]
    public float Gust = 1.5f;

    [DataField]
    public float Haze = 0.5f;

    // 0 to 1, how much of a solid wall of dust rolls through
    [DataField]
    public float Wall;

    [DataField]
    public Color SandColor = new(0.78f, 0.6f, 0.36f);

    [DataField]
    public Color HazeColor = new(0.5f, 0.38f, 0.24f);
}
