using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace OpenDreamClient.Rendering;

internal partial class DreamViewOverlay {
    private ViewAlgorithm.Tile?[,]? _tileInfo;
    private bool _tileInfoDirty;

    // Our mob's see_in_dark the tiles were last worked out with, or null if lighting was ignored
    private int? _tileInfoSeeInDark;

    private View? _lastView;
    private readonly SightLines _sightLines = new(); // For IsInShadow()

    /// <summary>
    /// Where the last frame was seen from
    /// </summary>
    private sealed record View(EntityUid? Mob, EntityUid GridUid, MapGridComponent Grid, Vector2i EyeTile, Vector2 EyePosition, SightFlags Sight);

    /// <summary>
    /// Whether the player sees the turf at a point on the map, rather than the black of what's dark or out of sight
    /// </summary>
    public bool SeesTurfAt(Vector2 point) {
        if (_lastView is not { } view || (view.Sight & SightFlags.Blind) != 0)
            return false;
        if ((view.Sight & SightFlags.SeeTurfs) != 0)
            return true;

        UpdateSightLines(view);
        var offset = point - EyeTileCorner(view);
        return IsTileDrawn(new Vector2i((int)MathF.Floor(offset.X), (int)MathF.Floor(offset.Y))) && !IsInShadow(view, point);
    }

    /// <summary>
    /// Whether the player sees a movable at a point on the map that its icon covers
    /// </summary>
    public bool SeesMovableAt(EntityUid movable, Vector2 point) {
        if (_lastView is not { } view)
            return false;

        UpdateSightLines(view);
        return SeesMovableAt(view, movable, point);
    }

    /// <summary>
    /// The same, for many at once: <see cref="UpdateSightLines"/> goes before them
    /// </summary>
    private bool SeesMovableAt(View view, EntityUid movable, Vector2 point) {
        if ((view.Sight & SightFlags.Blind) != 0)
            return false;
        if (SightSeesEverywhere(movable, view.Mob, view.Sight))
            return true;

        var tile = _mapSystem.WorldToTile(view.GridUid, view.Grid, _transformSystem.GetWorldPosition(movable));
        return IsTileDrawn(tile - view.EyeTile) && !IsInShadow(view, point);
    }

    /// <summary>
    /// Has <see cref="IsInShadow(View, Vector2)"/> go by what the player sees now
    /// </summary>
    private void UpdateSightLines(View view) {
        if (_shadowMaskActive && _tileInfo != null)
            _sightLines.Update(_tileInfo, _tileViewRange.Center + Vector2i.One, view.EyePosition - EyeTileCorner(view));
    }

    /// <summary>
    /// Whether a point is hidden by the shadow mask, see DreamViewOverlay.Shadows.cs. <see cref="UpdateSightLines"/> goes
    /// before it.
    /// </summary>
    private bool IsInShadow(View view, Vector2 point) {
        if (!_shadowMaskActive || _tileInfo == null)
            return false;

        var offset = point - EyeTileCorner(view);
        var index = new Vector2i((int)MathF.Floor(offset.X), (int)MathF.Floor(offset.Y)) + _tileViewRange.Center + Vector2i.One;
        if (index.X < 0 || index.Y < 0 || index.X >= _tileInfo.GetLength(0) || index.Y >= _tileInfo.GetLength(1) ||
            _tileInfo[index.X, index.Y] is not { } tile)
            return true;
        if (tile.Opaque) // Shown whole or not at all
            return !tile.IsVisible;
        if (!IsTileLit(tile))
            return true;

        return !_sightLines.Sees(offset);
    }

    /// <summary>
    /// The bottom-left corner of the eye's turf, as turfs are drawn
    /// </summary>
    private Vector2 EyeTileCorner(View view) {
        return _mapSystem.GridTileToWorld(view.GridUid, view.Grid, view.EyeTile).Position - Vector2.One;
    }

    /// <param name="offset">The tile, from the eye's</param>
    private bool IsTileDrawn(Vector2i offset) {
        var index = offset + _tileViewRange.Center + Vector2i.One;

        return _tileInfo != null && index is { X: >= 0, Y: >= 0 } &&
               index.X < _tileInfo.GetLength(0) && index.Y < _tileInfo.GetLength(1) &&
               _tileInfo[index.X, index.Y] is { } tile && IsTileDrawn(tile);
    }

    /// <param name="opacityChanged">What stops light may have changed, and not just what gives off light or where the eye is</param>
    public void DirtyTileVisibility(bool opacityChanged = true) {
        _tileInfoDirty = true;
        _lightWallsDirty |= opacityChanged;
        foreach (var renderer in _secondaryMapRenderers.Values) // Their lightmaps see the same walls
            renderer.DirtyTileVisibility(opacityChanged);
    }

