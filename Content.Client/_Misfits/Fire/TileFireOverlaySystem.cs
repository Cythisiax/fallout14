// #Cythisiax Added - flamer ground fire drawn with the animated flame shader instead of flat sprite tiles
// same shader as explosion fire, so patches of burning fuel join up with soft licking edges and burn down at the end

using System.Numerics;
using Content.Shared._Misfits.Fire;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Misfits.Fire;

public sealed class TileFireOverlaySystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TileFireComponent, ComponentStartup>(OnStartup);
        _overlay.AddOverlay(new TileFireOverlay(EntityManager));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<TileFireOverlay>();
    }

    private void OnStartup(Entity<TileFireComponent> ent, ref ComponentStartup args)
    {
        // the flat sprite is hidden, the overlay paints the flames, the light stays
        _sprite.SetVisible(ent.Owner, false);
    }
}

internal sealed class TileFireOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> FireShader = "TileFire";

    // these must match the overhang consts in tile_fire.swsl
    private const float OverSide = 0.45f;
    private const float OverTop = 0.8f;
    private const float OverBottom = 0.45f;

    // the last few seconds the fire breaks up and dies instead of just vanishing
    private const float BurnDownSeconds = 2.5f;

    private const int MaxVerts = 6 * 1024;

    private readonly IEntityManager _entMan;
    private readonly IGameTiming _timing;
    private readonly IPrototypeManager _proto;
    private readonly SharedTransformSystem _xform;

    private readonly Dictionary<(EntityUid Grid, int Palette), List<(Vector2i Tile, float Inten, float Burn)>> _groups = new();
    private readonly Dictionary<EntityUid, HashSet<Vector2i>> _lit = new();
    private readonly Dictionary<int, ShaderInstance> _shaders = new();
    private readonly DrawVertexUV2DColor[] _verts = new DrawVertexUV2DColor[MaxVerts];
    private int _vertCount;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    public TileFireOverlay(IEntityManager entMan)
    {
        _entMan = entMan;
        _timing = IoCManager.Resolve<IGameTiming>();
        _proto = IoCManager.Resolve<IPrototypeManager>();
        _xform = entMan.System<SharedTransformSystem>();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        foreach (var list in _groups.Values)
        {
            list.Clear();
        }

        foreach (var set in _lit.Values)
        {
            set.Clear();
        }

        var now = _timing.CurTime;
        var view = args.WorldAABB.Enlarged(2f);
        var any = false;

        var query = _entMan.EntityQueryEnumerator<TileFireComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var fire, out var xform))
        {
            if (xform.MapID != args.MapId || xform.GridUid is not { } grid || xform.ParentUid != grid)
                continue;

            var local = xform.LocalPosition;
            var tile = new Vector2i((int) MathF.Floor(local.X), (int) MathF.Floor(local.Y));

            if (!_lit.TryGetValue(grid, out var lit))
            {
                lit = new HashSet<Vector2i>();
                _lit[grid] = lit;
            }

            lit.Add(tile);

            if (!view.Contains(_xform.GetWorldPosition(xform)))
                continue;

            var duration = MathF.Max((float) fire.Duration.TotalSeconds, 0.1f);
            var remaining = (float) (fire.SpawnedAt + fire.Duration - now).TotalSeconds;

            // strongest when fresh, settles lower as the fuel burns off
            var inten = Math.Clamp(remaining / duration * 1.1f, 0.2f, 1f);
            var burn = Math.Clamp(remaining / BurnDownSeconds, 0f, 1f);

            var key = (grid, PaletteOf(uid));
            if (!_groups.TryGetValue(key, out var group))
            {
                group = new List<(Vector2i, float, float)>();
                _groups[key] = group;
            }

            group.Add((tile, inten, burn));
            any = true;
        }

        if (!any)
            return;

        var handle = args.WorldHandle;

        foreach (var ((grid, palette), tiles) in _groups)
        {
            if (tiles.Count == 0 || !_lit.TryGetValue(grid, out var lit))
                continue;

            handle.SetTransform(_xform.GetWorldMatrix(grid));
            handle.UseShader(GetShader(palette));

            _vertCount = 0;
            foreach (var (tile, inten, burn) in tiles)
            {
                var mask = Mask(lit, tile);
                var seed = (((tile.X * 73856093) ^ (tile.Y * 19349663)) & 0xFFFF) / 65535f;
                // same packing as the explosion fire, the engine treats vertex colours as srgb so pre encode them
                var data = Color.ToSrgb(new Color(mask / 255f, inten, burn, MathF.Max(seed, 0.01f)));
                AddQuad(handle, tile, data);
            }

            Flush(handle);
        }

        handle.UseShader(null);
        handle.SetTransform(Matrix3x2.Identity);
    }

    // 0 normal orange fire, 1 green plasma, 2 white phosphorus, picked from the fire's light colour
    private int PaletteOf(EntityUid uid)
    {
        if (!_entMan.TryGetComponent(uid, out PointLightComponent? light))
            return 0;

        var c = light.Color;
        if (c.G > c.R * 1.2f && c.G > c.B)
            return 1;

        if (c.R > 0.85f && c.G > 0.85f && c.B > 0.85f)
            return 2;

        return 0;
    }

    private ShaderInstance GetShader(int palette)
    {
        if (_shaders.TryGetValue(palette, out var shader))
            return shader;

        shader = _proto.Index(FireShader).InstanceUnique();
        switch (palette)
        {
            case 1:
                shader.SetParameter("tint", new Vector3(0.36f, 1f, 0.62f));
                shader.SetParameter("tintStrength", 1f);
                break;
            case 2:
                shader.SetParameter("tint", new Vector3(0.95f, 0.97f, 1f));
                shader.SetParameter("tintStrength", 1f);
                break;
            default:
                shader.SetParameter("tint", Vector3.One);
                shader.SetParameter("tintStrength", 0.35f);
                break;
        }

        _shaders[palette] = shader;
        return shader;
    }

    // sides N 1, E 2, S 4, W 8 then corners NE 16, SE 32, SW 64, NW 128
    private static int Mask(HashSet<Vector2i> lit, Vector2i tile)
    {
        var mask = 0;
        if (lit.Contains(new Vector2i(tile.X, tile.Y + 1))) mask |= 1;
        if (lit.Contains(new Vector2i(tile.X + 1, tile.Y))) mask |= 2;
        if (lit.Contains(new Vector2i(tile.X, tile.Y - 1))) mask |= 4;
        if (lit.Contains(new Vector2i(tile.X - 1, tile.Y))) mask |= 8;
        if (lit.Contains(new Vector2i(tile.X + 1, tile.Y + 1))) mask |= 16;
        if (lit.Contains(new Vector2i(tile.X + 1, tile.Y - 1))) mask |= 32;
        if (lit.Contains(new Vector2i(tile.X - 1, tile.Y - 1))) mask |= 64;
        if (lit.Contains(new Vector2i(tile.X - 1, tile.Y + 1))) mask |= 128;
        return mask;
    }

    private void AddQuad(DrawingHandleWorld handle, Vector2i tile, Color data)
    {
        if (_vertCount + 6 > _verts.Length)
            Flush(handle);

        // uv is the tile corner, uv2 the spot inside the tile, 0 to 1 is the tile and the rest is overhang
        var corner = new Vector2(tile.X, tile.Y);
        var bl = Vert(corner, -OverSide, -OverBottom, data);
        var br = Vert(corner, 1f + OverSide, -OverBottom, data);
        var tr = Vert(corner, 1f + OverSide, 1f + OverTop, data);
        var tl = Vert(corner, -OverSide, 1f + OverTop, data);

        _verts[_vertCount++] = bl;
        _verts[_vertCount++] = br;
        _verts[_vertCount++] = tr;
        _verts[_vertCount++] = bl;
        _verts[_vertCount++] = tr;
        _verts[_vertCount++] = tl;
    }

    private static DrawVertexUV2DColor Vert(Vector2 corner, float lx, float ly, Color data)
    {
        return new DrawVertexUV2DColor
        {
            Position = corner + new Vector2(lx, ly),
            UV = corner,
            UV2 = new Vector2(lx, ly),
            Color = data,
        };
    }

    private void Flush(DrawingHandleWorld handle)
    {
        if (_vertCount == 0)
            return;

        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, Texture.White,
            new ReadOnlySpan<DrawVertexUV2DColor>(_verts, 0, _vertCount));
        _vertCount = 0;
    }
}
