using System.Diagnostics.CodeAnalysis;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace OpenDreamClient.Rendering;

/// <summary>
/// Map controls other than the default one (<see cref="SecondaryMapView"/>), and the turfs in vis_contents they show
/// </summary>
internal sealed partial class DreamViewOverlay {
    /// <summary>
    /// The secondary map this draws. Null for the overlay that draws the default map, which hands each secondary map's
    /// viewport to one of these: the overlay manager takes one overlay of a type, and each view needs its own planes.
    /// </summary>
    private SecondaryMapView? _secondaryMap;

    /// <summary>What draws each open secondary map, by the eye of its viewport</summary>
    private readonly Dictionary<IEye, DreamViewOverlay> _secondaryMapRenderers = new();

    /// <summary>Renderers of secondary maps that were closed, to draw the next ones</summary>
    private readonly Stack<DreamViewOverlay> _unusedSecondaryMapRenderers = new();

    private readonly HashSet<Vector2i> _visTurfTiles = new();
    private readonly HashSet<EntityUid> _visTurfEntities = new();
    private bool _collectingVisTurfs;

    /// <summary>What <see cref="UpdateLightmap"/> is given for a secondary map, which shows every turf it has</summary>
    private ViewAlgorithm.Tile?[,] _visTurfLightTiles = new ViewAlgorithm.Tile?[0, 0];

    public void AddSecondaryMap(SecondaryMapView view) {
        if (!_unusedSecondaryMapRenderers.TryPop(out var renderer))
            renderer = new DreamViewOverlay(_renderTargetPool);

        renderer._secondaryMap = view;
        renderer._lightWallsDirty = true; // Walls may have changed while it waited
        _secondaryMapRenderers[view.Eye] = renderer;
    }

    public void RemoveSecondaryMap(SecondaryMapView view) {
        if (!_secondaryMapRenderers.Remove(view.Eye, out var renderer))
            return;

        renderer._secondaryMap = null;
        renderer.ReleaseRenderTargets();
        renderer._keepTogetherCache.EndFrame(); // Nothing's been drawn since the last time, so this lets go of them all
        _unusedSecondaryMapRenderers.Push(renderer);
    }

    /// <returns>Whether the viewport being drawn is a secondary map's, which was drawn</returns>
    private bool TryDrawSecondaryMap(in OverlayDrawArgs args) {
        if (_secondaryMapRenderers.Count == 0 || args.Viewport.Eye is not { } eye ||
            !_secondaryMapRenderers.TryGetValue(eye, out var renderer))
            return false;

        renderer.DrawSecondaryMap(args);
        return true;
    }

    /// <summary>
    /// Draws the screen objects on <see cref="_secondaryMap"/>, and nothing the client's eye sees
    /// </summary>
    private void DrawSecondaryMap(in OverlayDrawArgs args) {
        using var _ = _prof.Group("Dream View Overlay: secondary map");

        var view = _secondaryMap!;
        var viewportSize = (Vector2i)(args.Viewport.Size / args.Viewport.RenderScale);
        var worldHandle = args.WorldHandle;
        var worldAABB = args.WorldAABB;

        // See invisible things as the client's mob does
        var seeVis = _mobSightQuery.TryGetComponent(_clientMobSystem.Mob, out var mobSight) ? mobSight.SeeInvisibility : (sbyte)127;

        try {
            RefreshRenderTargets(viewportSize, viewportSize);
            UpdateSecondaryLightmap(worldHandle, view, seeVis);
            _visTurfTiles.Clear();
            CollectSecondaryMapSprites(view, worldAABB, seeVis);
            UpdateWeatherTiles((tile, _, _) => _visTurfTiles.Contains(tile));
            ClearPlanes();
            ProcessSprites(worldHandle, viewportSize, worldAABB);
            DrawPlanes(worldHandle, worldAABB, _baseRenderTarget!);

            worldHandle.UseShader(RenderedToScreenInstance);
            worldHandle.DrawTextureRect(_baseRenderTarget!.Texture,
                Box2.FromDimensions(worldAABB.BottomLeft, (Vector2)viewportSize / EyeManager.PixelsPerMeter));
            worldHandle.UseShader(null);
        } catch (Exception e) {
            _sawmill.Error($"Error occurred while rendering map \"{view.MapId}\". Error details:\n{e.Message}\n{e.StackTrace}");
        }

        // Filters are cleaned up by the default map's overlay, which sees what this one used
        RenderSourceLookup.Clear();
        RenderSourceLayers.Clear();
        _mapTextTextures.EndFrame();
        _keepTogetherCache.EndFrame();
        _renderTargetPool.HandleEndOfFrame();
        while (_rendererMetaDataToReturn.Count > 0)
            _rendererMetaDataRental.Push(_rendererMetaDataToReturn.Pop());
    }

