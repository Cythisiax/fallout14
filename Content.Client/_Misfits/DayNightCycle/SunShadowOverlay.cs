// #Cythisiax Added - sun shadows on the floor
// first we paint a see through "who is standing where" picture of the screen (walls, roofed tiles)
// then we draw the real sprites of mobs and big objects into a second picture with the SunSilhouette shader
// each pixel of that one remembers how high above the feet it is, so the sun shader can lean the sprite over onto the floor
// then one full screen quad with the SunShadow shader marches through both pictures toward the sun and darkens the floor
// mask channels are R tall caster (walls), G no sun here (roofed or indoor), A drawn
// only ever 0 or 1 in each channel because the engine turns draw colours from srgb to linear and that would wreck in between values

using System.Numerics;
using Content.Client.Weather;
using Content.Shared._NC14.DayNightCycle;
using Content.Shared.Examine;
using Content.Shared.Item;
using Content.Shared.Light.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Stealth.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Misfits.DayNightCycle;

public sealed class SunShadowOverlay : Overlay
{
    [Dependency] private readonly IClyde _clyde = default!;
    [Dependency] private readonly IEntityManager _entManager = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private static readonly ProtoId<ShaderPrototype> ShadowShader = "SunShadow";

    // roofs are only rechecked a few times a second, the screen mask itself is redrawn every frame
    private const float RoofInterval = 0.25f;
    private const float RoofMargin = 3f;

    private static readonly ProtoId<ShaderPrototype> SilhouetteShader = "SunSilhouette";

    // most sprites we will draw shadows for in one frame, closest to the eye win
    private const int MaxCasters = 64;

    // anything taller than this that is bolted down counts as a caster even if you can walk through it (trees, poles)
    private const float TallHeight = 1.2f;

    // how far away a mob can be and still throw a shadow, only if you could actually see it
    private const float MobSightRange = 30f;

    // anything smaller than this is not worth a shadow, anything bigger is probably a map sized thing
    private const float MinSize = 0.3f;
    private const float MaxSize = 8f;

    private readonly SunStateSystem _sun;
    private readonly SharedTransformSystem _transform;
    private readonly SharedMapSystem _map;
    private readonly EntityLookupSystem _lookup;
    private readonly SpriteSystem _sprites;
    private readonly WeatherSystem _weather;

    private readonly EntityQuery<TransformComponent> _xformQuery;
    private readonly EntityQuery<OccluderComponent> _occluderQuery;
    private readonly EntityQuery<ItemComponent> _itemQuery;
    private readonly EntityQuery<SpriteComponent> _spriteQuery;
    private readonly EntityQuery<PhysicsComponent> _physicsQuery;
    private readonly EntityQuery<MobStateComponent> _mobStateQuery;
    private readonly EntityQuery<StealthComponent> _stealthQuery;
    private readonly ExamineSystemShared _examine;

    private ShaderInstance? _shader;

    // the mask has to be drawn without lighting or lamp light leaks into the on off values
    private readonly ShaderInstance _unshaded;
    private IRenderTexture? _mask;

    // the sprite picture, R is height above the feet and G says a sprite is here
    private IRenderTexture? _silhouette;
    private ShaderPrototype? _silProto;

    // one shader copy per caster this frame, because each one has its own feet line
    private readonly List<ShaderInstance> _silPool = new();

    // reused every frame so we do not allocate
    private readonly HashSet<Entity<OccluderComponent>> _occluders = new();
    private readonly HashSet<Entity<SpriteComponent>> _statics = new();
    private readonly HashSet<Entity<MobStateComponent>> _mobs = new();
    private readonly List<Caster> _candidates = new();
    private readonly List<Caster> _casters = new();
    private static readonly Comparison<Caster> CasterOrder = (a, b) => a.DistSq.CompareTo(b.DistSq);

    private struct Caster
    {
        public EntityUid Uid;
        public SpriteComponent Sprite;
        public Vector2 Pos;
        public Angle Rot;
        public float FeetY;
        public float DistSq;
        public bool IsMob;
    }
    private List<Entity<MapGridComponent>> _grids = new();

