// #Cythisiax Added - works out where the sun (or moon at night) is for the map the player is looking at
// the sun shadow overlay reads this every frame, strength eases so it never pops when clouds or weather roll in

using System.Numerics;
using Content.Client.Weather;
using Content.Shared._NC.Clouds;
using Content.Shared.Weather;
using Robust.Client.Graphics;
using Robust.Shared.Map;

namespace Content.Client._Misfits.DayNightCycle;

/// <summary>
/// Snapshot of the sun model for the current frame.
/// </summary>
public readonly struct SunState
{
    /// <summary>False when there is nothing worth drawing (no cycle on the map, night, or fully faded out).</summary>
    public bool Active { get; init; }

    /// <summary>Map this state was worked out for.</summary>
    public MapId Map { get; init; }

    /// <summary>Unit vector in world space pointing toward the sun (x east, y north).</summary>
    public Vector2 SunDir { get; init; }

    /// <summary>Sun height above the horizon in radians.</summary>
    public float Elevation { get; init; }

    /// <summary>Shadow length in tiles per tile of caster height.</summary>
    public float LenPerHeight { get; init; }

    /// <summary>Longest shadow in tiles the shader needs to march.</summary>
    public float MaxReach { get; init; }

    /// <summary>How dark a full shadow is, 0 to 1. Already eased and already reduced by clouds and weather.</summary>
    public float Strength { get; init; }

    public Vector3 ShadowTint { get; init; }
    public Vector3 SunTint { get; init; }

    /// <summary>Penumbra growth per tile of distance.</summary>
    public float Softness { get; init; }
}

public sealed class SunStateSystem : EntitySystem
{
    [Dependency] private readonly IOverlayManager _overlay = default!;
    [Dependency] private readonly IEyeManager _eye = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly DayNightCycleClientSystem _cycle = default!;
    [Dependency] private readonly WeatherSystem _weather = default!;

    // numbers from the shared brief
    private const float SunRise = 0.98f;
    private const float DayLength = 0.70f;
    private const float MaxSunElevation = 62f * MathF.PI / 180f;
    private const float MoonStart = 0.72f;
    private const float MoonLength = 0.23f;
    private const float MoonPeak = 40f * MathF.PI / 180f;
    private const float MoonStrength = 0.12f;
    private const float SunStrength = 0.5f;
    // tallest caster in tiles (walls are 1), a hair extra so the soft tip is not cut off
    private const float MaxHeight = 1.1f;
    private const float MaxShadowReach = 10f;
    private const float Softness = 0.12f;
    private const float EaseRate = 3f;

    private static readonly Vector3 White = new(1f, 1f, 1f);
    private static readonly Vector3 GoldenSun = new(1.0f, 0.86f, 0.68f);
    // these multiply the floor in linear light so they look lighter on screen than the numbers say
    private static readonly Vector3 DayShadow = new(0.45f, 0.5f, 0.62f);
    private static readonly Vector3 GoldenShadow = new(0.38f, 0.4f, 0.6f);
    private static readonly Vector3 MoonShadow = new(0.6f, 0.66f, 0.85f);

    private float _strength;
    private MapId _lastMap = MapId.Nullspace;

    /// <summary>
    /// The sun model for the map the local eye is on. Check <see cref="SunState.Active"/> before using it.
    /// </summary>
    public SunState State { get; private set; }

    public override void Initialize()
    {
        base.Initialize();
        _overlay.AddOverlay(new SunShadowOverlay(this));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<SunShadowOverlay>();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        Refresh(frameTime);
    }

    private void Refresh(float frameTime)
    {
        var mapId = _eye.CurrentMap;
        var mapUid = mapId == MapId.Nullspace ? EntityUid.Invalid : _map.GetMapOrInvalid(mapId);

        if (!mapUid.IsValid() || !_cycle.TryGetCycleTime(mapUid, out var cycle))
        {
            // nothing to draw here, reset so the next map fades in clean
            _strength = 0f;
            _lastMap = mapId;
            State = default;
            return;
        }

        float elevation;
        float baseStrength;
        float shapeT;
        var isMoon = false;

        var d = Wrap01(cycle - SunRise) / DayLength;
        if (d <= 1f)
        {
            shapeT = d;
            elevation = MathF.Sin(MathF.PI * d) * MaxSunElevation;
            baseStrength = SmoothStep(0f, DegToRad(7f), elevation) * SunStrength;
        }
        else
        {
            var m = Wrap01(cycle - MoonStart) / MoonLength;
            if (m <= 1f)
            {
                isMoon = true;
                shapeT = m;
                elevation = MathF.Sin(MathF.PI * m) * MoonPeak;
                baseStrength = SmoothStep(0f, DegToRad(7f), elevation) * MoonStrength;
            }
            else
            {
                shapeT = 0f;
                elevation = 0f;
                baseStrength = 0f;
            }
        }

        // clouds and weather wash the shadows out
        var cloud = 0f;
        if (TryComp<NCCloudLayerComponent>(mapUid, out var cloudLayer))
            cloud = Math.Clamp(cloudLayer.CurrentOpacity, 0f, 1f);

        var weatherPercent = 0f;
        if (TryComp<WeatherComponent>(mapUid, out var weatherComp))
        {
            foreach (var data in weatherComp.Weather.Values)
            {
                weatherPercent = MathF.Max(weatherPercent, _weather.GetPercent(data, mapUid));
            }
        }

        var target = baseStrength * (1f - 0.85f * cloud) * (1f - 0.7f * Math.Clamp(weatherPercent, 0f, 1f));

        // ease toward the target, snap when the eye moves to another map
        if (mapId != _lastMap)
            _strength = target;
        else
            _strength += (target - _strength) * (1f - MathF.Exp(-EaseRate * MathF.Min(frameTime, 0.25f)));

        _lastMap = mapId;

        if (_strength < 0.01f)
        {
            State = default;
            return;
        }

        var angle = MathF.PI * shapeT;
        var dir = new Vector2(MathF.Cos(angle), -0.55f * MathF.Sin(angle));
        dir = dir.LengthSquared() > 0.0001f ? Vector2.Normalize(dir) : Vector2.UnitX;

        var tan = MathF.Tan(elevation);
        var lenPerHeight = Math.Clamp(1f / MathF.Max(tan, 0.0001f), 0.35f, 7f);
        var maxReach = MathF.Min(MaxHeight * lenPerHeight, MaxShadowReach);

        Vector3 sunTint;
        Vector3 shadowTint;
        if (isMoon)
        {
            sunTint = White;
            shadowTint = MoonShadow;
        }
        else
        {
            var golden = 1f - SmoothStep(DegToRad(6f), DegToRad(30f), elevation);
            sunTint = Vector3.Lerp(White, GoldenSun, golden * 0.6f);
            shadowTint = Vector3.Lerp(DayShadow, GoldenShadow, golden);
        }

        State = new SunState
        {
            Active = true,
            Map = mapId,
            SunDir = dir,
            Elevation = elevation,
            LenPerHeight = lenPerHeight,
            MaxReach = maxReach,
            Strength = _strength,
            ShadowTint = shadowTint,
            SunTint = sunTint,
            Softness = Softness,
        };
    }

    private static float Wrap01(float x)
    {
        return x - MathF.Floor(x);
    }

    private static float DegToRad(float deg)
    {
        return deg * MathF.PI / 180f;
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
