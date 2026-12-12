using System.Numerics;
using Content.Shared.Explosion.Components;
using JetBrains.Annotations;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing; // #Cythisiax Added - timing for the fire that burns down after the blast

namespace Content.Client.Explosion;

[UsedImplicitly]
public sealed class ExplosionOverlay : Overlay
{
    [Dependency] private readonly IRobustRandom _robustRandom = default!;
    [Dependency] private readonly IEntityManager _entMan = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IGameTiming _timing = default!; // #Cythisiax Added - burn down timer

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    // #Cythisiax Added - shader flames need their own shader plus a batch buffer and a cache of lit tiles
    private readonly ShaderInstance _fireShader;

    // how far the flame quad hangs past the tile, must match the consts in tile_fire.swsl
    private const float OverSide = 0.45f;
    private const float OverTop = 0.8f;
    private const float OverBottom = 0.45f;

    // six vertices per tile, flushed whenever the buffer fills up
    private const int MaxTilesPerBatch = 1024;
    private readonly DrawVertexUV2DColor[] _verts = new DrawVertexUV2DColor[MaxTilesPerBatch * 6];
    private int _vertCount;

    // every tile lit so far per tile set, so we can tell which edges are exposed without rebuilding each frame
    private sealed class LitCache
    {
        public int Index = -1;
        public readonly HashSet<Vector2i> Tiles = new();
    }

    private readonly Dictionary<Dictionary<int, List<Vector2i>>, LitCache> _litCaches = new();
    private readonly HashSet<Dictionary<int, List<Vector2i>>> _seenThisFrame = new();
    private readonly List<Dictionary<int, List<Vector2i>>> _staleKeys = new();

    // #Cythisiax Added - fire left behind after the explosion entity is gone, it burns down and dies out slowly
    private const float BurnDownTime = 7f;
    private const int MaxBurnDowns = 16;

    private sealed class BurnDown
    {
        public MapId Map;
        public float Start;
        public float Intensity;
        public Color Tint;
        public readonly List<BurnPart> Parts = new();
    }

    private sealed class BurnPart
    {
        public EntityUid? Grid;          // null means loose space tiles drawn with the space matrix
        public Matrix3x2 SpaceMatrix;
        public ushort TileSize;
        public readonly HashSet<Vector2i> Tiles = new();
    }

    private readonly List<BurnDown> _burnDowns = new();

    public ExplosionOverlay()
    {
        IoCManager.InjectDependencies(this);
        // #Cythisiax Added - one shared instance, per tile data rides in the vertex colour
        _fireShader = _proto.Index<ShaderPrototype>("TileFire").InstanceUnique();
        _fireShader.SetParameter("tintStrength", 0.35f);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var appearanceSystem = _entMan.System<SharedAppearanceSystem>();
        var drawHandle = args.WorldHandle;
        // #Cythisiax Edited - draw with the flame shader instead of flat textures
        drawHandle.UseShader(_fireShader);
        _seenThisFrame.Clear();

        var xforms = _entMan.GetEntityQuery<TransformComponent>();
        var query = _entMan
            .EntityQuery<ExplosionVisualsComponent, ExplosionVisualsTexturesComponent, AppearanceComponent>(true);

        foreach (var (visuals, textures, appearance) in query)
        {
            if (visuals.Epicenter.MapId != args.MapId)
                continue;

            if (!appearanceSystem.TryGetData(appearance.Owner, ExplosionAppearanceData.Progress, out int index))
                continue;

            index = Math.Min(index, visuals.Intensity.Count - 1);
            DrawExplosion(drawHandle, args.WorldBounds, visuals, index, xforms, textures);
        }

        // #Cythisiax Added - fire that keeps burning after the blast is over
        DrawBurnDowns(drawHandle, args.WorldBounds, args.MapId, xforms);

        drawHandle.SetTransform(Matrix3x2.Identity);
        drawHandle.UseShader(null);

        // #Cythisiax Added - forget caches for explosions that are gone
        if (_litCaches.Count != _seenThisFrame.Count)
        {
            _staleKeys.Clear();
            foreach (var key in _litCaches.Keys)
            {
                if (!_seenThisFrame.Contains(key))
                    _staleKeys.Add(key);
            }

            foreach (var key in _staleKeys)
            {
                _litCaches.Remove(key);
            }
        }
    }

