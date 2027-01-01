using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameStates;
using Robust.Shared.Timing;

namespace OpenDreamClient.Rendering;

internal sealed partial class DMISpriteSystem : EntitySystem {
    [Dependency] private IDreamInterfaceManager _interfaceManager = default!;
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private ClientAppearanceSystem _appearanceSystem = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private ClientMobSystem _clientMobSystem = default!;
    [Dependency] private EntityLookupSystem _lookupSystem = default!;
    [Dependency] private TransformSystem _transformSystem = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private ClientScreenOverlaySystem _screenOverlaySystem = default!;

    public RenderTargetPool RenderTargetPool = default!;

    /// <summary>
    /// Every sprite with opacity, wherever it is
    /// </summary>
    public readonly HashSet<EntityUid> OpaqueEntities = new();

    /// <summary>
    /// Every sprite with OPENDREAM_GLOW, wherever it is
    /// </summary>
    public readonly HashSet<EntityUid> GlowingEntities = new();

    private EntityQuery<DMISpriteComponent> _spriteQuery;
    private DreamViewOverlay _mapOverlay = default!;
    private readonly List<SecondaryMapView> _secondaryMaps = new();

    public override void Initialize() {
        SubscribeLocalEvent<DMISpriteComponent, ComponentAdd>(HandleComponentAdd);
        SubscribeLocalEvent<DMISpriteComponent, ComponentHandleState>(HandleComponentState);
        SubscribeLocalEvent<DMISpriteComponent, ComponentRemove>(HandleComponentRemove);
        SubscribeLocalEvent<TransformComponent, MoveEvent>(HandleTransformMove);
        SubscribeLocalEvent<TileChangedEvent>(HandleTileChanged);
        SubscribeLocalEvent<DreamSkiesComponent, AfterAutoHandleStateEvent>(HandleSkiesChanged);
        SubscribeLocalEvent<DreamSkiesComponent, ComponentRemove>(HandleSkiesRemoved);

        RenderTargetPool = new(_clyde);
        _spriteQuery = _entityManager.GetEntityQuery<DMISpriteComponent>();
        _mapOverlay = new DreamViewOverlay(RenderTargetPool);
        _overlayManager.AddOverlay(_mapOverlay);
    }

    /// <summary>
    /// Starts drawing a map control other than the default one, see <see cref="SecondaryMapView"/>
    /// </summary>
    public SecondaryMapView AddSecondaryMap(ControlMap control) {
        var view = new SecondaryMapView(control);

        control.Viewport.Eye = view.Eye;
        _secondaryMaps.Add(view);
        _mapOverlay.AddSecondaryMap(view);
        return view;
    }

    /// <inheritdoc cref="DreamViewOverlay.DrawScreenTexts"/>
    public void DrawScreenTexts(DrawingHandleScreen handle, UIBox2i view) {
        _mapOverlay.DrawScreenTexts(handle, view);
    }

    public void RemoveSecondaryMap(SecondaryMapView view) {
        if (!_secondaryMaps.Remove(view))
            return;

        _mapOverlay.RemoveSecondaryMap(view);
    }

    public override void FrameUpdate(float frameTime) {
        // Size each secondary map's view to its screen objects, as they come and go
        foreach (var view in _secondaryMaps) {
            if (!view.Control.Viewport.VisibleInTree)
                continue;

            view.Eye.Position = _eyeManager.CurrentEye.Position;

            var (origin, size) = SecondaryMapView.GetExtent(GetSecondaryMapObjects(view.MapId));
            view.Origin = origin;
            view.Size = size;
            view.Control.SetSecondaryViewSize(size);
        }
    }

    /// <summary>
    /// The screen_locs of the screen objects on a secondary map, and their icons' sizes in tiles
    /// </summary>
    private IEnumerable<(ScreenLocation, Vector2i)> GetSecondaryMapObjects(string mapId) {
        var iconSize = _interfaceManager.IconSize;

        foreach (var uid in _screenOverlaySystem.ScreenObjects) {
            if (!_spriteQuery.TryGetComponent(uid, out var sprite) || sprite.ScreenLocation is not { MapControl: { } mapControl } location)
                continue;
            if (!mapControl.Equals(mapId, StringComparison.OrdinalIgnoreCase)) // screen_locs are read upper-cased
                continue;

            var dmiSize = sprite.Icon.DMI?.IconSize ?? new Vector2i(iconSize, iconSize);
            yield return (location, new Vector2i((dmiSize.X + iconSize - 1) / iconSize, (dmiSize.Y + iconSize - 1) / iconSize));
        }
    }

    public override void Shutdown() {
        // The interface outlasts this, and only removes its maps afterwards
        foreach (var view in _secondaryMaps) {
            _mapOverlay.RemoveSecondaryMap(view);
            view.Control.Viewport.Eye = null; // Or it goes on drawing a map that's gone
        }

        _secondaryMaps.Clear();

        RenderTargetPool = default!;
        _overlayManager.RemoveOverlay<DreamViewOverlay>();
        _mapOverlay.Dispose();
        _mapOverlay = default!;
    }