    private sealed class RoofGrid
    {
        public EntityUid Grid;
        public float TileSize;
        public readonly List<Box2> Rects = new();
        public readonly HashSet<Vector2i> Tiles = new();
    }

    private readonly List<RoofGrid> _roofGrids = new();
    private int _roofCount;
    private Box2 _roofBox;
    private MapId _roofMap = MapId.Nullspace;
    private TimeSpan _roofTime;

    // the mask draw callback can not capture the "in" args so the bits it needs live in fields
    private readonly Action _drawMaskAction;
    private DrawingHandleWorld? _maskHandle;
    private Matrix3x2 _maskInv;
    private MapId _maskMap;
    private Box2 _maskAabb;
    private Vector2 _maskEye;

    // same idea for the sprite picture
    private readonly Action _drawSilAction;
    private DrawingHandleScreen? _silHandle;
    private Angle _silEyeRot;
    private float _silPixelsPerTile;
    private Vector2 _silEyePixelFlipped;

    // R G B A, kept in 0..1
    private static readonly Color RoofColor = new(0f, 1f, 0f, 1f);

    // world space drawing goes through the overlay space below entities, drawn after the floor and decals
    // the ZIndex only has to beat the other below entity overlays, so every sprite still draws on top
    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    public SunShadowOverlay(SunStateSystem sun)
    {
        IoCManager.InjectDependencies(this);
        _sun = sun;
        _transform = _entManager.System<SharedTransformSystem>();
        _map = _entManager.System<SharedMapSystem>();
        _lookup = _entManager.System<EntityLookupSystem>();
        _sprites = _entManager.System<SpriteSystem>();
        _weather = _entManager.System<WeatherSystem>();

        _xformQuery = _entManager.GetEntityQuery<TransformComponent>();
        _occluderQuery = _entManager.GetEntityQuery<OccluderComponent>();
        _itemQuery = _entManager.GetEntityQuery<ItemComponent>();
        _spriteQuery = _entManager.GetEntityQuery<SpriteComponent>();
        _stealthQuery = _entManager.GetEntityQuery<StealthComponent>();
        _physicsQuery = _entManager.GetEntityQuery<PhysicsComponent>();
        _mobStateQuery = _entManager.GetEntityQuery<MobStateComponent>();
        _examine = _entManager.System<ExamineSystemShared>();

        _drawMaskAction = DrawMask;
        _drawSilAction = DrawSilhouettes;
        _unshaded = _proto.Index<ShaderPrototype>("unshaded").Instance();

        // after the other below entity overlays (the ship arrival one sits at 0)
        ZIndex = 10;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        var state = _sun.State;
        if (!state.Active || state.Strength < 0.01f || state.Map != args.MapId)
            return false;

        var mapUid = _map.GetMapOrInvalid(args.MapId);
        return _entManager.HasComponent<DayNightCycleComponent>(mapUid);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var state = _sun.State;
        if (!state.Active || state.Strength < 0.01f)
            return;

        if (args.Viewport.Eye is not { } eye)
            return;

        // the shader prototype can be missing for a moment, just skip until it shows up
        if (_shader == null)
        {
            if (!_proto.TryIndex(ShadowShader, out var shaderProto))
                return;

            _shader = shaderProto.InstanceUnique();
        }

        var viewport = args.Viewport;
        var size = viewport.Size;
        var invMatrix = viewport.GetWorldToLocalMatrix();

        if (_mask?.Texture.Size != size)
        {
            _mask?.Dispose();
            // not srgb because this is data and not a colour, and no smoothing so edges never blend
            _mask = _clyde.CreateRenderTarget(size, new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8), new TextureSampleParameters { Filter = false }, name: "sun-shadow-mask");
        }

        RefreshRoofs(args.MapId, args.WorldAABB);

        _maskHandle = args.WorldHandle;
        _maskInv = invMatrix;
        _maskMap = args.MapId;
        _maskAabb = args.WorldAABB;
        _maskEye = eye.Position.Position;
        args.WorldHandle.RenderInRenderTarget(_mask, _drawMaskAction, Color.Transparent);
        _maskHandle = null;