    private void DrawExplosion(
        DrawingHandleWorld drawHandle,
        Box2Rotated worldBounds,
        ExplosionVisualsComponent visuals,
        int index,
        EntityQuery<TransformComponent> xforms,
        ExplosionVisualsTexturesComponent textures)
    {
        Box2 gridBounds;
        foreach (var (gridId, tiles) in visuals.Tiles)
        {
            if (!_entMan.TryGetComponent(gridId, out MapGridComponent? grid))
                continue;

            var xform = xforms.GetComponent(gridId);
            var (_, _, worldMatrix, invWorldMatrix) = xform.GetWorldPositionRotationMatrixWithInv(xforms);

            gridBounds = invWorldMatrix.TransformBox(worldBounds).Enlarged(grid.TileSize * 2);
            drawHandle.SetTransform(worldMatrix);

            DrawTiles(drawHandle, gridBounds, index, tiles, visuals, grid.TileSize, textures);
        }

        if (visuals.SpaceTiles == null)
            return;

        Matrix3x2.Invert(visuals.SpaceMatrix, out var invSpace);
        gridBounds = invSpace.TransformBox(worldBounds).Enlarged(2);
        drawHandle.SetTransform(visuals.SpaceMatrix);

        DrawTiles(drawHandle, gridBounds, index, visuals.SpaceTiles, visuals, visuals.SpaceTileSize, textures);
    }

    // #Cythisiax Edited - flat fire squares replaced with one batched shader quad per tile
    private void DrawTiles(
        DrawingHandleWorld drawHandle,
        Box2 gridBounds,
        int index,
        Dictionary<int, List<Vector2i>> tileSets,
        ExplosionVisualsComponent visuals,
        ushort tileSize,
        ExplosionVisualsTexturesComponent textures)
    {
        // soft tint from the explosion type, falls back to white
        var tintColor = textures.FireColor ?? Color.White;
        _fireShader.SetParameter("tint", new Vector3(tintColor.R, tintColor.G, tintColor.B));

        // every tile lit up to this step, needed to know which sides touch another flame
        var lit = GetLitTiles(tileSets, index);

        var intensityScale = Math.Max(textures.IntensityPerState * Math.Max(textures.FireFrames.Count, 1), 0.001f);
        _vertCount = 0;

        // one strength for the whole blast, giving each ring its own made the fire show tile sized colour steps
        var strongest = 0f;
        for (var j = 0; j <= index && j < visuals.Intensity.Count; j++)
        {
            strongest = Math.Max(strongest, visuals.Intensity[j]);
        }

        var intensity = Math.Clamp(strongest / intensityScale, 0f, 1f);
        // blue channel is how much fire is left, 1 while the explosion is live, it drops as the fire burns down after
        const float heat = 1f;

        for (var j = 0; j <= index; j++)
        {
            if (!tileSets.TryGetValue(j, out var tiles))
                continue;

            foreach (var tile in tiles)
            {
                var centre = (tile + Vector2Helpers.Half) * tileSize;

                if (!gridBounds.Contains(centre))
                    continue;

                // neighbour bits are N 1, E 2, S 4, W 8
                var mask = 0;
                if (lit.Contains(new Vector2i(tile.X, tile.Y + 1))) mask |= 1;
                if (lit.Contains(new Vector2i(tile.X + 1, tile.Y))) mask |= 2;
                if (lit.Contains(new Vector2i(tile.X, tile.Y - 1))) mask |= 4;
                if (lit.Contains(new Vector2i(tile.X - 1, tile.Y))) mask |= 8;

                // corners go in the top four bits, north east 16, south east 32, south west 64, north west 128
                if (lit.Contains(new Vector2i(tile.X + 1, tile.Y + 1))) mask |= 16;
                if (lit.Contains(new Vector2i(tile.X + 1, tile.Y - 1))) mask |= 32;
                if (lit.Contains(new Vector2i(tile.X - 1, tile.Y - 1))) mask |= 64;
                if (lit.Contains(new Vector2i(tile.X - 1, tile.Y + 1))) mask |= 128;

                var seed = (((tile.X * 73856093) ^ (tile.Y * 19349663)) & 0xFFFF) / 65535f;

                // the shader reads these through the vertex colour, which the engine treats as srgb so we pre encode it
                var data = Color.ToSrgb(new Color(mask / 255f, intensity, heat, Math.Max(seed, 0.01f)));

                AddTileQuad(drawHandle, tile, tileSize, data);
            }
        }

        FlushQuads(drawHandle);
    }

