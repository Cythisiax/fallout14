// #Cythisiax Added - draws a real shader blast (fireball, shock ring, sparks, smoke plume) when something explodes
// we wait for the explosion entity to get its epicenter from the server then start one blast and keep a short list of live ones

using System.Numerics;
using Content.Shared.Explosion.Components;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Color = Robust.Shared.Maths.Color;

namespace Content.Client._Misfits.Effects;

public sealed class ExplosionBlastOverlaySystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private IGameTiming _timing = default!;

    // never keep more than this many alive, the oldest one gets dropped
    private const int MaxBlasts = 12;

    // explosions we already made a blast for, so each one only goes off once
    private readonly HashSet<EntityUid> _seen = new();
    private readonly HashSet<EntityUid> _alive = new();

    private readonly List<ExplosionBlast> _blasts = new();
    private ExplosionBlastOverlay? _drawer;
    private readonly System.Random _rand = new();

    public override void Initialize()
    {
        base.Initialize();
        // no event subscription here, the explosion overlay system already owns the init event
        // and two systems on the same component event crashes the client, so we just look each frame
        _drawer = new ExplosionBlastOverlay(_blasts, _timing);
        _overlay.AddOverlay(_drawer);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<ExplosionBlastOverlay>();
        _drawer = null;
        _blasts.Clear();
        _seen.Clear();
        _alive.Clear();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        _alive.Clear();
        var query = EntityQueryEnumerator<ExplosionVisualsComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            _alive.Add(uid);

            // still waiting for the server data to land, or already done
            if (comp.Epicenter.MapId == MapId.Nullspace || _seen.Contains(uid))
                continue;

            _seen.Add(uid);
            StartBlast(comp);
        }

        // forget explosions that are gone
        _seen.IntersectWith(_alive);
    }

    private void StartBlast(ExplosionVisualsComponent comp)
    {
        var tiles = 0f;
        foreach (var grid in comp.Tiles.Values)
        {
            foreach (var list in grid.Values)
            {
                tiles += list.Count;
            }
        }

        if (comp.SpaceTiles != null)
        {
            var size = MathF.Max(1f, comp.SpaceTileSize);
            foreach (var list in comp.SpaceTiles.Values)
            {
                tiles += list.Count * size * size;
            }
        }

        // area to radius, with a floor and a ceiling so tiny and huge ones still look sane
        var radius = MathF.Sqrt(MathF.Max(tiles, 1f) / MathF.PI);
        radius = Math.Clamp(radius, 1.2f, 8f);

        // bigger blasts last longer, the smoke hangs around for a good few seconds
        var life = 5f + 3f * Math.Clamp((radius - 1.2f) / 6.8f, 0f, 1f);

        if (_blasts.Count >= MaxBlasts)
            _blasts.RemoveAt(0);

        var now = (float) _timing.RealTime.TotalSeconds;
        _blasts.Add(new ExplosionBlast
        {
            Map = comp.Epicenter.MapId,
            Position = comp.Epicenter.Position,
            Radius = radius,
            Seed = _rand.NextSingle() * 100f,
            Life = life,
            Start = now,
            End = now + life,
        });
    }
}

internal sealed class ExplosionBlast
{
    public MapId Map;
    public Vector2 Position;
    public float Radius;
    public float Seed;
    public float Life;
    public float Start;
    public float End;
}

internal sealed class ExplosionBlastOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> BlastShader = "ExplosionBlast";

    private readonly List<ExplosionBlast> _blasts;
    private readonly IGameTiming _timing;
    private readonly IPrototypeManager _proto;

    // one shader copy per blast drawn this frame so each keeps its own numbers
    private readonly List<ShaderInstance> _shaders = new();

    // under the fov so a blast behind a wall you can't see stays hidden
    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    public ExplosionBlastOverlay(List<ExplosionBlast> blasts, IGameTiming timing)
    {
        _blasts = blasts;
        _timing = timing;
        _proto = IoCManager.Resolve<IPrototypeManager>();
        // above the flat tile fire
        ZIndex = 110;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var now = (float) _timing.RealTime.TotalSeconds;

        // throw out the ones that are finished
        _blasts.RemoveAll(b => now >= b.End);

        if (_blasts.Count == 0)
            return;

        var handle = args.WorldHandle;
        var used = 0;

        foreach (var blast in _blasts)
        {
            if (blast.Map != args.MapId)
                continue;

            var age = now - blast.Start;
            if (age < 0f)
                continue;

            // room for the ring and sparks on the sides and the smoke going up
            var r = blast.Radius;
            var xyMin = new Vector2(-2.3f * r - 0.5f, -2.3f * r - 0.5f);
            var xyMax = new Vector2(2.3f * r + 0.5f, 3.1f * r + 0.5f);
            var size = xyMax - xyMin;

            // skip it when it's off screen
            var box = new Box2(blast.Position + xyMin, blast.Position + xyMax);
            if (!args.WorldAABB.Intersects(box))
                continue;

            while (_shaders.Count <= used)
                _shaders.Add(_proto.Index(BlastShader).InstanceUnique());

            var shader = _shaders[used];
            used++;

            shader.SetParameter("quadMin", xyMin);
            shader.SetParameter("quadSize", size);
            shader.SetParameter("age", age);
            shader.SetParameter("life", blast.Life);
            shader.SetParameter("seed", blast.Seed);
            shader.SetParameter("radius", r);

            handle.SetTransform(Matrix3x2.CreateTranslation(blast.Position));
            handle.UseShader(shader);
            handle.DrawRect(new Box2(xyMin, xyMax), Color.White);
        }

        handle.UseShader(null);
        handle.SetTransform(Matrix3x2.Identity);
    }
}
