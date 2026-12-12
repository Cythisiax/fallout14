// How an ash or glowing mote weather looks, used by Fallout and radioactive particles.
// Ash is grey flakes tumbling down and motes are small bright specks drifting sideways.

namespace Content.Shared.Weather;

public sealed partial class WeatherPrototype
{
    [ViewVariables(VVAccess.ReadWrite), DataField]
    public ParticulateLook? Particulate;
}

[DataDefinition]
public sealed partial class ParticulateLook
{
    // true draws glowing motes, false draws falling ash
    [DataField]
    public bool Motes;

    [DataField]
    public float Density = 0.4f;

    [DataField]
    public float Size = 1f;

    [DataField]
    public float FallSpeed = 0.8f;

    [DataField]
    public float Wind = 0.5f;

    [DataField]
    public float Gust = 0.5f;

    // how much the motes wander in slow loops, 0 to 1
    [DataField]
    public float Swirl = 0.5f;

    [DataField]
    public float Haze = 0.3f;

    // 0 to 1, ember glow on ash and halo strength on motes
    [DataField]
    public float Glow = 0.5f;

    // 0 to 1, how much embers and motes flicker
    [DataField]
    public float Flicker = 0.5f;

    // 0 to 1, share of ash flakes that are hot glowing embers that cool to grey as they fall
    [DataField]
    public float Embers;

    // 0 to 1, big slow rolling soot clouds on top of the flat haze
    [DataField]
    public float Billow;

    [DataField]
    public Color ParticleColor = new(0.55f, 0.5f, 0.44f);

    [DataField]
    public Color GlowColor = new(0.55f, 0.85f, 0.25f);

    [DataField]
    public Color HazeColor = new(0.45f, 0.4f, 0.28f);

    // colour of a fresh hot ember
    [DataField]
    public Color EmberColor = new(1f, 0.478f, 0.165f);
}
