// #Cythisiax Added - draws ballistic muzzle flashes with a shader instead of a blurry sprite
// the gun system tells us where the barrel tip is and which way it points, we keep a short list of live flashes and draw them

using System.Numerics;
using Content.Shared._Misfits.Weapons.Ranged;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Color = Robust.Shared.Maths.Color;

namespace Content.Client._Misfits.Weapons.Ranged;

public sealed class MuzzleFlashOverlaySystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private IGameTiming _timing = default!;

    // never keep more than this many alive, the oldest one gets dropped
    private const int MaxFlashes = 64;

    private readonly List<MuzzleFlash> _flashes = new();
    private MuzzleFlashOverlay? _drawer;
    private readonly System.Random _rand = new();

    public override void Initialize()
    {
        base.Initialize();
        _drawer = new MuzzleFlashOverlay(_flashes, _timing);
        _overlay.AddOverlay(_drawer);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<MuzzleFlashOverlay>();
        _drawer = null;
        _flashes.Clear();
    }

    /// <summary>
    /// Starts a flash at the barrel tip. Direction is a world angle where 0 points east.
    /// </summary>
    public void Spawn(MapCoordinates origin, Angle direction, MuzzleFlashLookComponent look, float scale = 1f)
    {
        if (origin.MapId == MapId.Nullspace)
            return;

        if (_flashes.Count >= MaxFlashes)
            _flashes.RemoveAt(0);

        scale = Math.Clamp(scale, 0.1f, 5f);

        // smoke only lingers if there is any
        var life = look.FlashTime;
        if (look.Smoke > 0.01f)
            life = MathF.Max(life, look.SmokeTime);

        var now = (float) _timing.RealTime.TotalSeconds;
        _flashes.Add(new MuzzleFlash
        {
            Map = origin.MapId,
            Position = origin.Position,
            Direction = direction,
            Look = look,
            Scale = scale,
            Seed = _rand.NextSingle() * 100f,
            Start = now,
            End = now + life,
        });
    }
}

internal sealed class MuzzleFlash
{
    public MapId Map;
    public Vector2 Position;
    public Angle Direction;
    public MuzzleFlashLookComponent Look = default!;
    public float Scale;
    public float Seed;
    public float Start;
    public float End;
}

internal sealed class MuzzleFlashOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> FlashShader = "MuzzleFlash";

    private readonly List<MuzzleFlash> _flashes;
    private readonly IGameTiming _timing;
    private readonly IPrototypeManager _proto;

    // one shader copy per flash drawn this frame so each keeps its own numbers
    private readonly List<ShaderInstance> _shaders = new();

    // drawn under the fov so a flash behind a wall you can't see stays hidden
    // it comes after the entities so lighting doesn't dim it and it still glows in the dark
    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    public MuzzleFlashOverlay(List<MuzzleFlash> flashes, IGameTiming timing)
    {
        _flashes = flashes;
        _timing = timing;
        _proto = IoCManager.Resolve<IPrototypeManager>();
        ZIndex = 100;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var now = (float) _timing.RealTime.TotalSeconds;

        // throw out the ones that are finished
        _flashes.RemoveAll(f => now >= f.End);

        if (_flashes.Count == 0)
            return;

        var handle = args.WorldHandle;
        var used = 0;

        foreach (var flash in _flashes)
        {
            if (flash.Map != args.MapId)
                continue;

            var look = flash.Look;
            var scale = flash.Scale;
            var age = now - flash.Start;
            if (age < 0f)
                continue;

            // room for the flame, the sparks and the smoke
            var reach = look.Length * scale;
            var smokeMax = 0.45f * scale;
            var xMin = -smokeMax - 0.1f;
            var xMax = reach * 1.3f + smokeMax + 0.2f;
            var halfH = MathF.Max(reach * 0.95f, smokeMax * 1.4f) + 0.2f;
            var size = new Vector2(xMax - xMin, halfH * 2f);

            // skip it when it's off screen
            var cull = Box2.CenteredAround(flash.Position, new Vector2(size.X * 2f, size.X * 2f));
            if (!args.WorldAABB.Intersects(cull))
                continue;

            while (_shaders.Count <= used)
                _shaders.Add(_proto.Index(FlashShader).InstanceUnique());

            var shader = _shaders[used];
            used++;

            var sin = (float) Math.Sin(flash.Direction.Theta);
            var cos = (float) Math.Cos(flash.Direction.Theta);

            shader.SetParameter("quadMin", new Vector2(xMin, -halfH));
            shader.SetParameter("quadSize", size);
            // screen up written in the flash's own frame
            shader.SetParameter("upLocal", new Vector2(sin, cos));
            shader.SetParameter("age", age);
            shader.SetParameter("seed", flash.Seed);
            shader.SetParameter("flashTime", look.FlashTime);
            shader.SetParameter("smokeTime", MathF.Max(look.SmokeTime, 0.01f));
            shader.SetParameter("len", reach);
            shader.SetParameter("wid", look.Width * scale);
            shader.SetParameter("scale", scale);
            shader.SetParameter("sparks", (float) Math.Clamp(look.Sparks, 0, 6));
            shader.SetParameter("smoke", Math.Clamp(look.Smoke, 0f, 1f));
            shader.SetParameter("coreColor", new Vector3(look.CoreColor.R, look.CoreColor.G, look.CoreColor.B));
            shader.SetParameter("flameColor", new Vector3(look.FlameColor.R, look.FlameColor.G, look.FlameColor.B));
            shader.SetParameter("smokeColor", new Vector3(look.SmokeColor.R, look.SmokeColor.G, look.SmokeColor.B));

            handle.SetTransform(flash.Position, flash.Direction);
            handle.UseShader(shader);
            handle.DrawRect(new Box2(xMin, -halfH, xMax, halfH), Color.White);
        }

        handle.UseShader(null);
        handle.SetTransform(Matrix3x2.Identity);
    }
}