    // #Cythisiax Added - snapshot an explosion's tiles when it ends so its fire can burn down instead of vanishing
    public void AddBurnDown(ExplosionVisualsComponent visuals, ExplosionVisualsTexturesComponent textures)
    {
        if (visuals.Epicenter.MapId == MapId.Nullspace)
            return;

        var scale = Math.Max(textures.IntensityPerState * Math.Max(textures.FireFrames.Count, 1), 0.001f);
        var strongest = 0f;
        foreach (var value in visuals.Intensity)
        {
            strongest = Math.Max(strongest, value);
        }

        var burn = new BurnDown
        {
            Map = visuals.Epicenter.MapId,
            Start = (float) _timing.RealTime.TotalSeconds,
            Intensity = Math.Clamp(strongest / scale, 0f, 1f),
            Tint = textures.FireColor ?? Color.White,
        };

        foreach (var (gridId, tileSets) in visuals.Tiles)
        {
            if (!_entMan.TryGetComponent(gridId, out MapGridComponent? grid))
                continue;

            var part = new BurnPart { Grid = gridId, TileSize = grid.TileSize };
            foreach (var list in tileSets.Values)
            {
                part.Tiles.UnionWith(list);
            }

            if (part.Tiles.Count > 0)
                burn.Parts.Add(part);
        }

        if (visuals.SpaceTiles != null)
        {
            var part = new BurnPart { SpaceMatrix = visuals.SpaceMatrix, TileSize = visuals.SpaceTileSize };
            foreach (var list in visuals.SpaceTiles.Values)
            {
                part.Tiles.UnionWith(list);
            }

            if (part.Tiles.Count > 0)
                burn.Parts.Add(part);
        }

        if (burn.Parts.Count == 0)
            return;

        if (_burnDowns.Count >= MaxBurnDowns)
            _burnDowns.RemoveAt(0);

        _burnDowns.Add(burn);
    }