    /// <param name="seeInDark">Our mob's see_in_dark, or null to ignore lighting (we have no mob)</param>
    private ViewAlgorithm.Tile?[,] CalculateTileVisibility(EntityUid gridUid, MapGridComponent grid, TileRef eyeTile, int seeVis, int? seeInDark) {
        using var _ = _prof.Group("visible turfs");

        var viewRange = _tileViewRange; // The view, or what the 3D camera sees
        if (_tileInfo == null || _tileInfo.GetLength(0) != viewRange.Width + 2 ||
            _tileInfo.GetLength(1) != viewRange.Height + 2) {
            // _tileInfo hasn't been created yet or view range has changed, so create a new array.
            // Leave a 1 tile buffer on each side
            _tileInfo = new ViewAlgorithm.Tile[viewRange.Width + 2, viewRange.Height + 2];
            _tileInfoDirty = true;
        }

        if (seeInDark != _tileInfoSeeInDark) {
            _tileInfoSeeInDark = seeInDark;
            _tileInfoDirty = true;
        }

        // client.eye can go to something else without anything moving
        if (_lastView?.EyeTile != eyeTile.GridIndices || _lastView.GridUid != gridUid)
            _tileInfoDirty = true;

        if (!_tileInfoDirty)
            return _tileInfo;

        // Tiles off the edge of the map aren't overwritten below
        Array.Clear(_tileInfo);

        // Tiles outdoors under a sky with light are lit, as the server has them in view()
        var skies = _entityManager.GetComponentOrNull<DreamSkiesComponent>(gridUid)?.Skies ?? [];

        var eyeWorldPos = _mapSystem.GridTileToWorld(gridUid, grid, eyeTile.GridIndices);
        var tileRefs = _mapSystem.GetTilesEnumerator(gridUid, grid,
            Box2.CenteredAround(eyeWorldPos.Position, new Vector2(_tileInfo.GetLength(0), _tileInfo.GetLength(1))));

        // Gather up all the data the view algorithm needs
        while (tileRefs.MoveNext(out var tileRef)) {
            var delta = tileRef.GridIndices - eyeTile.GridIndices;
            int xIndex = delta.X + viewRange.CenterX + 1;
            int yIndex = delta.Y + viewRange.CenterY + 1;
            if (xIndex < 0 || yIndex < 0 || xIndex >= _tileInfo.GetLength(0) || yIndex >= _tileInfo.GetLength(1))
                continue;

            // A turf's appearance can come after the turf, as when a shuttle lands on new turfs. Until it does the turf
            // counts as a clear floor without light, like most turfs, so it doesn't hide what's on it or cast a shadow
            // over the tiles behind it. Its arrival works the tiles out again, see ClientAppearanceSystem.GetTurfIcon().
            var appearance = _appearanceSystem.GetTurfIcon((uint)tileRef.Tile.TypeId).Appearance;
            var opaque = appearance?.Opacity ?? false;

            var lit = (tileRef.Tile.Flags & DreamTileFlags.AreaLit) != 0;
            if (!lit && (tileRef.Tile.Flags & DreamTileFlags.Outdoors) != 0) {
                var sky = DreamSkiesComponent.SkyOver(skies, tileRef.GridIndices);
                lit = sky != -1 && skies[sky].IsLit;
            }

            lit |= IsSeenByLight(new(xIndex, yIndex));

            var tile = new ViewAlgorithm.Tile {
                Opaque = opaque,
                OpaqueTurf = opaque,
                Luminosity = appearance?.Luminosity ?? 0,
                Lit = lit,
                DeltaX = delta.X,
                DeltaY = delta.Y
            };

            _tileInfo[xIndex, yIndex] = tile;
        }

        // Apply entities' opacity and luminosity
        foreach (EntityUid entity in EntitiesInView) {
            // TODO use a sprite tree.
            if (!_spriteQuery.TryGetComponent(entity, out var sprite))
                continue;

            // Things inside other things neither block sight nor light up the tile
            var transform = _xformQuery.GetComponent(entity);
            if (!_spriteSystem.IsVisible(sprite, transform, null, null))
                continue;

            var entityAppearance = sprite.Icon.Appearance;
            if (entityAppearance == null) //appearance hasn't loaded yet
                continue;

            // Invisible things still give light (vg's lighting overlays are invisible to some mobs)
            var blocksSight = entityAppearance.Opacity && entityAppearance.Invisibility <= seeVis;
            if (!blocksSight && entityAppearance.Luminosity <= 0)
                continue;

            var worldPos = _transformSystem.GetWorldPosition(transform);
            var tilePos = _mapSystem.WorldToTile(gridUid, grid, worldPos) - eyeTile.GridIndices + viewRange.Center + 1;
            if (tilePos.X < 0 || tilePos.Y < 0 || tilePos.X >= _tileInfo.GetLength(0) ||
                tilePos.Y >= _tileInfo.GetLength(1))
                continue;

            var tile = _tileInfo[tilePos.X, tilePos.Y];
            if (tile != null) {
                tile.Opaque |= blocksSight;
                tile.Luminosity = Math.Max(tile.Luminosity, entityAppearance.Luminosity);
            }
        }

        ViewAlgorithm.CalculateVisibility(_tileInfo, ignoreLight: seeInDark == null, seeInDark ?? 0);
        _tileInfoDirty = false;
        return _tileInfo;
    }
}