    /// <summary>
    /// Checks if a sprite should be visible to the player<br/>
    /// Checks the appearance's invisibility, if it's inside the given AABB, and whether it's parented to another entity
    /// </summary>
    /// <param name="sprite">The sprite to check</param>
    /// <param name="transform">The entity's transform, the parent check is skipped if this is null</param>
    /// <param name="seeInvisibility">The eye's see_invisibility var</param>
    /// <param name="worldAABB">The box visible to the viewport</param>
    public bool IsVisible(DMISpriteComponent sprite, TransformComponent? transform, int? seeInvisibility, Box2? worldAABB) {
        var icon = sprite.Icon;
        if (icon.Appearance?.Invisibility > seeInvisibility)
            return false;

        if (transform != null) {
            if (worldAABB != null) {
                Box2? aabb = null;
                icon.GetWorldAABB(_transformSystem.GetWorldPosition(transform), ref aabb);
                if (aabb.HasValue && !worldAABB.Value.Intersects(aabb.Value))
                    return false;
            }

            //Only render movables not inside another movable's contents (parented to the grid)
            //TODO: Use RobustToolbox's container system/components?
            if (transform.ParentUid != transform.GridUid)
                return false;
        }

        return true;
    }

    private void OnIconSizeChanged(EntityUid uid) {
        if (!_entityManager.TryGetComponent<TransformComponent>(uid, out var transform))
            return;

        _lookupSystem.FindAndAddToEntityTree(uid, xform: transform);
    }

    private void OnIconOpacityChanged(EntityUid uid, DMISpriteComponent component) {
        if (component.Icon.Appearance?.Opacity is true)
            OpaqueEntities.Add(uid);
        else
            OpaqueEntities.Remove(uid);

        _mapOverlay.DirtyTileVisibility(); // The appearance may have come later than the component's state
    }

    private void HandleComponentAdd(EntityUid uid, DMISpriteComponent component, ref ComponentAdd args) {
        component.Icon = new DreamIcon(RenderTargetPool, _interfaceManager, _gameTiming, _clyde, _appearanceSystem);
        component.Icon.SizeChanged += () => OnIconSizeChanged(uid);
        component.Icon.OpacityChanged += () => OnIconOpacityChanged(uid, component);
        component.Icon.GlowChanged += () => {
            if (component.Icon.Appearance?.Glows is true)
                GlowingEntities.Add(uid);
            else
                GlowingEntities.Remove(uid);
        };
    }

    private void HandleComponentState(EntityUid uid, DMISpriteComponent component, ref ComponentHandleState args) {
        SharedDMISpriteComponent.DMISpriteComponentState? state = (SharedDMISpriteComponent.DMISpriteComponentState?)args.Current;
        if (state == null)
            return;

        _mapOverlay.DirtyTileVisibility(); // Our icon's opacity may have changed
        component.ScreenLocation = state.ScreenLocation;
        component.Icon.SetAppearance(state.AppearanceId);

        // A replay that went back to before its last animation plays them again
        if (component.LastAnimateCall.Time > _gameTiming.CurTime + TimeSpan.FromSeconds(1)) {
            component.LastAnimateCall = default;
            component.Icon.EndAnimations();
        }

        foreach (var call in state.Animations ?? []) {
            if (call.Number <= component.LastAnimateCall.Number)
                continue;

            component.LastAnimateCall = call;
            component.Icon.Animate(call);
        }
    }

    private void HandleTransformMove(EntityUid uid, TransformComponent component, ref MoveEvent args) {
        if (!_spriteQuery.TryGetComponent(uid, out var sprite))
            return;

        var appearance = sprite.Icon.Appearance;
        if (appearance?.Opacity is true || appearance?.Luminosity > 0 || uid == _clientMobSystem.Eye)
            _mapOverlay.DirtyTileVisibility(appearance?.Opacity is true); // A movable with opacity=TRUE or luminosity, or our eye, has moved
    }

    private void HandleTileChanged(ref TileChangedEvent ev) {
        _mapOverlay.DirtyTileVisibility();
    }

    /// <summary>
    /// A turf's appearance arrived after the turf was on the map, so it may block sight or give light now
    /// </summary>
    public void OnTurfAppearanceLoaded() {
        _mapOverlay.DirtyTileVisibility();
    }

    // Skies make the tiles under them visible in the dark
    private void HandleSkiesChanged(Entity<DreamSkiesComponent> ent, ref AfterAutoHandleStateEvent args) {
        _mapOverlay.DirtyTileVisibility(false);
    }

    private void HandleSkiesRemoved(Entity<DreamSkiesComponent> ent, ref ComponentRemove args) {
        _mapOverlay.DirtyTileVisibility(false);
    }

    private void HandleComponentRemove(EntityUid uid, DMISpriteComponent component, ref ComponentRemove args) {
        OpaqueEntities.Remove(uid);
        GlowingEntities.Remove(uid);
        component.Icon.Dispose();
    }
}
