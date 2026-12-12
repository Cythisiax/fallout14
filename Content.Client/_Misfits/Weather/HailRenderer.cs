// Hail drawn with its own shader, same idea as the rain one but with hard ice stones.
// Stones fall fast and nearly straight, hit the ground, bounce and skitter off.
// Gusts lean the whole fall over a little and then let it settle back.

using System.Numerics;
using Content.Shared.Weather;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Misfits.Weather;

public sealed partial class HailRenderer
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly ProtoId<ShaderPrototype> HailShader = "Hail";
    private const float Wrap = 8192f;

    private readonly ShaderInstance _shader;
    private readonly Dictionary<string, HailState> _states = new();

    private sealed class HailState
    {
        public float Fall;
        public float HazeDrift;
        public float Slant;
        public TimeSpan Last;
        public float Seed;
    }

    public HailRenderer()
    {
        IoCManager.InjectDependencies(this);
        _shader = _proto.Index(HailShader).InstanceUnique();
    }

    public void Draw(in OverlayDrawArgs args, WeatherPrototype proto, HailLook look, float alpha, Texture mask, Matrix3x2 invMatrix)
    {
        if (args.Viewport.Eye is not { } eye)
            return;

        var now = _timing.RealTime;
        if (!_states.TryGetValue(proto.ID, out var state))
        {
            state = new HailState { Last = now, Seed = _states.Count * 19.1f };
            _states[proto.ID] = state;
        }

        var dt = (float) Math.Clamp((now - state.Last).TotalSeconds, 0, 0.1);
        state.Last = now;

        // gusts lean the stones over and then ease off
        var t = (float) now.TotalSeconds + state.Seed;
        var wave = 0.6f * MathF.Sin(t * 0.19f) + 0.4f * MathF.Sin(t * 0.47f + 0.9f);
        var direction = look.Wind >= 0f ? 1f : -1f;
        var gust = MathF.Max(wave, 0f);
        var wind = look.Wind + direction * look.Gust * gust * gust;

        var fallSpeed = MathF.Max(look.FallSpeed, 0.5f);
        var targetSlant = wind / fallSpeed;
        state.Slant += (targetSlant - state.Slant) * Math.Clamp(dt * 1.5f, 0f, 1f);

        state.Fall = (state.Fall + fallSpeed * dt) % Wrap;
        state.HazeDrift = (state.HazeDrift + wind * 0.3f * dt) % Wrap;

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
        _shader.SetParameter("slant", state.Slant);
        _shader.SetParameter("hazeDrift", state.HazeDrift);
        _shader.SetParameter("density", look.Density);
        _shader.SetParameter("stoneSize", look.StoneSize);
        _shader.SetParameter("bounce", look.Bounce);
        _shader.SetParameter("haze", look.Haze);
        _shader.SetParameter("flash", RainLightning.Flash(_timing.CurTime, look.Flash));
        _shader.SetParameter("stoneColor", new Vector3(look.StoneColor.R, look.StoneColor.G, look.StoneColor.B));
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
