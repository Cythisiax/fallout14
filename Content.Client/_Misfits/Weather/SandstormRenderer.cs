// Blowing sand and dust drawn with its own shader, same idea as the ash one.
// Gusts make the sand rush harder for a bit and then ease back to the normal wind.

using System.Numerics;
using Content.Shared.Weather;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Misfits.Weather;

public sealed partial class SandstormRenderer
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly ProtoId<ShaderPrototype> SandstormShader = "Sandstorm";
    private const float Wrap = 4096f;

    private readonly ShaderInstance _shader;
    private readonly Dictionary<string, SandstormState> _states = new();

    private sealed class SandstormState
    {
        public float Drift;
        public float StreamDrift;
        public float CloudDrift;
        public float Wind;
        public float Gust;
        public TimeSpan Last;
        public float Seed;
    }

    public SandstormRenderer()
    {
        IoCManager.InjectDependencies(this);
        _shader = _proto.Index(SandstormShader).InstanceUnique();
    }

    public void Draw(in OverlayDrawArgs args, WeatherPrototype proto, SandstormLook look, float alpha, Texture mask, Matrix3x2 invMatrix)
    {
        if (args.Viewport.Eye is not { } eye)
            return;

        var now = _timing.RealTime;
        if (!_states.TryGetValue(proto.ID, out var state))
        {
            state = new SandstormState { Last = now, Seed = _states.Count * 31.3f };
            _states[proto.ID] = state;
        }

        var dt = (float) Math.Clamp((now - state.Last).TotalSeconds, 0, 0.1);
        state.Last = now;

        // gusts shove the sand harder and then ease off
        var t = (float) now.TotalSeconds + state.Seed;
        var wave = 0.6f * MathF.Sin(t * 0.13f) + 0.4f * MathF.Sin(t * 0.37f + 1.7f);
        var direction = look.Wind >= 0f ? 1f : -1f;
        var gust = MathF.Max(wave, 0f);
        var targetWind = look.Wind + direction * look.Gust * gust * gust;

        // smoothed so a gust leans in instead of snapping
        state.Wind += (targetWind - state.Wind) * Math.Clamp(dt * 1.2f, 0f, 1f);
        state.Gust += (gust * gust - state.Gust) * Math.Clamp(dt * 1.2f, 0f, 1f);

        // the shader already flips for direction so the travel here only ever counts up
        state.Drift = (state.Drift + MathF.Abs(state.Wind) * dt) % Wrap;
        state.StreamDrift = (state.StreamDrift + MathF.Abs(state.Wind) * 1.8f * dt) % Wrap;
        state.CloudDrift = (state.CloudDrift + MathF.Abs(state.Wind) * 0.35f * dt) % Wrap;

        var eyePos = eye.Position.Position;
        var size = args.Viewport.Size;
        var eyePixel = Vector2.Transform(eyePos, invMatrix);
        var pixelsPerTile = EyeManager.PixelsPerMeter * args.Viewport.RenderScale.X / eye.Zoom.X;

        _shader.SetParameter("MASK_TEXTURE", mask);
        _shader.SetParameter("eyePos", eyePos);
        _shader.SetParameter("eyePixel", new Vector2(eyePixel.X, size.Y - eyePixel.Y));
        _shader.SetParameter("pixelsPerTile", pixelsPerTile);
        _shader.SetParameter("intensity", alpha);
        _shader.SetParameter("drift", state.Drift);
        _shader.SetParameter("streamDrift", state.StreamDrift);
        _shader.SetParameter("cloudDrift", state.CloudDrift);
        _shader.SetParameter("windDir", direction);
        _shader.SetParameter("gustNow", Math.Clamp(state.Gust, 0f, 1f));
        _shader.SetParameter("density", look.Density);
        _shader.SetParameter("grainSize", look.GrainSize);
        _shader.SetParameter("haze", look.Haze);
        _shader.SetParameter("wall", look.Wall);
        _shader.SetParameter("sandColor", new Vector3(look.SandColor.R, look.SandColor.G, look.SandColor.B));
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