    private void CollectSecondaryMapSprites(SecondaryMapView view, Box2 worldAABB, sbyte seeVis) {
        Sprites.Clear();

        // Screen positions are from the bottom-left of what the map shows
        var viewOffset = worldAABB.BottomLeft - view.Origin;
        var viewRange = new ViewRange(view.Size.X, view.Size.Y);

        foreach (EntityUid uid in _screenOverlaySystem.ScreenObjects) {
            if (!_spriteQuery.TryGetComponent(uid, out var sprite) || sprite.ScreenLocation is not { MapControl: { } mapControl } location)
                continue;
            if (!mapControl.Equals(view.MapId, StringComparison.OrdinalIgnoreCase)) // screen_locs are read upper-cased
                continue;
            if (!_spriteSystem.IsVisible(sprite, null, seeVis, null))
                continue;

            var flick = _appearanceSystem.GetMovableFlick(uid);
            Vector2i dmiIconSize = sprite.Icon.DMI?.IconSize ?? new(IconSize, IconSize);
            Vector2 position = location.GetViewPosition(viewOffset, viewRange, IconSize, dmiIconSize);
            Vector2 iconSize = sprite.Icon.DMI == null ? Vector2.Zero : sprite.Icon.DMI.IconSize / (float)IconSize;
            Vector2i repeat = location.GetRepeat(viewRange);
            for (int x = 0; x < repeat.X; x++) {
                for (int y = 0; y < repeat.Y; y++) {
                    int tValue = 0;
                    ProcessIconComponents(sprite.Icon, position + iconSize * new Vector2(x, y), uid, true, false, ref tValue, Sprites, seeVis, flick: flick);
                }
            }
        }

        Sprites.Sort();
    }

    /// <summary>
    /// Lights the turfs a camera shows as the default map's are lit (OD-native lighting): a lightmap over the turfs in the
    /// first of the map's screen objects that has some
    /// </summary>
    private void UpdateSecondaryLightmap(DrawingHandleWorld handle, SecondaryMapView view, sbyte seeVis) {
        foreach (EntityUid uid in _screenOverlaySystem.ScreenObjects) {
            if (!_spriteQuery.TryGetComponent(uid, out var sprite) || sprite.ScreenLocation?.MapControl is not { } mapControl ||
                !mapControl.Equals(view.MapId, StringComparison.OrdinalIgnoreCase) ||
                sprite.Icon.Appearance is not { VisTurfs.Length: > 0 } appearance ||
                !TryFindVisTurfGrid(appearance.VisTurfs, out _, out var lowestTile, out var highestTile, out var gridUid, out var grid))
                continue;

            var size = highestTile - lowestTile + Vector2i.One;
            _tileViewRange = new ViewRange(size.X, size.Y);
            if (_visTurfLightTiles.GetLength(0) != size.X + 2 || _visTurfLightTiles.GetLength(1) != size.Y + 2)
                _visTurfLightTiles = new ViewAlgorithm.Tile?[size.X + 2, size.Y + 2];

            _visTurfTiles.Clear();
            if (WantsGlow) { // Which of what glows the camera sees
                foreach (var turf in appearance.VisTurfs) {
                    if (turf.Z == appearance.VisTurfs[0].Z)
                        _visTurfTiles.Add(new Vector2i(turf.X, turf.Y));
                }
            }

            // The camera is about in the middle of the turfs it sees, and sees all of them
            var eyePosition = new Vector2(lowestTile.X + highestTile.X, lowestTile.Y + highestTile.Y) / 2f;
            UpdateTileLight(gridUid, grid, lowestTile + _tileViewRange.Center);
            UpdateLightmap(handle, eyePosition, _visTurfLightTiles, seeTurfs: true, seeVis);
            return;
        }

        _lightmapActive = false;
        _weather = default;
    }

    /// <summary>
    /// Disposes of the render targets, for a renderer that waits to draw another secondary map
    /// </summary>
    private void ReleaseRenderTargets() {
        foreach (var plane in Planes.Values)
            plane.Dispose();

        Planes.Clear();
        _baseRenderTarget?.Dispose();
        _baseRenderTarget = null;
        _mouseMapRenderTarget?.Dispose();
        _mouseMapRenderTarget = null;
    }

