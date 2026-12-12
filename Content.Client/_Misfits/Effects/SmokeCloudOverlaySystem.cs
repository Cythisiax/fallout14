// #Cythisiax Added - draws chem smoke as one soft shader cloud instead of a pile of blurry per tile sprites
// every smoke entity still exists and still blocks sight, we just hide its sprite and paint the cloud ourselves

using System.Numerics;
using Content.Shared.Chemistry.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Color = Robust.Shared.Maths.Color;

namespace Content.Client._Misfits.Effects;

public sealed class SmokeCloudOverlaySystem : EntitySystem
{
    [Dependency] private readonly IOverlayManager _overlay = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;

    // when each smoke tile first showed up for us, used to fade it in and out
    private readonly Dictionary<EntityUid, TimeSpan> _born = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SmokeComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<SmokeComponent, ComponentShutdown>(OnShutdown);
        _overlay.AddOverlay(new SmokeCloudOverlay(EntityManager, _timing, _born));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<SmokeCloudOverlay>();
        _born.Clear();
    }

    private void OnStartup(Entity<SmokeComponent> ent, ref ComponentStartup args)
    {
        _born[ent.Owner] = _timing.CurTime;

        // the old sprite is hidden, the shader cloud replaces it
        _sprite.SetVisible(ent.Owner, false);
    }

    private void OnShutdown(Entity<SmokeComponent> ent, ref ComponentShutdown args)
    {
        _born.Remove(ent.Owner);
    }
}