    // #Cythisiax Added - draws the leftover fire, it shrinks into patches and goes out
    private void DrawBurnDowns(DrawingHandleWorld drawHandle, Box2Rotated worldBounds, MapId mapId, EntityQuery<TransformComponent> xforms)
    {
        if (_burnDowns.Count == 0)
            return;

        var now = (float) _timing.RealTime.TotalSeconds;
        _burnDowns.RemoveAll(b => now - b.Start >= BurnDownTime);

        foreach (var burn in _burnDowns)
        {
            if (burn.Map != mapId)
                continue;

            var left = Math.Clamp(1f - (now - burn.Start) / BurnDownTime, 0f, 1f);
            _fireShader.SetParameter("tint", new Vector3(burn.Tint.R, burn.Tint.G, burn.Tint.B));

            foreach (var part in burn.Parts)
            {
                Matrix3x2 worldMatrix;
                if (part.Grid is { } gridId)
                {
                    if (!xforms.TryGetComponent(gridId, out var xform))
                        continue;

                    worldMatrix = xform.GetWorldPositionRotationMatrixWithInv(xforms).WorldMatrix;
                }
                else
                {
                    worldMatrix = part.SpaceMatrix;
                }

                Matrix3x2.Invert(worldMatrix, out var inv);
                var bounds = inv.TransformBox(worldBounds).Enlarged(part.TileSize * 2);
                drawHandle.SetTransform(worldMatrix);

                _vertCount = 0;
                foreach (var tile in part.Tiles)
                {
                    var centre = (tile + Vector2Helpers.Half) * part.TileSize;
                    if (!bounds.Contains(centre))
                        continue;

                    var mask = NeighbourMask(part.Tiles, tile);
                    var seed = (((tile.X * 73856093) ^ (tile.Y * 19349663)) & 0xFFFF) / 65535f;
                    var data = Color.ToSrgb(new Color(mask / 255f, burn.Intensity, left, Math.Max(seed, 0.01f)));
                    AddTileQuad(drawHandle, tile, part.TileSize, data);
                }

                FlushQuads(drawHandle);
            }
        }
    }

    // #Cythisiax Added - sides N 1, E 2, S 4, W 8 then corners NE 16, SE 32, SW 64, NW 128
    private static int NeighbourMask(HashSet<Vector2i> lit, Vector2i tile)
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

    private HashSet<Vector2i> GetLitTiles(Dictionary<int, List<Vector2i>> tileSets, int index)
    {
        _seenThisFrame.Add(tileSets);

        if (!_litCaches.TryGetValue(tileSets, out var cache))
        {
            cache = new LitCache();
            _litCaches[tileSets] = cache;
        }

        // explosion went backwards somehow, start over
        if (index < cache.Index)
        {
            cache.Tiles.Clear();
            cache.Index = -1;
        }

        for (var j = cache.Index + 1; j <= index; j++)
        {
            if (!tileSets.TryGetValue(j, out var tiles))
                continue;

            foreach (var tile in tiles)
            {
                cache.Tiles.Add(tile);
            }
        }

        cache.Index = index;
        return cache.Tiles;
    }

    private void AddTileQuad(DrawingHandleWorld drawHandle, Vector2i tile, ushort tileSize, Color data)
    {
        if (_vertCount + 6 > _verts.Length)
            FlushQuads(drawHandle);

        // uv is the tile corner in grid space, uv2 is the spot inside the tile, 0 to 1 is the tile and the rest is overhang
        var corner = new Vector2(tile.X, tile.Y);
        var x0 = -OverSide;
        var x1 = 1f + OverSide;
        var y0 = -OverBottom;
        var y1 = 1f + OverTop;

        var bl = Vertex(corner, x0, y0, tileSize, data);
        var br = Vertex(corner, x1, y0, tileSize, data);
        var tr = Vertex(corner, x1, y1, tileSize, data);
        var tl = Vertex(corner, x0, y1, tileSize, data);

        _verts[_vertCount++] = bl;
        _verts[_vertCount++] = br;
        _verts[_vertCount++] = tr;
        _verts[_vertCount++] = bl;
        _verts[_vertCount++] = tr;
        _verts[_vertCount++] = tl;
    }

    private static DrawVertexUV2DColor Vertex(Vector2 corner, float lx, float ly, ushort tileSize, Color data)
    {
        return new DrawVertexUV2DColor
        {
            Position = (corner + new Vector2(lx, ly)) * tileSize,
            UV = corner,
            UV2 = new Vector2(lx, ly),
            Color = data,
        };
    }

    private void FlushQuads(DrawingHandleWorld drawHandle)
    {
        if (_vertCount == 0)
            return;

        drawHandle.DrawPrimitives(
            DrawPrimitiveTopology.TriangleList,
            Texture.White,
            new ReadOnlySpan<DrawVertexUV2DColor>(_verts, 0, _vertCount));

        _vertCount = 0;
    }
}