    /// <summary>
    /// Adds the turfs in an atom's vis_contents and what's on them. As in BYOND, they lie as they do on the map, with
    /// the lowest x and y where the atom is. What's on them is drawn as far as this client knows it, which for a screen
    /// object is everything (ServerScreenOverlaySystem sends it).
    /// </summary>
    private void ProcessVisTurfs(VisTurf[] visTurfs, RendererMetaData parent, bool isScreen, ref int tieBreaker, List<RendererMetaData> result, sbyte seeVis) {
        // A turf with turfs in its vis_contents would show itself forever
        if (_collectingVisTurfs)
            return;

        if (!TryFindVisTurfGrid(visTurfs, out var z, out var lowestTile, out var highestTile, out var gridUid, out var grid))
            return;

        _collectingVisTurfs = true;
        try {
            ProcessVisTurfs(visTurfs, z, lowestTile, highestTile, new MapId(z), gridUid, grid, parent, isScreen, ref tieBreaker, result, seeVis);
        } finally {
            _collectingVisTurfs = false;
        }
    }

    /// <summary>
    /// The turfs in vis_contents that are shown: those on the first one's z-level, as a camera's are
    /// </summary>
    /// <returns>False if the client has no such z-level</returns>
    private bool TryFindVisTurfGrid(VisTurf[] visTurfs, out int z, out Vector2i lowestTile, out Vector2i highestTile,
        out EntityUid gridUid, [NotNullWhen(true)] out MapGridComponent? grid) {
        z = visTurfs[0].Z;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var turf in visTurfs) {
            if (turf.Z != z)
                continue;

            minX = Math.Min(minX, turf.X);
            minY = Math.Min(minY, turf.Y);
            maxX = Math.Max(maxX, turf.X);
            maxY = Math.Max(maxY, turf.Y);
        }

        lowestTile = new Vector2i(minX, minY);
        highestTile = new Vector2i(maxX, maxY);
        gridUid = EntityUid.Invalid;
        grid = null;
        var mapId = new MapId(z);
        return _mapSystem.MapExists(mapId) &&
               _mapSystem.TryFindGridAt(new MapCoordinates(new Vector2(minX + 0.5f, minY + 0.5f), mapId), out gridUid, out grid);
    }

    private void ProcessVisTurfs(VisTurf[] visTurfs, int z, Vector2i lowestTile, Vector2i highestTile, MapId mapId, EntityUid gridUid,
        MapGridComponent grid, RendererMetaData parent, bool isScreen, ref int tieBreaker, List<RendererMetaData> result, sbyte seeVis) {
        // Where the lowest turf is drawn in the client's view, see CollectVisibleSprites()
        var origin = _mapSystem.GridTileToWorld(gridUid, grid, lowestTile).Position - Vector2.One;
        _visTurfOffset = origin - parent.Position;

        _visTurfTiles.Clear();
        foreach (var turf in visTurfs) {
            var tilePos = new Vector2i(turf.X, turf.Y);
            if (turf.Z != z || !_visTurfTiles.Add(tilePos))
                continue;

            var tileRef = _mapSystem.GetTileRef(gridUid, grid, tilePos);
            if (tileRef.Tile.IsEmpty)
                continue;

            var turfIcon = _appearanceSystem.GetTurfIcon((uint)tileRef.Tile.TypeId, tilePos.X, tilePos.Y, z);
            var worldPos = _mapSystem.GridTileToWorld(gridUid, grid, tilePos).Position - Vector2.One;
            var flick = _appearanceSystem.GetTurfFlick(tilePos.X, tilePos.Y, z);

            tieBreaker++;
            ProcessIconComponents(turfIcon, parent.Position + worldPos - origin, EntityUid.Invalid, isScreen, true, ref tieBreaker, result,
                seeVis, parent, turfCoords: new Vector3(tilePos.X, tilePos.Y, z), flick: flick);
        }

        // What's on the turfs
        var lookupBox = Box2.FromTwoPoints(origin, origin + (highestTile - lowestTile + Vector2i.One));
        _visTurfEntities.Clear();
        _lookupSystem.GetEntitiesIntersecting(mapId, lookupBox, _visTurfEntities, MapLookupFlags);
        foreach (var entity in _visTurfEntities) {
            if (!_spriteQuery.TryGetComponent(entity, out var sprite) || !_xformQuery.TryGetComponent(entity, out var transform))
                continue;
            if (!_spriteSystem.IsVisible(sprite, transform, seeVis, null))
                continue;

            var worldPos = _transformSystem.GetWorldPosition(transform);
            var entityTile = _mapSystem.WorldToTile(gridUid, grid, worldPos);
            if (!_visTurfTiles.Contains(entityTile))
                continue;

            tieBreaker++;
            var firstSprite = result.Count;
            ProcessIconComponents(sprite.Icon, parent.Position + worldPos - new Vector2(0.5f) - origin, entity, isScreen, true, ref tieBreaker,
                result, seeVis, parent, flick: _appearanceSystem.GetMovableFlick(entity));
            if (!_lightmapActive || gridUid == _lightmapGrid) // The lighting is the lightmap's, if it's of this z-level
                ShowLightmap(result, firstSprite, entityTile);
        }
    }
}