        // same eye maths as the particulate shader
        var eyePos = eye.Position.Position;
        var eyePixel = Vector2.Transform(eyePos, invMatrix);
        var pixelsPerTile = EyeManager.PixelsPerMeter * viewport.RenderScale.X / eye.Zoom.X;
        var eyePixelFlipped = new Vector2(eyePixel.X, size.Y - eyePixel.Y);

        // the sprite picture, always cleared so old frames never linger
        if (_silhouette?.Texture.Size != size)
        {
            _silhouette?.Dispose();
            _silhouette = _clyde.CreateRenderTarget(size, new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8), new TextureSampleParameters { Filter = false }, name: "sun-shadow-silhouette");
        }

        CollectCasters(args.MapId, args.WorldAABB, eyePos);

        _silHandle = args.RenderHandle.DrawingHandleScreen;
        _maskInv = invMatrix;
        _silEyeRot = eye.Rotation;
        _silPixelsPerTile = pixelsPerTile;
        _silEyePixelFlipped = eyePixelFlipped;
        _maskEye = eyePos;
        args.WorldHandle.RenderInRenderTarget(_silhouette, _drawSilAction, Color.Transparent);
        _silHandle = null;

        _shader.SetParameter("MASK_TEXTURE", _mask.Texture);
        _shader.SetParameter("eyePos", eyePos);
        _shader.SetParameter("eyePixel", eyePixelFlipped);
        _shader.SetParameter("pixelsPerTile", pixelsPerTile);
        _shader.SetParameter("sunDir", state.SunDir);
        _shader.SetParameter("lenPerHeight", state.LenPerHeight);
        _shader.SetParameter("maxReach", state.MaxReach);
        _shader.SetParameter("shadowStrength", state.Strength);
        _shader.SetParameter("shadowTint", state.ShadowTint);
        _shader.SetParameter("sunTint", state.SunTint);
        _shader.SetParameter("softness", state.Softness);
        _shader.SetParameter("SIL_TEXTURE", _silhouette.Texture);
        _shader.SetParameter("silEnabled", _casters.Count > 0 ? 1f : 0f);

        var handle = args.WorldHandle;
        handle.SetTransform(Matrix3x2.Identity);
        handle.UseShader(_shader);
        handle.DrawRect(args.WorldBounds, Color.White);
        handle.UseShader(null);
        handle.SetTransform(Matrix3x2.Identity);
    }

    /// <summary>
    /// Works out which tiles are roofed or blocked from the sky. Slow, so it is cached for a short while
    /// and only redone when the view leaves the cached area.
    /// </summary>
    private void RefreshRoofs(MapId mapId, Box2 worldAabb)
    {
        var now = _timing.RealTime;
        if (_roofMap == mapId && (now - _roofTime).TotalSeconds < RoofInterval && _roofBox.Contains(worldAabb))
            return;

        _roofMap = mapId;
        _roofTime = now;
        _roofBox = worldAabb.Enlarged(RoofMargin);
        _roofCount = 0;

        _grids.Clear();
        _map.FindGridsIntersecting(mapId, _roofBox, ref _grids);

        foreach (var grid in _grids)
        {
            if (_roofCount == _roofGrids.Count)
                _roofGrids.Add(new RoofGrid());

            var roofGrid = _roofGrids[_roofCount];
            roofGrid.Grid = grid.Owner;
            roofGrid.TileSize = grid.Comp.TileSize;
            roofGrid.Rects.Clear();
            roofGrid.Tiles.Clear();
            _roofCount++;

            _entManager.TryGetComponent(grid.Owner, out RoofComponent? roofComp);

            foreach (var tile in _map.GetTilesIntersecting(grid.Owner, grid.Comp, _roofBox))
            {
                // same test the weather stencil uses
                if (_weather.CanWeatherAffect(grid.Owner, grid, tile, roofComp))
                    continue;

                roofGrid.Tiles.Add(tile.GridIndices);
                roofGrid.Rects.Add(new Box2(tile.GridIndices * grid.Comp.TileSize,
                    (tile.GridIndices + Vector2i.One) * grid.Comp.TileSize));
            }
        }
    }

    private void DrawMask()
    {
        var handle = _maskHandle;
        if (handle == null)
            return;

        handle.UseShader(_unshaded);

        // roofs first
        for (var i = 0; i < _roofCount; i++)
        {
            var roofGrid = _roofGrids[i];
            if (roofGrid.Rects.Count == 0)
                continue;

            var gridMatrix = _transform.GetWorldMatrix(roofGrid.Grid);
            handle.SetTransform(Matrix3x2.Multiply(gridMatrix, _maskInv));

            foreach (var rect in roofGrid.Rects)
            {
                handle.DrawRect(rect, RoofColor);
            }
        }

        // everything else is drawn in plain world space
        handle.SetTransform(_maskInv);

        _occluders.Clear();
        _lookup.GetEntitiesIntersecting(_maskMap, _maskAabb, _occluders, LookupFlags.Static | LookupFlags.Sundries | LookupFlags.Approximate);

        // walls last so the taller one wins, and they never get sun on the tile they sit on
        var wallColor = new Color(1f, 1f, 0f, 1f);
        foreach (var occluder in _occluders)
        {
            if (!occluder.Comp.Enabled || !_xformQuery.TryGetComponent(occluder.Owner, out var xform) || !xform.Anchored)
                continue;

            var aabb = _lookup.GetWorldAABB(occluder.Owner, xform);

            // make sure a row of walls leaves no hairline gaps
            var box = Box2.CenteredAround(aabb.Center, new Vector2(MathF.Max(aabb.Width, 1f), MathF.Max(aabb.Height, 1f)));
            handle.DrawRect(box, wallColor);
        }

        handle.UseShader(null);
        handle.SetTransform(Matrix3x2.Identity);
    }

    /// <summary>
    /// Picks the sprites that throw a shadow this frame, closest to the eye first, up to the cap.
    /// </summary>
    private void CollectCasters(MapId mapId, Box2 worldAabb, Vector2 eyePos)
    {
        _casters.Clear();
        _candidates.Clear();

        // no shader means no silhouettes, the walls still work without it
        _silProto ??= _proto.TryIndex(SilhouetteShader, out var proto) ? proto : null;
        if (_silProto == null)
            return;

        // sprites stand upward from their feet, so look a little past the screen edge
        var box = worldAabb.Enlarged(2f);

        _mobs.Clear();
        _statics.Clear();
        _lookup.GetEntitiesIntersecting(mapId, box, _mobs, LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Approximate);
        _lookup.GetEntitiesIntersecting(mapId, box, _statics, LookupFlags.Static | LookupFlags.Approximate);

        // living mobs, the dead and downed ones lie flat so they get no standing shadow
        foreach (var mob in _mobs)
        {
            if (mob.Comp.CurrentState != MobState.Alive)
                continue;

            if (_stealthQuery.TryGetComponent(mob.Owner, out var stealth) && stealth.Enabled)
                continue;

            TryAddCaster(mob.Owner, true, eyePos);
        }

        // big solid things and tall things that are bolted down
        foreach (var ent in _statics)
        {
            var uid = ent.Owner;
            if (_mobStateQuery.HasComponent(uid) || _itemQuery.HasComponent(uid))
                continue;

            // walls are already in the mask
            if (_occluderQuery.TryGetComponent(uid, out var occ) && occ.Enabled)
                continue;

            TryAddCaster(uid, false, eyePos);
        }

        _candidates.Sort(CasterOrder);

        foreach (var cand in _candidates)
        {
            if (_casters.Count >= MaxCasters)
                break;

            // no shadow for anyone you could not see anyway, or it gives away hidden and sneaking players
            if (cand.IsMob && !_examine.InRangeUnOccluded(new MapCoordinates(eyePos, mapId), new MapCoordinates(cand.Pos, mapId), MobSightRange, null))
                continue;

            _casters.Add(cand);
        }
    }

    private void TryAddCaster(EntityUid uid, bool isMob, Vector2 eyePos)
    {
        if (!_spriteQuery.TryGetComponent(uid, out var sprite) || !sprite.Visible || sprite.ContainerOccluded)
            return;

        if (!_xformQuery.TryGetComponent(uid, out var xform))
            return;

        if (!isMob && !xform.Anchored)
            return;

        if (IsIndoor(xform))
            return;

        var bounds = _sprites.GetLocalBounds((uid, sprite));
        if (bounds.Width <= 0f || bounds.Height <= 0f)
            return;

        if (!isMob)
        {
            var big = _physicsQuery.TryGetComponent(uid, out var body) && body.Hard;
            if (!big && bounds.Height <= TallHeight)
                return;

            if (bounds.Width < MinSize && bounds.Height < MinSize)
                return;

            if (bounds.Width > MaxSize || bounds.Height > MaxSize)
                return;
        }

        var (pos, rot) = _transform.GetWorldPositionRotation(xform);

        // only upright sprites, a sprite that spins with its entity has to be facing straight up
        if (!sprite.NoRotation && MathF.Abs((float) rot.Reduced().Theta) > 0.05f)
            return;

        _candidates.Add(new Caster
        {
            Uid = uid,
            Sprite = sprite,
            Pos = pos,
            Rot = rot,
            FeetY = pos.Y + sprite.Offset.Y + bounds.Bottom,
            DistSq = (pos - eyePos).LengthSquared(),
            IsMob = isMob,
        });
    }

    /// <summary>
    /// Draws every caster sprite with its own copy of the silhouette shader. We go through the screen handle
    /// DrawEntity because that sets up a world style view for the sprite and leaves our shader alone.
    /// </summary>
    // reused to park layer shaders while a caster draws
    private readonly List<SpriteComponent.Layer> _stashedLayers = new();
    private readonly List<ShaderInstance> _stashedShaders = new();

    private void DrawSilhouettes()
    {
        var handle = _silHandle;
        if (handle == null || _silProto == null)
            return;

        handle.SetTransform(Matrix3x2.Identity);

        var scale = new Vector2(_silPixelsPerTile / EyeManager.PixelsPerMeter);

        for (var i = 0; i < _casters.Count; i++)
        {
            var caster = _casters[i];

            if (i == _silPool.Count)
                _silPool.Add(_silProto.InstanceUnique());

            var shader = _silPool[i];
            shader.SetParameter("eyePos", _maskEye);
            shader.SetParameter("eyePixel", _silEyePixelFlipped);
            shader.SetParameter("pixelsPerTile", _silPixelsPerTile);
            shader.SetParameter("feetY", caster.FeetY);

            if (_entManager.Deleted(caster.Uid))
                continue;

            var pixel = Vector2.Transform(caster.Pos, _maskInv);
            var sprite = caster.Sprite;

            // layers with their own shader (every humanoid has a stencil one) would knock our shader off
            // halfway through the sprite, so we pull those shaders off just for this one draw and put them back after
            _stashedLayers.Clear();
            _stashedShaders.Clear();
            var layers = sprite.LayerData;
            for (var l = 0; l < layers.Count; l++)
            {
                if (layers[l].Shader == null)
                    continue;

                _stashedLayers.Add(layers[l]);
                _stashedShaders.Add(layers[l].Shader!);
                layers[l].Shader = null;
            }

            try
            {
                handle.UseShader(shader);
                handle.DrawEntity(caster.Uid,
                    pixel,
                    scale,
                    caster.Rot,
                    _silEyeRot,
                    sprite.EnableDirectionOverride ? sprite.DirectionOverride : null,
                    sprite);
            }
            finally
            {
                for (var l = 0; l < _stashedLayers.Count; l++)
                {
                    _stashedLayers[l].Shader = _stashedShaders[l];
                }
            }
        }

        handle.UseShader(null);
    }

    private bool IsIndoor(TransformComponent xform)
    {
        var parent = xform.ParentUid;

        for (var i = 0; i < _roofCount; i++)
        {
            var roofGrid = _roofGrids[i];
            if (roofGrid.Grid != parent)
                continue;

            var local = xform.LocalPosition;
            var tile = new Vector2i((int) MathF.Floor(local.X / roofGrid.TileSize), (int) MathF.Floor(local.Y / roofGrid.TileSize));
            return roofGrid.Tiles.Contains(tile);
        }

        return false;
    }

    protected override void DisposeBehavior()
    {
        _mask?.Dispose();
        _mask = null;
        _silhouette?.Dispose();
        _silhouette = null;
        base.DisposeBehavior();
    }
}
