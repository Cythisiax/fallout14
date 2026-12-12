// Falling ash and drifting glowing motes drawn with their own shader, same idea as the rain and snow ones.
// Gusts push the whole cloud of particles sideways for a bit and then let it settle back.

using System.Numerics;
using Content.Shared.Weather;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Misfits.Weather;

public sealed partial class ParticulateRenderer
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly ProtoId<ShaderPrototype> ParticulateShader = "Particulate";
    private const float Wrap = 4096f;

    private readonly ShaderInstance _shader;
    private readonly Dictionary<string, ParticulateState> _states = new();

    private sealed class ParticulateState
    {
        public float Fall;
        public float Drift;
        public float CloudDrift;
        public float Wind;
        public TimeSpan Last;
        public float Seed;
    }

    public ParticulateRenderer()
    {
        IoCManager.InjectDependencies(this);
        _shader = _proto.Index(ParticulateShader).InstanceUnique();
    }

    public void Draw(in OverlayDrawArgs args, WeatherPrototype proto, ParticulateLook look, float alpha, Texture mask, Matrix3x2 invMatrix)
    {
        if (args.Viewport.Eye is not { } eye)
            return;

        var now = _timing.RealTime;
        if (!_states.TryGetValue(proto.ID, out var state))
        {
            state = new ParticulateState { Last = now, Seed = _states.Count * 23.7f };
            _states[proto.ID] = state;
        }

        var dt = (float) Math.Clamp((now - state.Last).TotalSeconds, 0, 0.1);
        state.Last = now;

        // gusts shove the particles over and then ease off
        var t = (float) now.TotalSeconds + state.Seed;
        var wave = 0.6f * MathF.Sin(t * 0.13f) + 0.4f * MathF.Sin(t * 0.37f + 1.7f);
        var direction = look.Wind >= 0f ? 1f : -1f;
        var gust = MathF.Max(wave, 0f);
        var targetWind = look.Wind + direction * look.Gust * gust * gust;

        // smoothed so a gust leans into the fall instead of snapping
        state.Wind += (targetWind - state.Wind) * Math.Clamp(dt * 1.2f, 0f, 1f);

        state.Fall = (state.Fall + look.FallSpeed * dt) % Wrap;
        state.Drift = (state.Drift + state.Wind * dt) % Wrap;
        state.CloudDrift = (state.CloudDrift + state.Wind * 0.3f * dt) % Wrap;

        var eyePos = eye.Position.Position;
        var size = args.Viewport.Size;
        var eyePixel = Vector2.Transform(eyePos, invMatrix);
        var pixelsPerTile = EyeManager.PixelsPerMeter * args.Viewport.RenderScale.X / eye.Zoom.X;

        _shader.SetParameter("MASK_TEXTURE", mask);
        _shader.SetParameter("eyePos", eyePos);
        _shader.SetParameter("eyePixel", new Vector2(eyePixel.X, size.Y - eyePixel.Y));
        _shader.SetParameter("pixelsPerTile", pixelsPerTile);
        _shader.SetParameter("intensity", alpha);
        _shader.SetParameter("fall", state.Fall);
        _shader.SetParameter("drift", state.Drift);
        _shader.SetParameter("cloudDrift", state.CloudDrift);
        _shader.SetParameter("density", look.Density);
        _shader.SetParameter("particleSize", look.Size);
        _shader.SetParameter("swirl", look.Swirl);
        _shader.SetParameter("haze", look.Haze);
        _shader.SetParameter("glow", look.Glow);
        _shader.SetParameter("flicker", look.Flicker);
        _shader.SetParameter("motes", look.Motes ? 1f : 0f);
        _shader.SetParameter("embers", look.Embers);
        _shader.SetParameter("billow", look.Billow);
        _shader.SetParameter("emberColor", new Vector3(look.EmberColor.R, look.EmberColor.G, look.EmberColor.B));
        _shader.SetParameter("particleColor", new Vector3(look.ParticleColor.R, look.ParticleColor.G, look.ParticleColor.B));
        _shader.SetParameter("glowColor", new Vector3(look.GlowColor.R, look.GlowColor.G, look.GlowColor.B));
        _shader.SetParameter("hazeColor", new Vector3(look.HazeColor.R, look.HazeColor.G, look.HazeColor.B));
        _shader.SetParameter("clearRadius", proto.VisibilityClearRadius);
        _shader.SetParameter("clearBuffer", proto.VisibilityClearBuffer);

        var handle = args.WorldHandle;
        handle.SetTransform(Matrix3x2.Identity);
        handle.UseShader(_shader);
        handle.DrawRect(args.WorldBounds, Color.White);
        handle.UseShader(null);
    }
}