internal sealed class SmokeCloudOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> CloudShader = "SmokeCloud";

    // how many different smoke colours we bother to draw at once, any extras use the last group
    private const int MaxGroups = 6;

    private struct Puff
    {
        public EntityUid Grid;
        public Vector2i Tile;
        public int Group;
        public float Life;
    }

    private readonly IEntityManager _entMan;
    private readonly IGameTiming _timing;
    private readonly IPrototypeManager _proto;
    private readonly Dictionary<EntityUid, TimeSpan> _born;
    private readonly SharedTransformSystem _xform;

    private readonly List<Puff> _puffs = new();
    private readonly HashSet<(EntityUid, Vector2i)> _tiles = new();
    private readonly Dictionary<EntityUid, Matrix3x2> _matrices = new();
    private readonly List<int> _groupKeys = new();
    private readonly List<Color> _groupColors = new();
    private readonly List<float> _groupLife = new();
    private readonly List<int> _groupCount = new();
    private readonly List<ShaderInstance> _shaders = new();

    // drawn on top of the fov darkness, the smoke tiles block sight themselves so the darkness was chopping the cloud into blocks
    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    public SmokeCloudOverlay(IEntityManager entMan, IGameTiming timing, Dictionary<EntityUid, TimeSpan> born)
    {
        _entMan = entMan;
        _timing = timing;
        _born = born;
        _proto = IoCManager.Resolve<IPrototypeManager>();
        _xform = entMan.System<SharedTransformSystem>();
        ZIndex = 50;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_born.Count == 0 || args.Viewport.Eye is not { } eye)
            return;

        _puffs.Clear();
        _tiles.Clear();
        _matrices.Clear();
        _groupKeys.Clear();
        _groupColors.Clear();
        _groupLife.Clear();
        _groupCount.Clear();

        var now = _timing.CurTime;
        var view = args.WorldAABB.Enlarged(3f);

        var query = _entMan.EntityQueryEnumerator<SmokeComponent, TransformComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var smoke, out var xform, out var sprite))
        {
            if (xform.MapID != args.MapId)
                continue;

            // work out which tile of which grid this puff sits on
            var grid = EntityUid.Invalid;
            Vector2i tile;
            if (xform.GridUid is { } gridUid && xform.ParentUid == gridUid)
            {
                grid = gridUid;
                var local = xform.LocalPosition;
                tile = new Vector2i((int) MathF.Floor(local.X), (int) MathF.Floor(local.Y));
            }
            else
            {
                var world = _xform.GetWorldPosition(xform);
                tile = new Vector2i((int) MathF.Floor(world.X), (int) MathF.Floor(world.Y));
            }

            _tiles.Add((grid, tile));

            // only the ones near the screen actually get drawn, the rest are kept just so neighbours are right
            if (!_matrices.TryGetValue(grid, out var matrix))
            {
                matrix = grid == EntityUid.Invalid ? Matrix3x2.Identity : _xform.GetWorldMatrix(grid);
                _matrices[grid] = matrix;
            }

            var centre = Vector2.Transform(new Vector2(tile.X + 0.5f, tile.Y + 0.5f), matrix);
            if (!view.Contains(centre))
                continue;

            var life = 0.5f;
            if (_born.TryGetValue(uid, out var born))
                life = (float) ((now - born).TotalSeconds / Math.Max(smoke.Duration, 0.1f));

            life = Math.Clamp(life, 0f, 1f);
            var group = FindGroup(sprite.Color);
            _groupLife[group] += life;
            _groupCount[group]++;

            _puffs.Add(new Puff
            {
                Grid = grid,
                Tile = tile,
                Group = group,
                Life = life,
            });
        }

        if (_puffs.Count == 0)
            return;

        var handle = args.WorldHandle;
        var size = args.Viewport.Size;
        var eyePos = eye.Position.Position;
        var eyePixel = Vector2.Transform(eyePos, args.Viewport.GetWorldToLocalMatrix());
        var pixelsPerTile = EyeManager.PixelsPerMeter * args.Viewport.RenderScale.X / eye.Zoom.X;

        // the smoke ignores the light map now since every smoke tile blocks light and that made blocky lighting
        // so instead it just dims with the map's day and night brightness
        var bright = 1f;
        if (_entMan.TryGetComponent(args.MapUid, out MapLightComponent? mapLight))
        {
            var amb = Color.ToSrgb(mapLight.AmbientLightColor);
            bright = Math.Clamp(0.2126f * amb.R + 0.7152f * amb.G + 0.0722f * amb.B, 0.22f, 1f);
        }

        for (var g = 0; g < _groupColors.Count; g++)
        {
            while (_shaders.Count <= g)
                _shaders.Add(_proto.Index(CloudShader).InstanceUnique());

            var shader = _shaders[g];
            var col = _groupColors[g];

            shader.SetParameter("eyePos", eyePos);
            shader.SetParameter("eyePixel", new Vector2(eyePixel.X, size.Y - eyePixel.Y));
            shader.SetParameter("pixelsPerTile", pixelsPerTile);
            shader.SetParameter("tint", new Vector3(col.R, col.G, col.B) * bright);
            // the whole cloud fades out together so tiles that spread later don't show up as squares
            shader.SetParameter("cloudLife", _groupLife[g] / Math.Max(_groupCount[g], 1));
            shader.SetParameter("opacity", Math.Clamp(col.A, 0.3f, 1f));
            shader.SetParameter("churn", 1f);
            shader.SetParameter("puffSize", 1f);
            shader.SetParameter("edgeSoft", 0.5f);
            shader.SetParameter("darkness", 1f);

            handle.UseShader(shader);

            var lastGrid = EntityUid.Invalid;
            var haveTransform = false;

            foreach (var puff in _puffs)
            {
                if (puff.Group != g)
                    continue;

                if (!haveTransform || puff.Grid != lastGrid)
                {
                    handle.SetTransform(_matrices[puff.Grid]);
                    lastGrid = puff.Grid;
                    haveTransform = true;
                }

                // north 1, east 2, south 4, west 8
                var mask = 0;
                if (_tiles.Contains((puff.Grid, puff.Tile + new Vector2i(0, 1)))) mask |= 1;
                if (_tiles.Contains((puff.Grid, puff.Tile + new Vector2i(1, 0)))) mask |= 2;
                if (_tiles.Contains((puff.Grid, puff.Tile + new Vector2i(0, -1)))) mask |= 4;
                if (_tiles.Contains((puff.Grid, puff.Tile + new Vector2i(-1, 0)))) mask |= 8;

                // corner neighbours too, north east 1, south east 2, south west 4, north west 8
                // they let inside corners fade smoothly instead of leaving a notch
                var diag = 0;
                if (_tiles.Contains((puff.Grid, puff.Tile + new Vector2i(1, 1)))) diag |= 1;
                if (_tiles.Contains((puff.Grid, puff.Tile + new Vector2i(1, -1)))) diag |= 2;
                if (_tiles.Contains((puff.Grid, puff.Tile + new Vector2i(-1, -1)))) diag |= 4;
                if (_tiles.Contains((puff.Grid, puff.Tile + new Vector2i(-1, 1)))) diag |= 8;

                // the quad reaches half a tile past the tile on every side so open edges can bulge out softly
                // colour carries the data, red is the corners mask, green is the sides mask and alpha is how far through its life the puff is
                handle.DrawRect(
                    new Box2(puff.Tile.X - 0.5f, puff.Tile.Y - 0.5f, puff.Tile.X + 1.5f, puff.Tile.Y + 1.5f),
                    new Color(diag / 15f, mask / 15f, 0f, puff.Life));
            }
        }

        handle.UseShader(null);
        handle.SetTransform(Matrix3x2.Identity);
    }

    private int FindGroup(Color color)
    {
        // colours that are close enough share a group
        var key = (int) (color.R * 15f + 0.5f)
                  | (int) (color.G * 15f + 0.5f) << 4
                  | (int) (color.B * 15f + 0.5f) << 8
                  | (int) (color.A * 7f + 0.5f) << 12;

        var index = _groupKeys.IndexOf(key);
        if (index >= 0)
            return index;

        if (_groupKeys.Count >= MaxGroups)
            return MaxGroups - 1;

        _groupKeys.Add(key);
        _groupColors.Add(color);
        _groupLife.Add(0f);
        _groupCount.Add(0);
        return _groupKeys.Count - 1;
    }
}
