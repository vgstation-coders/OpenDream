using System.Linq;
using OpenDreamClient.Interface;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using OpenDreamShared.Dream;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;
using OpenDreamShared.Rendering;
using OpenDreamClient.Rendering.Particles;
using OpenDreamClient.Rendering.View3D;
using OpenDreamClient.Resources;
using Robust.Client.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Profiling;
using Matrix3x2 = System.Numerics.Matrix3x2;
using Robust.Client.ResourceManagement;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Timing;

namespace OpenDreamClient.Rendering;

/// <summary>
/// Overlay for rendering world atoms
/// </summary>
internal sealed partial class DreamViewOverlay : Overlay {
    public static ShaderInstance ColorInstance = default!;

    /// <summary>
    /// Draws what's on one of our render targets (<see cref="RenderTargetPool.ColorFormat"/>) onto the screen or the interface
    /// </summary>
    public static ShaderInstance RenderedToScreenInstance = default!;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowWorld;

    public bool ScreenOverlayEnabled = true;
    public bool MouseMapRenderEnabled;

    public int IconSize => _interfaceManager.IconSize;
    public readonly Dictionary<int, DreamPlane> Planes = new();
    public readonly ShaderInstance BlockColorInstance;

    /// <summary>
    /// Draws a texture like an icon without a blend_mode. The engine's default shader doesn't work on our render targets.
    /// </summary>
    public ShaderInstance IconInstance => _blendModeInstances[BlendMode.Overlay];
    public readonly Dictionary<string, IRenderTexture> RenderSourceLookup = new();

    /// <summary>What each of <see cref="RenderSourceLookup"/> is made of</summary>
    public readonly Dictionary<string, TextureLayers> RenderSourceLayers = new();

    public readonly HashSet<EntityUid> EntitiesInView = new();

    private const LookupFlags MapLookupFlags = LookupFlags.Approximate | LookupFlags.Uncontained;

    [Dependency] private IDreamInterfaceManager _interfaceManager = default!;
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private ParticlesManager _particlesManager = default!;
    [Dependency] private IEntitySystemManager _entitySystemManager = default!;
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IPrototypeManager _protoManager = default!;
    [Dependency] private ProfManager _prof = default!;
    [Dependency] private IResourceCache _resourceCache = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IDreamResourceManager _dreamResources = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private ClientView3DRulesManager _view3DRules = default!;

    private readonly ConfigurationMultiSubscriptionBuilder _cvars;

    private readonly ISawmill _sawmill = Logger.GetSawmill("opendream.view");

    private readonly TransformSystem _transformSystem;
    private readonly MapSystem _mapSystem;
    private readonly EntityLookupSystem _lookupSystem;
    private readonly ClientAppearanceSystem _appearanceSystem;
    private readonly ClientScreenOverlaySystem _screenOverlaySystem;
    private readonly ClientMobSystem _clientMobSystem;
    private readonly ClientImagesSystem _imagesSystem;
    private readonly DMISpriteSystem _spriteSystem;

    private readonly EntityQuery<DMISpriteComponent> _spriteQuery;
    private readonly EntityQuery<TransformComponent> _xformQuery;
    private readonly EntityQuery<DreamMobSightComponent> _mobSightQuery;

    /// <summary>
    /// The sprites in view this frame
    /// </summary>
    public List<RendererMetaData> Sprites { get; } = new();

    private readonly Dictionary<string, RendererMetaData> _renderSourceSprites = new(); // For LinkPassMouse()

    /// <summary>
    /// Draw icons, and what's on our render targets, with each blend mode
    /// </summary>
    private readonly Dictionary<BlendMode, ShaderInstance> _blendModeInstances, _renderedBlendModeInstances;

    /// <summary>
    /// BLEND_MULTIPLY for an icon that's only on a render target for its color matrix
    /// </summary>
    private readonly ShaderInstance _multiplyMatrixInstance;

    /// <summary>
    /// Copies a KEEP_TOGETHER group as it is
    /// </summary>
    private readonly ShaderInstance _groupCopyInstance;

    /// <summary>
    /// What the KEEP_TOGETHER group being drawn looks like under the BLEND_INSET_OVERLAY sprite being added to it
    /// </summary>
    private Texture? _groupBehind;

    private IRenderTexture? _mouseMapRenderTarget;
    private IRenderTexture? _baseRenderTarget;
    private readonly RenderTargetPool _renderTargetPool;
    private readonly KeepTogetherCache _keepTogetherCache;
    private readonly Stack<RendererMetaData> _rendererMetaDataRental = new();
    private readonly Stack<RendererMetaData> _rendererMetaDataToReturn = new();
    private readonly MapTextTextures _mapTextTextures;

    private static readonly Matrix3x2 FlipMatrix = Matrix3x2.Identity with {
        M22 = -1
    };

    //Used for supressing the "No Literals" warning on shader index lookups
    private static class OdShaderId {
        public const string
            BlockColor = "blockcolor",
            Color = "color",
            BlendOverlay = "blend_overlay",
            BlendAdd = "blend_add",
            BlendSubtract = "blend_subtract",
            BlendMultiply = "blend_multiply",
            BlendInsetOverlay = "blend_inset_overlay",
            KeepTogether = "keep_together",
            Light = "light",
            Glow = "glow",
            Lightmap = "lightmap",
            PlaneColorMatrix = "plane_color_matrix",
            PlaneCoverage = "plane_coverage",
            RenderedToScreen = "rendered_to_screen",
            ShadowComposite = "shadow_composite",
            Silhouette = "silhouette",
            Weather = "weather",
            Water = "water";
    }

    public DreamViewOverlay(RenderTargetPool renderTargetPool) {
        IoCManager.InjectDependencies(this);
        _cvars = _configurationManager.SubscribeMultiple();
        _renderTargetPool = renderTargetPool;
        _keepTogetherCache = new(renderTargetPool);
        _transformSystem = _entitySystemManager.GetEntitySystem<TransformSystem>();
        _mapSystem = _entitySystemManager.GetEntitySystem<MapSystem>();
        _lookupSystem = _entitySystemManager.GetEntitySystem<EntityLookupSystem>();
        _appearanceSystem = _entitySystemManager.GetEntitySystem<ClientAppearanceSystem>();
        _screenOverlaySystem = _entitySystemManager.GetEntitySystem<ClientScreenOverlaySystem>();
        _clientMobSystem = _entitySystemManager.GetEntitySystem<ClientMobSystem>();
        _clientColorSystem = _entitySystemManager.GetEntitySystem<ClientColorSystem>();
        _imagesSystem = _entitySystemManager.GetEntitySystem<ClientImagesSystem>();
        _spriteSystem = _entitySystemManager.GetEntitySystem<DMISpriteSystem>();

        _spriteQuery = _entityManager.GetEntityQuery<DMISpriteComponent>();
        _xformQuery = _entityManager.GetEntityQuery<TransformComponent>();
        _mobSightQuery = _entityManager.GetEntityQuery<DreamMobSightComponent>();

        _sawmill.Debug("Loading shaders...");
        BlockColorInstance = _protoManager.Index<ShaderPrototype>(OdShaderId.BlockColor).InstanceUnique();
        ColorInstance = _protoManager.Index<ShaderPrototype>(OdShaderId.Color).InstanceUnique();
        RenderedToScreenInstance = _protoManager.Index<ShaderPrototype>(OdShaderId.RenderedToScreen).InstanceUnique();
        RenderedToScreenInstance.SetParameter("isRendered", true);
        _blendModeInstances = CreateBlendModeInstances(isRendered: false);
        _renderedBlendModeInstances = CreateBlendModeInstances(isRendered: true);
        _multiplyMatrixInstance = _renderedBlendModeInstances[BlendMode.Multiply].Duplicate();
        _multiplyMatrixInstance.SetParameter("colorInFull", true);
        _groupCopyInstance = _protoManager.Index<ShaderPrototype>(OdShaderId.KeepTogether).InstanceUnique();

        InitPlaneColors();
        InitShadows();
        InitLights();
        InitWeather();
        _silhouetteInstance = _protoManager.Index<ShaderPrototype>(OdShaderId.Silhouette).InstanceUnique();
        View3D = new(this, _view3DRules, _cvars, _configurationManager, _dreamResources, _gameTiming, _clyde, _textureMasks,
            _silhouetteInstance, _protoManager.Index<ShaderPrototype>(OdShaderId.Water).InstanceUnique(), () => DirtyTileVisibility());

        _mapTextTextures = new(new MapTextRenderer(_resourceCache, _configurationManager), _renderTargetPool, _protoManager, IconInstance);
    }

    private Dictionary<BlendMode, ShaderInstance> CreateBlendModeInstances(bool isRendered) {
        var instances = new Dictionary<BlendMode, ShaderInstance>(6) {
            {BlendMode.Default, _protoManager.Index<ShaderPrototype>(OdShaderId.BlendOverlay).InstanceUnique()}, //BLEND_DEFAULT (Same as BLEND_OVERLAY when there's no parent)
            {BlendMode.Overlay, _protoManager.Index<ShaderPrototype>(OdShaderId.BlendOverlay).InstanceUnique()}, //BLEND_OVERLAY
            {BlendMode.Add, _protoManager.Index<ShaderPrototype>(OdShaderId.BlendAdd).InstanceUnique()}, //BLEND_ADD
            {BlendMode.Subtract, _protoManager.Index<ShaderPrototype>(OdShaderId.BlendSubtract).InstanceUnique()}, //BLEND_SUBTRACT
            {BlendMode.Multiply, _protoManager.Index<ShaderPrototype>(OdShaderId.BlendMultiply).InstanceUnique()}, //BLEND_MULTIPLY
            {BlendMode.InsertOverlay, _protoManager.Index<ShaderPrototype>(OdShaderId.BlendInsetOverlay).InstanceUnique()} //BLEND_INSET_OVERLAY (Same as BLEND_OVERLAY outside of a KEEP_TOGETHER group)
        };

        // Set the default parameters for each blend mode
        foreach (var shader in instances.Values) {
            shader.SetParameter("colorMatrix", ColorMatrix.Identity.GetMatrix4());
            shader.SetParameter("offsetVector", ColorMatrix.Identity.GetOffsetVector());
            shader.SetParameter("isRendered", isRendered);
        }

        instances[BlendMode.Multiply].SetParameter("colorInFull", false);
        foreach (var blendMode in (BlendMode[])[BlendMode.Default, BlendMode.Overlay, BlendMode.Add, BlendMode.Subtract])
            instances[blendMode].SetParameter("hasPlaneColor", false); // Or it would stay as the last sprite had it
        return instances;
    }

    /// <summary>
    /// Stops listening for settings, which would keep this and every icon it has drawn loaded after leaving the server
    /// </summary>
    protected override void DisposeBehavior() {
        _cvars.Dispose();
        foreach (var renderer in _unusedSecondaryMapRenderers)
            renderer.Dispose();

        base.DisposeBehavior();
    }

    protected override void Draw(in OverlayDrawArgs args) {
        if (TryDrawSecondaryMap(args))
            return;

        using var _ = _prof.Group("Dream View Overlay");

        _screenTexts.Clear();

        var eye = _clientMobSystem.Eye;
        if (eye == null)
            return;

        //Main drawing of sprites happens here
        try {
            var viewportSize = (Vector2i)(args.Viewport.Size / args.Viewport.RenderScale);

            DrawAll(args, eye.Value, viewportSize);
        } catch (Exception e) {
            _sawmill.Error($"Error occurred while rendering frame. Error details:\n{e.Message}\n{e.StackTrace}");
        }

        _appearanceSystem.CleanUpUnusedFilters();
        _appearanceSystem.ResetFilterUsageFlags();

        RenderSourceLookup.Clear();
        RenderSourceLayers.Clear();

        _mapTextTextures.EndFrame();
        _keepTogetherCache.EndFrame();
        _renderTargetPool.HandleEndOfFrame();

        //RendererMetaData objects get reused instead of garbage collected
        while (_rendererMetaDataToReturn.Count > 0)
            _rendererMetaDataRental.Push(_rendererMetaDataToReturn.Pop());
    }

    private void DrawAll(OverlayDrawArgs args, EntityUid eye, Vector2i viewportSize) {
        if (!_xformQuery.TryGetComponent(eye, out var eyeTransform))
            return;

        var eyeCoords = _transformSystem.GetMapCoordinates(eye, eyeTransform);
        if (!_mapSystem.TryFindGridAt(eyeCoords, out var gridUid, out var grid))
            return;

        var mob = _clientMobSystem.Mob; // Our eye isn't always on it
        _mobSightQuery.TryGetComponent(mob, out var mobSight);
        var seeVis = mobSight?.SeeInvisibility ?? 127;
        var sight = mobSight?.Sight ?? 0;

        var worldHandle = args.WorldHandle;
        var worldAABB = args.WorldAABB;
        var eyeTile = _mapSystem.GetTileRef(gridUid, grid, eyeCoords);

        _clickableView = null; // Until it's all drawn
        _clickMapFilled = false;
        _drawnLayers = null;
        _rentedLayersUsed = 0;
        BeginView3D(worldAABB, eyeTile.GridIndices, eye);
        ViewScale = View3D.WantsFullResolution ? Math.Max(1, (int)MathF.Round(args.Viewport.RenderScale.X)) : 1;
        var targetSize = viewportSize * ViewScale;

        // Where map atoms are looked for. The 3D camera sees further than the 2D view.
        var lookupAABB = View3D.IsActive
            ? Box2.CenteredAround(eyeCoords.Position, new Vector2(_tileViewRange.Width + 2, _tileViewRange.Height + 2))
            : worldAABB.Scale(1.2f);

        using (_prof.Group("lookup")) {
            //TODO use a sprite tree.
            //the scaling is to attempt to prevent pop-in, by getting sprites that are *just* offscreen
            EntitiesInView.Clear(); // The lookup only adds to it
            _lookupSystem.GetEntitiesIntersecting(args.MapId, lookupAABB, EntitiesInView, MapLookupFlags);
        }

        UpdateTileLight(gridUid, grid, eyeTile.GridIndices);
        var tiles = CalculateTileVisibility(gridUid, grid, eyeTile, seeVis, mobSight?.SeeInDark);
        _lastView = new(mob, gridUid, grid, eyeTile.GridIndices, eyeCoords.Position, sight);

        RefreshRenderTargets(viewportSize, targetSize);

        // Line-of-sight shadows per pixel, which isn't BYOND behaviour (opendream.pixel_shadows)
        var pixelShadows = _pixelShadowsEnabled && (sight & SightFlags.Blind) == 0;
        _shadowMaskActive = pixelShadows && !View3D.IsActive;
        _shadowIgnoreLight = mobSight == null;

        if (_shadowMaskActive)
            DrawShadowMask(worldHandle, viewportSize, args.Viewport.Size, tiles, EyeTileCorner(_lastView), eyeCoords.Position, worldAABB);
        else if (View3D.IsActive)
            View3D.Sight.Update(pixelShadows, (sight & SightFlags.SeeTurfs) != 0, tiles, EyeTileCorner(_lastView), eyeCoords.Position);

        UpdateLightmap(worldHandle, eyeCoords.Position, tiles, (sight & SightFlags.SeeTurfs) != 0, seeVis);
        UpdateWeatherTiles((_, x, y) => (sight & SightFlags.Blind) == 0 &&
                                        ((sight & SightFlags.SeeTurfs) != 0 || (tiles[x, y] is { } seen && IsTileDrawn(seen))));
        DrawWeatherShades(worldHandle);

        CollectVisibleSprites(tiles, gridUid, grid, eyeTile, mob, seeVis, sight, worldAABB, lookupAABB);
        ApplyClientColor();
        ClearPlanes();
        ProcessSprites(worldHandle, targetSize, worldAABB);
        CollectScreenTexts(args.Viewport, viewportSize, worldAABB);

        //Final draw
        if (_shadowMaskActive) // What's shown in shadow
            DrawPlanes(worldHandle, worldAABB, _shadowHiddenRenderTarget!, skipShadowMasked: true);

        DrawPlanes(worldHandle, worldAABB, _baseRenderTarget!);
        if (MouseMapRenderEnabled)
            DrawMouseMap(worldHandle, viewportSize, worldAABB);

        _clickableView = (viewportSize, worldAABB);

        //At this point all the sprites have been rendered to the base target, now we just draw it to the viewport!
        if (_shadowMaskActive && !MouseMapRenderEnabled) {
            DrawShadowComposite(worldHandle, args.WorldAABB.BottomLeft);
            return;
        }

        // The base render target may have more pixels than the view, see ViewScale
        worldHandle.UseShader(MouseMapRenderEnabled ? null : RenderedToScreenInstance);
        worldHandle.DrawTextureRect(
            MouseMapRenderEnabled ? _mouseMapRenderTarget!.Texture : _baseRenderTarget!.Texture,
            Box2.FromDimensions(args.WorldAABB.BottomLeft, (Vector2)viewportSize / EyeManager.PixelsPerMeter));
        worldHandle.UseShader(null);
    }

    //handles underlays, overlays, appearance flags, images. Adds them to the result list, so they can be sorted and drawn with DrawIcon()
    private void ProcessIconComponents(
        DreamIcon icon,
        Vector2 position,
        EntityUid uid,
        bool isScreen,
        bool isVisChild, // DIRECT vis_contents child
        ref int tieBreaker,
        List<RendererMetaData> result,
        sbyte seeVis,
        RendererMetaData? parentIcon = null,
        bool keepTogether = false,
        Vector3? turfCoords = null,
        ClientAppearanceSystem.Flick? flick = null,
        AttachedOrder? attachedAs = null,
        bool overridesAtom = false // A client image drawn instead of the atom it's on
    ) {
        if (icon.Appearance is null) //in the event that appearance hasn't loaded yet
            return;
        if ((isVisChild || (parentIcon?.IsVisContent ?? false)) && (icon.Appearance.VisFlags & VisFlags.Hide) != 0)
            return;

        result.EnsureCapacity(result.Count + icon.Underlays.Count + icon.Overlays.Count + 1);
        RendererMetaData current = RentRendererMetaData();
        current.MainIcon = icon;
        current.InheritedDir = icon.AnimatedDirection; // Its overlays turn along too
        current.Position = position + (icon.Appearance.TotalPixelOffset / (float)IconSize);
        current.Uid = uid;
        current.RootUid = parentIcon?.RootUid ?? uid;
        current.ClickUid = uid;
        current.IsScreen = isScreen;
        current.TieBreaker = tieBreaker;
        current.RenderSource = icon.Appearance.RenderSource;
        current.RenderTarget = icon.Appearance.RenderTarget;
        current.VisFlags = icon.Appearance.VisFlags;
        current.IsVisContent = parentIcon?.IsVisContent ?? false;
        current.AppearanceFlags = icon.Appearance.AppearanceFlags;
        current.BlendMode = icon.Appearance.BlendMode;
        current.Flick = flick;
        current.InKeepTogetherGroup = keepTogether;
        current.OverridesAtom = overridesAtom;

        Matrix3x2 iconAppearanceTransformMatrix = CreateTransformMatrix(icon.Appearance.Transform);

        if (parentIcon != null) {
            // The icon a KEEP_TOGETHER group is of has its color, alpha, transform and blend mode applied to the whole group once it's drawn.
            // Anything further down inherits them from what it's on, as it would without a group.
            var parentAppliesToGroup = keepTogether && !parentIcon.InKeepTogetherGroup;

            current.AppearanceFlags |= parentIcon.AppearanceFlags & AppearanceFlags.NoClientColor;

            if(isVisChild) {
                current.IsVisContent = true;
                var visFlags = current.VisFlags;
                current.ClickUid = (visFlags & VisFlags.InheritId) != 0 ? parentIcon.ClickUid : current.ClickUid;
                current.MouseOpacity = (visFlags & VisFlags.InheritId) != 0 ? parentIcon.MouseOpacity : icon.Appearance.MouseOpacity;

                if ((visFlags & VisFlags.InheritDir) != 0)
                    current.InheritedDir = parentIcon.InheritedDir ?? parentIcon.MainIcon!.Direction;

                if((visFlags & (VisFlags.InheritIcon | VisFlags.InheritIconState)) != 0) {
                    var usedIcon = (visFlags & VisFlags.InheritIcon) != 0 ? parentIcon.MainIcon! : current.MainIcon;
                    var usedIconState = (visFlags & VisFlags.InheritIconState) != 0 ? parentIcon.MainIcon!.Appearance!.IconState : current.MainIcon.Appearance.IconState;
                    var usedDir = current.InheritedDir ?? current.MainIcon.Appearance.Direction;

                    current.TextureOverride = usedIcon.DMI?.GetState(usedIconState)?.GetFrames(usedDir).ElementAtOrDefault(usedIcon.GetAnimationFrame(usedIconState, usedDir));
                }
            } else {
                current.ClickUid = parentIcon.ClickUid;
                current.MouseOpacity = parentIcon.MouseOpacity;
                if (icon.Direction == parentIcon.MainIcon?.Direction) // Overlays turn along, unless they have their own dir
                    current.InheritedDir = parentIcon.InheritedDir;
            }

            if ((icon.Appearance.AppearanceFlags & AppearanceFlags.ResetColor) != 0 || parentAppliesToGroup) { //RESET_COLOR
                current.ColorToApply = icon.Appearance.Color;
                current.ColorMatrixToApply = icon.Appearance.ColorMatrix;
            } else if (parentIcon.ColorMatrixToApply.Equals(ColorMatrix.Identity) && icon.Appearance.ColorMatrix.Equals(ColorMatrix.Identity)) {
                current.ColorToApply = parentIcon.ColorToApply * icon.Appearance.Color;
                current.ColorMatrixToApply = ColorMatrix.Identity;
            } else {
                // The icon's own color comes first, then the parent's. All of it goes into the matrix, as nothing is cut off
                // at 0 or 255 in between.
                var ownMatrix = ColorMatrix.WithColor(icon.Appearance.ColorMatrix, icon.Appearance.Color);
                ColorMatrix.Multiply(in ownMatrix, in parentIcon.ColorMatrixToApply, out var combinedMatrix);

                current.ColorToApply = Color.White;
                current.ColorMatrixToApply = ColorMatrix.WithColor(combinedMatrix, parentIcon.ColorToApply);
            }

            if ((icon.Appearance.AppearanceFlags & AppearanceFlags.ResetAlpha) != 0 || parentAppliesToGroup) //RESET_ALPHA
                current.AlphaToApply = icon.Appearance.Alpha / 255.0f;
            else
                current.AlphaToApply = parentIcon.AlphaToApply * (icon.Appearance.Alpha / 255.0f);

            if ((icon.Appearance.AppearanceFlags & AppearanceFlags.ResetTransform) != 0 || parentAppliesToGroup) //RESET_TRANSFORM
                current.TransformToApply = iconAppearanceTransformMatrix;
            else
                current.TransformToApply = iconAppearanceTransformMatrix * parentIcon.TransformToApply;

            var effectivePlane = (isVisChild && (current.VisFlags & VisFlags.InheritPlane) != 0) ? parentIcon.Plane : icon.Appearance.Plane;
            var effectiveLayer = (isVisChild && (current.VisFlags & VisFlags.InheritLayer) != 0) ? parentIcon.Layer : icon.Appearance.Layer;

            if ((effectivePlane < -10000)) //FLOAT_PLANE - Note: yes, this really is how it works. Yes it's dumb as shit.
                current.Plane = parentIcon.Plane + (effectivePlane + 32767);
            else
                current.Plane = effectivePlane;

            //FLOAT_LAYER - if this icon's layer is negative, it's a float layer so set it's layer equal to the parent object and sort through the float_layer shit later
            //BYOND also floats a layer of 0 on overlays, underlays and images (but not on vis_contents)
            var isFloatLayer = isVisChild ? effectiveLayer < 0 : effectiveLayer <= 0;
            current.Layer = isFloatLayer ? parentIcon.Layer : effectiveLayer;
            if (View3D.IsActive && overridesAtom)
                (current.Plane, current.Layer) = (parentIcon.Plane, parentIcon.Layer); // So it stands where the atom does

            if (isFloatLayer || (isVisChild && (current.VisFlags & VisFlags.InheritLayer) != 0))
                current.IsScreen = parentIcon.IsScreen; // With BACKGROUND_LAYER, it goes behind the map with its parent
            current.AttachTo(parentIcon, attachedAs ?? (isVisChild ? AttachedOrder.VisContent : AttachedOrder.Overlay),
                isVisChild ? 0 : Math.Min(0, effectiveLayer));

            if (current.BlendMode == BlendMode.Default && !parentAppliesToGroup)
                current.BlendMode = parentIcon.BlendMode;
        } else {
            current.ColorToApply = icon.Appearance.Color;
            current.ColorMatrixToApply = icon.Appearance.ColorMatrix;
            current.AlphaToApply = icon.Appearance.Alpha / 255.0f;
            current.TransformToApply = iconAppearanceTransformMatrix;
            //FLOAT_PLANE with no parent atom is plane 0, so FLOAT_PLANE+p is plane p
            current.Plane = (icon.Appearance.Plane < -10000) ? icon.Appearance.Plane + 32767 : icon.Appearance.Plane;
            current.Layer = Math.Max(0, icon.Appearance.Layer); //float layers are invalid for icons with no parent
            current.MouseOpacity = icon.Appearance.MouseOpacity;
        }

        //special handling for EFFECTS_LAYER and BACKGROUND_LAYER
        //SO IT TURNS OUT EFFECTS_LAYER IS JUST A LIE *scream
        //and BACKGROUND_LAYER is basically the same behaviour as FLOAT_PLANE
        if (current.Layer >= 20000) {
            current.Layer -= 40000;
            current.IsScreen = false; //BACKGROUND_LAYER renders behind everything on that plane
        }

        keepTogether |= ((current.AppearanceFlags & AppearanceFlags.KeepTogether) != 0); //KEEP_TOGETHER

        //client images act as an overlay, or as the whole atom if their override is on
        //notably they cannot be applied to overlays, so don't check for them if this is an under/overlay
        //note also that we use turfCoords and not current.Position because we want world-coordinates, not screen coordinates. This is only used for turfs.
        List<NetEntity>? attachedClientImages = null;
        if (parentIcon == null)
            _imagesSystem.TryGetClientImages(current.Uid, turfCoords, out attachedClientImages);

        // Then the atom's own icon, overlays, underlays and maptext don't show, and it isn't drawn on its render_target.
        // Its vis_contents and other images still do.
        var overridingImage = FindOverridingImage(attachedClientImages);
        RendererMetaData? overriding = null;
        if (overridingImage != null && keepTogether) {
            // There's no group to apply these to any more, and nothing that's on the atom has them by itself
            keepTogether = false;
            current.ColorToApply = Color.White;
            current.ColorMatrixToApply = ColorMatrix.Identity;
            current.AlphaToApply = 1f;
            current.TransformToApply = Matrix3x2.Identity;
            current.BlendMode = BlendMode.Default;
        }

        // If the render-target starts with *, we don't render it to the base render target.
        // If it doesn't we create a placeholder RenderMetaData to position it correctly.
        // Ignore plane masters here, they're handled in DrawPlanes()
        if (!string.IsNullOrEmpty(current.RenderTarget) && current.RenderTarget[0] != '*' && !current.IsPlaneMaster && overridingImage == null) {
            RendererMetaData renderTargetPlaceholder = RentRendererMetaData();

            //transform, color, alpha, filters - they should all already have been applied, so we leave them null in the placeholder
            renderTargetPlaceholder.MainIcon = current.MainIcon;
            renderTargetPlaceholder.Position = current.Position;
            renderTargetPlaceholder.Uid = current.Uid;
            renderTargetPlaceholder.RootUid = current.RootUid;
            renderTargetPlaceholder.ClickUid = current.Uid;
            renderTargetPlaceholder.IsScreen = current.IsScreen;
            renderTargetPlaceholder.TieBreaker = current.TieBreaker;
            renderTargetPlaceholder.Plane = current.Plane;
            renderTargetPlaceholder.Layer = current.Layer;
            renderTargetPlaceholder.RenderSource = current.RenderTarget;
            renderTargetPlaceholder.MouseOpacity = current.MouseOpacity;
            renderTargetPlaceholder.AppearanceFlags = current.AppearanceFlags | AppearanceFlags.NoClientColor;
            renderTargetPlaceholder.AttachTo(current, AttachedOrder.RenderTarget);
            result.Add(renderTargetPlaceholder);
        }

        // vis_contents are split with VIS_UNDERLAY, so we need to do this early
        var visContents = icon.Appearance.VisContents;
        List<EntityUid>? underContents = null;
        List<EntityUid>? overContents = null;
        foreach(var visContent in visContents) {
            EntityUid visContentEntity = _entityManager.GetEntity(visContent);
            if (!_spriteQuery.TryGetComponent(visContentEntity, out var sprite))
                continue;

            var appearance = sprite.Icon.Appearance;
            if(appearance is null || (appearance.VisFlags & VisFlags.Hide) != 0) // don't waste our time
                continue;
            if (!_spriteSystem.IsVisible(sprite, null, seeVis, null))
                continue;

            if((appearance.VisFlags & VisFlags.Underlay) == 0)
                (overContents ??= new(visContents.Length)).Add(visContentEntity);
            else
                (underContents ??= new(visContents.Length)).Add(visContentEntity);
        }

        //underlay vis_contents are rendered first, before the underlays even
        if(underContents is not null) {
            foreach(var visContentEntity in underContents)
                ProcessVisContent(visContentEntity, AttachedOrder.VisUnderlay, ref tieBreaker);
        }

        //underlays - colour, alpha, and transform are inherited, but filters aren't
        //underlays are sorted in reverse order to overlays
        for(int underlayIndex = icon.Underlays.Count-1; underlayIndex >= 0 && overridingImage == null; underlayIndex--) {
            DreamIcon underlay = icon.Underlays[underlayIndex];
            if (underlay.Appearance == null)
                continue;

            tieBreaker++;

            // KEEP_APART flag or on a different plane than the parent atom (implicitly treated as KEEP_APART)
            var keepApart = !IsOnPlaneOf(underlay.Appearance, icon.Appearance) ||
                            (underlay.Appearance.AppearanceFlags & AppearanceFlags.KeepApart) != 0;

            if (!keepTogether || keepApart) { //KEEP_TOGETHER wasn't set on our parent, or KEEP_APART
                ProcessIconComponents(underlay, current.Position, uid, isScreen, false, ref tieBreaker, result, seeVis, current, attachedAs: AttachedOrder.Underlay);
            } else {
                current.KeepTogetherGroup ??= new();
                ProcessIconComponents(underlay, current.Position, uid, isScreen, false, ref tieBreaker, current.KeepTogetherGroup, seeVis, current, keepTogether, attachedAs: AttachedOrder.Underlay);
            }
        }

        tieBreaker++;
        current.TieBreaker = tieBreaker;

        //overlays - colour, alpha, and transform are inherited, but filters aren't
        foreach (DreamIcon overlay in icon.Overlays) {
            if (overridingImage != null)
                break;
            if (overlay.Appearance == null)
                continue;

            tieBreaker++;

            // KEEP_APART flag or on a different plane than the parent atom (implicitly treated as KEEP_APART)
            var keepApart = !IsOnPlaneOf(overlay.Appearance, icon.Appearance) ||
                            (overlay.Appearance.AppearanceFlags & AppearanceFlags.KeepApart) != 0;

            if (!keepTogether || keepApart) { //KEEP_TOGETHER wasn't set on our parent, or KEEP_APART
                ProcessIconComponents(overlay, current.Position, uid, isScreen, false, ref tieBreaker, result, seeVis, current);
            } else {
                current.KeepTogetherGroup ??= new();
                ProcessIconComponents(overlay, current.Position, uid, isScreen, false, ref tieBreaker, current.KeepTogetherGroup, seeVis, current, keepTogether);
            }
        }

        if (attachedClientImages != null) {
            foreach(NetEntity ciNetEntity in attachedClientImages) {
                EntityUid imageEntity = _entityManager.GetEntity(ciNetEntity);
                if (!_spriteQuery.TryGetComponent(imageEntity, out var sprite))
                    continue;
                if(sprite.Icon.Appearance == null)
                    continue;
                if (sprite.Icon.Appearance.Override && sprite.Icon != overridingImage)
                    continue;

                var overridesThis = sprite.Icon == overridingImage;
                ProcessIconComponents(sprite.Icon, current.Position, uid, isScreen, false, ref tieBreaker, result, seeVis, current,
                    flick: _appearanceSystem.GetMovableFlick(imageEntity), overridesAtom: overridesThis);
                if (overridesThis) {
                    overriding = result[^1];
                    result.RemoveAt(result.Count - 1);
                }
            }
        }

        // overlay vis_contents are rendered last
        if(overContents is not null) {
            foreach(var visContentEntity in overContents)
                ProcessVisContent(visContentEntity, AttachedOrder.VisContent, ref tieBreaker);
        }

        // and turfs in vis_contents, which have no entity
        if (icon.Appearance.VisTurfs.Length > 0)
            ProcessVisTurfs(icon.Appearance.VisTurfs, current, isScreen, ref tieBreaker, result, seeVis);

        //maptext is basically just an image of rendered text added as an overlay
        if(icon.Appearance.Maptext != null && overriding == null){ //if has maptext
            RendererMetaData maptext = RentRendererMetaData();
            maptext.MainIcon = icon;
            maptext.Position = current.Position;
            maptext.Uid = current.Uid;
            maptext.RootUid = current.RootUid;
            maptext.AttachTo(current, AttachedOrder.Maptext);
            maptext.ClickUid = current.ClickUid;
            maptext.IsScreen = current.IsScreen;
            tieBreaker++;
            maptext.TieBreaker = tieBreaker;
            maptext.Plane = current.Plane;
            maptext.Layer = current.Layer;
            maptext.RenderSource = null;
            maptext.RenderTarget = null;
            // Clicks go through text, unless all of the box it's in catches them (mouse_opacity = 2)
            maptext.MouseOpacity = current.MouseOpacity == MouseOpacity.Opaque ? MouseOpacity.Opaque : MouseOpacity.Transparent;
            maptext.TransformToApply = current.TransformToApply;
            maptext.ColorToApply = current.ColorToApply;
            maptext.ColorMatrixToApply = current.ColorMatrixToApply;
            maptext.AlphaToApply = current.AlphaToApply;
            maptext.BlendMode = current.BlendMode;

            maptext.AppearanceFlags = current.AppearanceFlags;
            maptext.AppearanceFlags &= ~AppearanceFlags.PlaneMaster; //doesn't make sense for maptext

            maptext.Maptext = icon.Appearance.Maptext;
            maptext.MaptextSize = icon.Appearance.MaptextSize;
            maptext.Position += icon.Appearance.MaptextOffset/(float)IconSize;
            result.Add(maptext);
        }

        //query entity for particles component - overlays and images don't have the particles of what they're on or were made from
        if((parentIcon is null || isVisChild) && _particlesManager.TryGetParticleSystem(uid, out var particlesSystem)){
            (overriding ?? current).Particles = particlesSystem; // They're drawn with the image, as in BYOND
        }

        if (overriding != null) {
            result.Add(overriding); // Last, as the atom's own sprite is
            return;
        }

        //flatten KeepTogetherGroup. Done here so we get implicit recursive iteration down the tree.
        if (current.KeepTogetherGroup?.Count > 0) {
            List<RendererMetaData> flatKeepTogetherGroup = new List<RendererMetaData>(current.KeepTogetherGroup.Count);

            foreach (RendererMetaData ktItem in current.KeepTogetherGroup) {
                if (ktItem.KeepTogetherGroup != null)
                    flatKeepTogetherGroup.AddRange(ktItem.KeepTogetherGroup);

                flatKeepTogetherGroup.Add(ktItem);
                ktItem.KeepTogetherGroup = null; //might need to be Clear()
            }

            current.KeepTogetherGroup = flatKeepTogetherGroup;
        }

        result.Add(current);
        return;

        void ProcessVisContent(EntityUid visContentEntity, AttachedOrder order, ref int visTieBreaker) {
            var visIcon = _spriteQuery.GetComponent(visContentEntity).Icon;
            var appearance = visIcon.Appearance!;

            // As with overlays, but they can also be on our plane by VIS_INHERIT_PLANE
            var inGroup = keepTogether && (appearance.AppearanceFlags & AppearanceFlags.KeepApart) == 0 &&
                          ((appearance.VisFlags & VisFlags.InheritPlane) != 0 || IsOnPlaneOf(appearance, icon.Appearance));
            var into = inGroup ? current.KeepTogetherGroup ??= new() : result;

            ProcessIconComponents(visIcon, current.Position, visContentEntity, isScreen, true, ref visTieBreaker, into, seeVis, current, inGroup, attachedAs: order);
        }
    }

    /// <summary>
    /// Finds the image that takes the place of the atom it's on (image.override). If there are more, only the last is drawn.
    /// </summary>
    private DreamIcon? FindOverridingImage(List<NetEntity>? images) {
        if (images == null)
            return null;

        for (var i = images.Count - 1; i >= 0; i--) {
            if (_spriteQuery.TryGetComponent(_entityManager.GetEntity(images[i]), out var sprite) && sprite.Icon.Appearance is { Override: true })
                return sprite.Icon;
        }

        return null;
    }

    /// <summary>
    /// Whether an overlay or underlay is on the plane of what it's on. FLOAT_PLANE is, whatever that plane is.
    /// </summary>
    private static bool IsOnPlaneOf(ImmutableAppearance overlay, ImmutableAppearance parent) {
        return overlay.Plane == parent.Plane || overlay.Plane == -32767;
    }

    /// <param name="iconMetaData">The sprite to draw</param>
    /// <param name="isRendered">What's drawn is on a render target, see <see cref="RendererMetaData.DrawnIsRendered"/></param>
    /// <param name="ignoreColor">Leave out the sprite's color matrix</param>
    /// <param name="useOverlayMode">Leave out the sprite's blend_mode</param>
    /// <param name="isGroup">What's drawn is made of several things, like a KEEP_TOGETHER group</param>
    public ShaderInstance GetBlendAndColorShader(RendererMetaData iconMetaData, bool isRendered, bool ignoreColor = false, bool useOverlayMode = false, bool isGroup = false) {
        BlendMode blendMode = useOverlayMode ? BlendMode.Overlay : iconMetaData.BlendMode;
        if (blendMode == BlendMode.InsertOverlay && _groupBehind == null)
            blendMode = BlendMode.Overlay;

        ColorMatrix colorMatrix;
        if (ignoreColor)
            colorMatrix = ColorMatrix.Identity;
        else
            colorMatrix = iconMetaData.ColorMatrixToApply;

        var blendAndColor = (isRendered ? _renderedBlendModeInstances : _blendModeInstances)[blendMode];
        if (blendMode == BlendMode.Multiply && isRendered && !isGroup && !iconMetaData.OverrideIsRendered &&
            iconMetaData.MainIcon?.Appearance?.Filters.Length == 0)
            blendAndColor = _multiplyMatrixInstance;
        if (colorMatrix.Equals(ColorMatrix.Identity) && blendMode != BlendMode.InsertOverlay) // We can get away with no duplication
            return blendAndColor;

        // RT's batching is a little broken and so we must duplicate the shader if we modify its parameters
        blendAndColor = blendAndColor.Duplicate();
        blendAndColor.SetParameter("colorMatrix", colorMatrix.GetMatrix4());
        blendAndColor.SetParameter("offsetVector", colorMatrix.GetOffsetVector());
        if (blendMode == BlendMode.InsertOverlay)
            blendAndColor.SetParameter("behind", _groupBehind!);
        return blendAndColor;
    }

    private static Vector2i MaptextBoxSize(RendererMetaData maptext) {
        var size = maptext.MaptextSize ?? Vector2i.Zero;
        if (size.X == 0)
            size.X = 32;
        if (size.Y == 0)
            size.Y = 32;

        return size;
    }

    /// <param name="handle">Draws onto the current render target</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    /// <param name="iconMetaData">The sprite to draw</param>
    /// <param name="positionOffset">Added to the sprite's position, in tiles</param>
    /// <param name="project3D">Drawn onto a plane, so through the 3D view's camera if it's on</param>
    public void DrawIcon(DrawingHandleWorld handle, Vector2i renderTargetSize, RendererMetaData iconMetaData, Vector2 positionOffset, bool project3D = false) {
        if (iconMetaData.BlacknessSize is { } blacknessSize) {
            DrawBlackness(handle, renderTargetSize, iconMetaData, blacknessSize, positionOffset, project3D);
            return;
        }

        DreamIcon? icon = iconMetaData.MainIcon;
        if (icon == null)
            return;
        if (IsDrawingCoverage && !CoversPlane(iconMetaData.BlendMode))
            return;

        //KEEP_TOGETHER groups. An icon's filters are for it and its particles together, so then those are one too.
        if (iconMetaData.KeepTogetherGroup?.Count > 0 || (iconMetaData.Particles != null && !iconMetaData.WithoutFilters &&
            ((iconMetaData.AppearanceFlags & AppearanceFlags.KeepTogether) != 0 || icon.Appearance?.Filters.Length > 0))) {
            View3D.Flush(); // The group is drawn onto a render target of its own first

            iconMetaData.KeepTogetherGroup ??= new();
            var isOnlyIcon = iconMetaData.KeepTogetherGroup.Count == 0;
            var hasUnclickable = iconMetaData.Particles != null ||
                                 iconMetaData.KeepTogetherGroup.Exists(sprite => sprite.Particles != null || !string.IsNullOrWhiteSpace(sprite.Maptext));
            var margin = GetKeepTogetherMargin(iconMetaData);
            iconMetaData.SetRenderedTexture(ProcessKeepTogether(handle, iconMetaData, margin, out var layers), layers);
            iconMetaData.RenderPosOffset -= (Vector2)margin / IconSize; //correct for KT group texture offset
            iconMetaData.Particles = null; // They're in the group's texture

            // Particles and text can't be clicked, which filters would make them. So then it's what was there before the filters:
            // the icon, or the group as its layers have it.
            if (hasUnclickable) {
                iconMetaData.WithoutUnclickable = isOnlyIcon
                    ? iconMetaData.Clickable with { Offset = margin }
                    : new(iconMetaData.TextureOverride, layers, Vector2.Zero, null);
            }
        }

        //Maptext
        if (!string.IsNullOrWhiteSpace(iconMetaData.Maptext)) {
            iconMetaData.SetRenderedTexture(_mapTextTextures.GetTexture(handle, iconMetaData.Maptext, MaptextBoxSize(iconMetaData),
                _interfaceManager.DefaultMap?.MapTextDefaults ?? default, out var layers), layers);

            if (iconMetaData.DrawnOnScreen) {
                // Clicks still look for it here
                iconMetaData.DrawnTexture = iconMetaData.TextureOverride;
                iconMetaData.DrawnLayers = layers;
                return;
            }
        }

        var frame = iconMetaData.GetTexture(this, handle);
        var pixelPosition = (iconMetaData.Position + (positionOffset + iconMetaData.RenderPosOffset)) * IconSize;

        Color colorToApply = iconMetaData.ColorToApply;
        colorToApply.A *= iconMetaData.AlphaToApply;

        if (iconMetaData.WithoutUnclickable is { } clickable)
            iconMetaData.Clickable = clickable;

        // Without a frame there's nothing of the icon to draw
        if (frame != null)
            DrawIconFrame(handle, renderTargetSize, iconMetaData, frame, pixelPosition + icon.TextureRenderOffset, colorToApply, project3D);
        if (iconMetaData.Particles != null)
            DrawParticles(handle, renderTargetSize, iconMetaData, iconMetaData.Particles, pixelPosition, colorToApply, project3D);
    }

    private void DrawIconFrame(DrawingHandleWorld handle, Vector2i renderTargetSize, RendererMetaData iconMetaData, Texture frame,
        Vector2 pixelPosition, Color colorToApply, bool project3D) {
        pixelPosition = ToWholePixel(pixelPosition, renderTargetSize);

        var shader = AddPlaneColor(GetSpriteShader(iconMetaData, iconMetaData.DrawnIsRendered), iconMetaData);
        var drawMatrix = CalculateDrawingMatrix(iconMetaData.TransformToApply, pixelPosition, frame.Size, renderTargetSize);
        if (_drawnLayers != null && iconMetaData.DrawnTexture is { } clickable) {
            AddDrawnLayer(iconMetaData, clickable, clickable == frame ? drawMatrix : CalculateDrawingMatrix(iconMetaData.TransformToApply,
                pixelPosition - iconMetaData.MainIcon!.TextureRenderOffset + iconMetaData.DrawnOffset, clickable.Size, renderTargetSize), colorToApply.A);
        }
        if (GetClientColorMatrix(iconMetaData) is { } clientColor)
            shader = clientColor.GetShader(shader, iconMetaData, ref colorToApply);

        DrawSpriteQuad(handle, frame, frame.Size, drawMatrix, colorToApply, iconMetaData, renderTargetSize, shader, project3D);
    }

    /// <summary>
    /// Draws a sprite's particles over its icon, with the sprite's color, alpha, transform and blend_mode. They can't be
    /// clicked, so <see cref="_drawnLayers"/> doesn't get them.
    /// </summary>
    private void DrawParticles(DrawingHandleWorld handle, Vector2i renderTargetSize, RendererMetaData sprite, ParticleSystem particles,
        Vector2 pixelPosition, Color color, bool project3D) {
        if (!particles.Update(_gameTiming.RealTime, out var cutOff))
            return;

        View3D.Flush();

        var size = particles.RenderSize;
        var iconSize = sprite.MainIcon?.DMI?.IconSize ?? new Vector2i(IconSize, IconSize);
        var matrix = CalculateDrawingMatrix(sprite.TransformToApply, pixelPosition + (Vector2)(iconSize - size) / 2, size, renderTargetSize);
        if (project3D && View3D.IsActive)
            matrix = View3D.MoveCard(matrix, sprite, renderTargetSize);
        if (_drawScale != 1)
            matrix *= Matrix3x2.CreateScale(_drawScale);

        // BYOND draws them onto an image first and then that on the map. That only makes a difference if they're cut off at its
        // edges, or if where one is over another would show. And a client.color is applied after the particles' own colors.
        const int maxImageSize = 4096;
        var clientColor = GetClientColorMatrix(sprite);
        var isPlain = (!cutOff && color.A >= 1 && clientColor == null && sprite.PlaneColor == null && sprite.BlendMode is BlendMode.Default or BlendMode.Overlay &&
                       sprite.ColorMatrixToApply.Equals(ColorMatrix.Identity)) ||
                      size.X > maxImageSize || size.Y > maxImageSize; // Not every graphics card has room for that
        if (isPlain) {
            handle.UseShader(AddPlaneColor(GetSpriteShader(sprite, isRendered: false), sprite));
            particles.Draw(handle, matrix, color);
            return;
        }

        var image = _renderTargetPool.Rent(size);
        handle.RenderInRenderTarget(image, () => {
            handle.UseShader(IconInstance);
            particles.Draw(handle, CreateRenderTargetFlipMatrix(size, Vector2.Zero), Color.White);
        }, new Color());
        _renderTargetPool.ReturnAtEndOfFrame(image);

        var shader = IsDrawingCoverage ? GetSpriteShader(sprite, isRendered: true) : GetBlendAndColorShader(sprite, isRendered: true, isGroup: true);
        shader = AddPlaneColor(shader, sprite);
        handle.UseShader(clientColor?.GetShader(shader, sprite.ColorMatrixToApply, ref color, sprite.PlaneAlpha) ?? shader);
        handle.SetTransform(matrix);
        handle.DrawTextureRect(image.Texture, Box2.FromDimensions(Vector2.Zero, size), color);
    }

    /// <summary>
    /// Recreate all our render targets if our viewport size has changed.
    /// </summary>
    /// <param name="size">The view's size, in icon pixels. The mouse map's size.</param>
    /// <param name="targetSize">The base and plane render targets' size, see <see cref="ViewScale"/></param>
    private void RefreshRenderTargets(Vector2i size, Vector2i targetSize) {
        if (_mouseMapRenderTarget != null && (_mouseMapRenderTarget.Size != size || !MouseMapRenderEnabled)) {
            _mouseMapRenderTarget.Dispose();
            _mouseMapRenderTarget = null;
        }

        if (_baseRenderTarget == null || _baseRenderTarget.Size != targetSize) {
            _baseRenderTarget?.Dispose();
            _baseRenderTarget = _clyde.CreateRenderTarget(targetSize, new(RenderTargetPool.ColorFormat), name: "Base Render Target");

            foreach (var (planeId, plane) in Planes) {
                plane.SetMainRenderTarget(_clyde.CreateRenderTarget(targetSize, new(RenderTargetPool.ColorFormat), name: $"Plane {planeId}"));
            }
        }
    }

    private void ClearPlanes() {
        foreach (var pair in Planes) {
            var plane = pair.Value;

            // We can remove the plane if there was nothing on it last frame
            if (plane.Sprites.Count == 0 && plane.Master == null) {
                plane.Dispose();
                Planes.Remove(pair.Key);
                continue;
            }

            plane.Clear();
        }
    }

    private DreamPlane GetPlane(int planeIndex, Vector2i viewportSize) {
        if (Planes.TryGetValue(planeIndex, out var plane))
            return plane;

        var renderTarget = _clyde.CreateRenderTarget(viewportSize, new(RenderTargetPool.ColorFormat), name: $"Plane {planeIndex}");

        plane = new(renderTarget);
        Planes.Add(planeIndex, plane);
        _sawmill.Verbose($"Created plane {planeIndex}");
        return plane;
    }

    /// <summary>
    /// Puts each sprite on its plane, or draws it onto its render_target. The planes' render targets are
    /// <paramref name="viewportSize"/>, see <see cref="ViewScale"/>.
    /// </summary>
    private void ProcessSprites(DrawingHandleWorld handle, Vector2i viewportSize, Box2 worldAABB) {
        using var _ = _prof.Group("process sprites / draw render targets");

        LinkPassMouse(Sprites, _renderSourceSprites);

        if (View3D.IsActive)
            View3D.World.Prepare(viewportSize);

        //all sprites with render targets get handled first - these are ordered by sprites.Sort(), so we can just iterate normally
        foreach (var sprite in Sprites) {
            // What stands up in the 3D view goes on a plane of its own, so it can cover what's behind it on other planes
            if (string.IsNullOrEmpty(sprite.RenderTarget) && !sprite.IsPlaneMaster && View3D.IsActive && View3D.World.TryAdd(sprite))
                continue;

            var plane = GetPlane(sprite.Plane, viewportSize);

            if (!string.IsNullOrEmpty(sprite.RenderTarget)) {
                //if this sprite has a render target, draw it to a slate instead. If it needs to be drawn on the map, a second sprite instance will already have been created for that purpose
                if (!RenderSourceLookup.TryGetValue(sprite.RenderTarget, out var tmpRenderTarget)) {
                    var size = sprite.IsPlaneMaster ? viewportSize : sprite.MainIcon?.DMI?.IconSize ?? viewportSize;
                    tmpRenderTarget = _renderTargetPool.Rent(size);
                    RenderSourceLookup.Add(sprite.RenderTarget, tmpRenderTarget);
                    var unknown = RentLayers();
                    unknown.SetUnknown();
                    RenderSourceLayers.Add(sprite.RenderTarget, unknown);
                    _renderTargetPool.ReturnAtEndOfFrame(tmpRenderTarget);
                }

                if (sprite.IsPlaneMaster) { //if this is also a plane master
                    sprite.Position = Vector2.Zero; //plane masters should not have a position offset
                    plane.Master = sprite;
                    plane.SetTemporaryRenderTarget(tmpRenderTarget);
                } else { //if not a plane master, draw the sprite to the render target
                    //note we don't draw this to the mouse-map because that's handled when the RenderTarget is used as a source later
                    var layers = RentLayers();

                    RenderSourceLayers[sprite.RenderTarget] = layers;
                    _drawnLayers = layers;
                    DrawOnRenderTarget(handle, tmpRenderTarget, sprite);
                    _drawnLayers = null;
                }
            } else { //We are no longer dealing with RenderTargets, just regular old planes, so we collect the draw actions for batching
                //if this is a plane master then we don't render it, we just set it as the plane's master
                if (sprite.IsPlaneMaster) {
                    sprite.Position = Vector2.Zero; //plane masters should not have a position offset
                    plane.Master = sprite;

                    continue;
                }

                //add this sprite for rendering
                plane.Sprites.Add(sprite);
            }
        }

        if (View3D.IsActive)
            View3D.World.Finish();
    }

    /// <summary>
    /// Gives each sprite with PASS_MOUSE the one drawn on its render_source, which gets its clicks. Not if that's a plane
    /// master: many sprites are on its plane, and get their own clicks.
    /// </summary>
    /// <param name="sprites">Sorted, so that those with a render_target are first</param>
    /// <param name="renderSources">Scratch space</param>
    public static void LinkPassMouse(List<RendererMetaData> sprites, Dictionary<string, RendererMetaData> renderSources) {
        renderSources.Clear();

        foreach (var sprite in sprites) {
            if (sprite.ShouldPassMouse)
                sprite.PassMouseTo = renderSources.GetValueOrDefault(sprite.RenderSource!);
            if (!string.IsNullOrEmpty(sprite.RenderTarget) && !sprite.IsPlaneMaster)
                renderSources[sprite.RenderTarget] = sprite;
        }
    }

    /// <summary>
    /// Used by <see cref="ProcessSprites"/> to render an icon onto its render_target.
    /// In a separate method to prevent unused closure allocations.
    /// </summary>
    private void DrawOnRenderTarget(DrawingHandleWorld handle, IRenderTarget renderTarget, RendererMetaData sprite) {
        handle.RenderInRenderTarget(renderTarget, () => {
            //draw the sprite centered on the RenderTarget
            DrawIcon(handle, renderTarget.Size, sprite, -sprite.Position);
        }, new Color());
    }

    /// <param name="target">The base render target, or another of its size</param>
    /// <param name="skipShadowMasked">Leave out the map sprites line-of-sight shadows can hide (opendream.pixel_shadows)</param>
    private void DrawPlanes(DrawingHandleWorld handle, Box2 worldAABB, IRenderTexture target, bool skipShadowMasked = false) {
        using (var _ = _prof.Group("draw planes map")) {
            var hasWeather = HasWeather && !skipShadowMasked; // Shadows hide it, like the ground it falls on
            var aboveWeather = hasWeather ? FindPlaneAboveWeather() : null;

            handle.RenderInRenderTarget(target, () => {
                foreach (var plane in PlanesInOrder()) {
                    if (hasWeather && plane == aboveWeather)
                        DrawWeather(handle, worldAABB, target.Size);

                    if (plane != View3D.World.Plane && plane.BlendsWithScene) {
                        plane.DrawOntoScene(this, handle, worldAABB, target, skipShadowMasked);
                        continue;
                    }

                    if (plane == View3D.World.Plane)
                        PrepareWater(handle, worldAABB, target);
                    plane.Draw(this, handle, worldAABB, skipShadowMasked);

                    if (plane.Master != null) {
                        // Don't draw this to the base render target if it has a RenderTarget starting with '*'
                        if (plane.Master.RenderTarget?.StartsWith('*') is true)
                            continue;

                        plane.Master.SetRenderedTexture(plane.SpritesTexture); // Drawing it applies its colors and filters
                        DrawIcon(handle, target.Size, plane.Master, Vector2.Zero);
                    } else {
                        DrawPlaneTexture(handle, plane.RenderTarget.Texture, target.Size);
                    }
                }

                if (hasWeather && aboveWeather == null)
                    DrawWeather(handle, worldAABB, target.Size);
            }, Color.Black);
        }
    }

    /// <summary>
    /// Draws a plane without a plane master onto the current render target, once its sprites are on its own
    /// </summary>
    public void DrawPlaneTexture(DrawingHandleWorld handle, Texture texture, Vector2i targetSize) {
        handle.UseShader(_renderedBlendModeInstances[BlendMode.Overlay]);
        handle.SetTransform(CreateRenderTargetFlipMatrix(targetSize, Vector2.Zero));
        handle.DrawTextureRect(texture, Box2.FromTwoPoints(Vector2.Zero, targetSize));
    }

    /// <summary>
    /// Draws what can be clicked, to be shown instead of the map (togglemouseoverlay)
    /// </summary>
    private void DrawMouseMap(DrawingHandleWorld handle, Vector2i size, Box2 worldAABB) {
        using (_prof.Group("draw planes mouse map")) {
            _mouseMapRenderTarget ??= _clyde.CreateRenderTarget(size, new(RenderTargetColorFormat.Rgba8Srgb), name: "MouseMap");
            _clickMap.Clear();
            FindsHiddenFromMouse = false;
            handle.RenderInRenderTarget(_mouseMapRenderTarget, () => DrawClickable(handle, size, worldAABB), new Color());
        }
    }

    /// <summary>
    /// Collects the sprites of what's in view. Map atoms are drawn from <paramref name="lookupAABB"/>: the view, or
    /// further in 3D.
    /// </summary>
    private void CollectVisibleSprites(ViewAlgorithm.Tile?[,] tiles, EntityUid gridUid, MapGridComponent grid, TileRef eyeTile, EntityUid? mob, sbyte seeVis, SightFlags sight, Box2 worldAABB, Box2 lookupAABB) {
        Sprites.Clear();
        if (View3D.IsActive)
            View3D.BeginCollecting((gridUid, grid), tiles, FindLightingPlane(mob));

        // This exists purely because the tiebreaker var needs to exist somewhere
        // It's set to 0 again before every unique call to ProcessIconComponents
        int tValue;

        // A blind eye sees nothing on the map, only screen objects
        var blind = (sight & SightFlags.Blind) != 0;

        // Visible turf sprites
        var seeTurfs = (sight & SightFlags.SeeTurfs) != 0;
        foreach (var tile in tiles) {
            if (tile == null || blind)
                continue;
            if (!seeTurfs && !IsTileDrawn(tile))
                continue;

            Vector2i tilePos = eyeTile.GridIndices + (tile.DeltaX, tile.DeltaY);
            TileRef tileRef = _mapSystem.GetTileRef(gridUid, grid, tilePos);
            MapCoordinates worldPos = _mapSystem.GridTileToWorld(gridUid, grid, tilePos);
            var flick = _appearanceSystem.GetTurfFlick(tilePos.X, tilePos.Y, (int) worldPos.MapId);

            tValue = 0;
            //pass the turf coords for client.images lookup
            Vector3 turfCoords = new Vector3(tileRef.X, tileRef.Y, (int) worldPos.MapId);
            var firstSprite = Sprites.Count;
            var turfIcon = _appearanceSystem.GetTurfIcon((uint)tileRef.Tile.TypeId, tilePos.X, tilePos.Y, (int) worldPos.MapId);
            ProcessIconComponents(turfIcon, worldPos.Position - Vector2.One, EntityUid.Invalid, false, false, ref tValue, Sprites, seeVis, turfCoords: turfCoords, flick: flick);
            if (!seeTurfs)
                MarkShadowMasked(firstSprite);

            if (View3D.IsActive)
                View3D.Classify(firstSprite, worldPos.Position - Vector2.One, tilePos, isTurf: true, opaque: turfIcon.Appearance?.Opacity ?? false);
        }

        // Visible entities
        using (var _ = _prof.Group("process entities")) {
            foreach (EntityUid entity in EntitiesInView) {
                if (blind)
                    break;

                // TODO use a sprite tree.
                if (!_spriteQuery.TryGetComponent(entity, out var sprite))
                    continue;

                var transform = _xformQuery.GetComponent(entity);
                if (!_spriteSystem.IsVisible(sprite, transform, seeVis, View3D.IsActive ? lookupAABB : worldAABB))
                    continue;

                var worldPos = _transformSystem.GetWorldPosition(transform);
                var entityTile = _mapSystem.WorldToTile(gridUid, grid, worldPos);

                // Things on tiles the eye can't see (out of sight or unlit) are hidden,
                // unless the eye's sight flags let it see that kind of thing anywhere
                var seenEverywhere = SightSeesEverywhere(entity, mob, sight);
                var tileDrawn = IsTileDrawn(entityTile - eyeTile.GridIndices);
                if (!tileDrawn && !seenEverywhere)
                    continue;

                var flick = _appearanceSystem.GetMovableFlick(entity);

                tValue = 0;
                var firstSprite = Sprites.Count;
                ProcessIconComponents(sprite.Icon, worldPos - new Vector2(0.5f), entity, false, false, ref tValue, Sprites, seeVis, flick: flick);
                if (!seenEverywhere)
                    MarkShadowMasked(firstSprite);

                ShowLightmap(firstSprite, entityTile);
                if (View3D.IsActive)
                    View3D.Classify(firstSprite, worldPos - new Vector2(0.5f), entityTile, isTurf: false,
                        opaque: sprite.Icon.Appearance?.Opacity ?? false, outOfSight: !tileDrawn);
            }
        }

        // Screen objects
        if (ScreenOverlayEnabled) {
            using var _ = _prof.Group("screen objects");

            foreach (EntityUid uid in _screenOverlaySystem.ScreenObjects) {
                if (!_entityManager.TryGetComponent(uid, out DMISpriteComponent? sprite) || sprite.ScreenLocation == null)
                    continue;
                if (!_spriteSystem.IsVisible(sprite, null, seeVis, null))
                    continue;
                if (sprite.ScreenLocation.MapControl != null) // Don't render screen objects meant for other map controls
                    continue;

                var flick = _appearanceSystem.GetMovableFlick(uid);
                Vector2i dmiIconSize = sprite.Icon.DMI?.IconSize ?? new(IconSize, IconSize);
                Vector2 position = sprite.ScreenLocation.GetViewPosition(worldAABB.BottomLeft, _interfaceManager.View, IconSize, dmiIconSize);
                Vector2 iconSize = sprite.Icon.DMI == null ? Vector2.Zero : sprite.Icon.DMI.IconSize / (float)IconSize;
                Vector2i repeat = sprite.ScreenLocation.GetRepeat(_interfaceManager.View);
                for (int x = 0; x < repeat.X; x++) {
                    for (int y = 0; y < repeat.Y; y++) {
                        tValue = 0;
                        ProcessIconComponents(sprite.Icon, position + iconSize * new Vector2(x, y), uid, true, false, ref tValue, Sprites, seeVis, flick: flick);
                    }
                }
            }
        }

        if (View3D.IsActive)
            View3D.Arrange(EyeTileCorner(_lastView!), seesAll: seeTurfs || blind);

        CollectBlackness(tiles, sight);

        using (_prof.Group("sort sprites")) {
            Sprites.Sort();
        }
    }

    /// <summary>
    /// Whether our mob's sight flags show this entity wherever it is: SEE_MOBS for mobs, SEE_OBJS for everything else,
    /// and SEE_SELF for the mob itself
    /// </summary>
    private bool SightSeesEverywhere(EntityUid entity, EntityUid? mob, SightFlags sight) {
        const SightFlags typeFlags = SightFlags.SeeMobs | SightFlags.SeeObjs | SightFlags.SeeSelf;
        if ((sight & typeFlags) == 0)
            return false;

        if (entity == mob && (sight & SightFlags.SeeSelf) != 0)
            return true;

        return _mobSightQuery.HasComponent(entity)
            ? (sight & SightFlags.SeeMobs) != 0
            : (sight & SightFlags.SeeObjs) != 0;
    }

    private RendererMetaData RentRendererMetaData() {
        RendererMetaData result;
        if (_rendererMetaDataRental.Count == 0)
            result = new RendererMetaData();
        else {
            result = _rendererMetaDataRental.Pop();
            result.Reset();
        }

        _rendererMetaDataToReturn.Push(result);
        return result;
    }

    /// <summary>
    /// An icon's size in a keep-together group, in pixels
    /// </summary>
    private Vector2i GetKeepTogetherSize(RendererMetaData iconMetaData) {
        return iconMetaData.MainIcon?.DMI?.IconSize ?? new Vector2i(IconSize, IconSize);
    }

    /// <summary>
    /// How many pixels an icon's keep-together group needs on each side of the icon, left and right as well as top and
    /// bottom being the same. In whole tiles, so that there aren't too many sizes of render targets.
    /// </summary>
    private Vector2i GetKeepTogetherMargin(RendererMetaData iconMetaData) {
        const int maxMargin = 128;

        var size = GetKeepTogetherSize(iconMetaData);
        var needed = Vector2.Zero;
        if (iconMetaData.Particles != null)
            needed = (Vector2)(iconMetaData.Particles.RenderSize - size) / 2;

        foreach (var ktItem in iconMetaData.KeepTogetherGroup!) {
            // TODO: Calculate how much room these take up
            if (ktItem.MainIcon?.Appearance?.Filters.Length > 0 || ktItem.Maptext != null ||
                !string.IsNullOrEmpty(ktItem.RenderSource))
                return new(maxMargin, maxMargin);

            // Transforms are around the icon's middle
            var transform = ktItem.TransformToApply;
            var half = (Vector2)GetKeepTogetherSize(ktItem) / 2;
            var middle = (ktItem.Position - iconMetaData.Position) * IconSize + half;
            if (ktItem.Particles != null)
                half = Vector2.Max(half, (Vector2)ktItem.Particles.RenderSize / 2);

            var scale = new Vector2(new Vector2(transform.M11, transform.M21).Length(), new Vector2(transform.M12, transform.M22).Length());
            if (transform.M12 != 0 || transform.M21 != 0) // Any way round
                half = new Vector2(half.Length());
            half = half * scale + Vector2.Abs(transform.Translation);

            needed = Vector2.Max(needed, Vector2.Max(half - middle, middle + half - size));
        }

        // Less a bit, as the positions are divided by the icon size
        needed = Vector2.Max(needed, Vector2.Zero);
        return new(
            Math.Min((int)MathF.Ceiling((needed.X - 0.01f) / IconSize) * IconSize, maxMargin),
            Math.Min((int)MathF.Ceiling((needed.Y - 0.01f) / IconSize) * IconSize, maxMargin)
        );
    }

    /// <summary>
    /// Works out what a keep-together group looks like, for <see cref="_keepTogetherCache"/> to find it by
    /// </summary>
    /// <param name="handle">Draws onto the current render target</param>
    /// <param name="iconMetaData">The icon whose group this is</param>
    /// <param name="sprites">Everything in the group, in the order it's drawn in</param>
    /// <param name="size">The size of the group's texture</param>
    /// <param name="margin">The room left around the icon</param>
    /// <returns>False if it's made of more than frames of icons, so it has to be drawn again every frame</returns>
    private bool TryGetKeepTogetherContents(DrawingHandleWorld handle, RendererMetaData iconMetaData, List<RendererMetaData> sprites, Vector2i size, Vector2i margin) {
        const int positionScale = 256; // Coarse enough that how far an atom is from the map's corner makes no difference

        if (IsDrawingCoverage)
            return false;

        var contents = _keepTogetherCache.Contents;
        contents.Start(size);
        foreach (var sprite in sprites) {
            if (sprite.MainIcon == null || sprite.Maptext != null || sprite.Particles != null || sprite.TextureOverride != null ||
                sprite.HasRenderSource || sprite.KeepTogetherGroup?.Count > 0 || sprite.MainIcon.NeedsFullRender(sprite))
                return false;

            var frame = sprite.GetTexture(this, handle);
            if (frame == null) // Nothing to draw
                continue;
            if (frame is not AtlasTexture)
                return false;

            var position = (sprite.Position - iconMetaData.Position + sprite.RenderPosOffset) * IconSize + margin;
            var color = sprite.ColorToApply;
            color.A *= sprite.AlphaToApply;
            contents.Add(new(frame, (Vector2i)Vector2.Round(position * positionScale), sprite.TransformToApply, color, sprite.BlendMode));
        }

        return true;
    }

    /// <summary>
    /// Collect all of an icon's keep-together group and render them into one texture.
    /// </summary>
    /// <param name="handle">Draws onto the current render target</param>
    /// <param name="iconMetaData">The icon whose group this is</param>
    /// <param name="margin">The room to leave around the icon, see <see cref="GetKeepTogetherMargin"/></param>
    /// <param name="layers">What the texture is made of</param>
    private Texture ProcessKeepTogether(DrawingHandleWorld handle, RendererMetaData iconMetaData, Vector2i margin, out TextureLayers layers) {
        var size = GetKeepTogetherSize(iconMetaData) + margin * 2;

        //store the parent's transform, color, blend, and alpha - then clear them for drawing to the render target
        Matrix3x2 ktParentTransform = iconMetaData.TransformToApply;
        Color ktParentColor = iconMetaData.ColorToApply;
        float ktParentAlpha = iconMetaData.AlphaToApply;
        var ktParentColorMatrix = iconMetaData.ColorMatrixToApply;
        BlendMode ktParentBlendMode = iconMetaData.BlendMode;
        var ktParentKind = iconMetaData.View3D.Kind;

        // The group is drawn at one pixel per icon pixel, whatever it's drawn onto afterwards
        var drawScale = _drawScale;
        _drawScale = 1;

        iconMetaData.TransformToApply = Matrix3x2.Identity;
        iconMetaData.ColorToApply = Color.White;
        iconMetaData.AlphaToApply = 1f;
        iconMetaData.ColorMatrixToApply = ColorMatrix.Identity;
        iconMetaData.WithoutFilters = true;
        iconMetaData.BlendMode = BlendMode.Default;
        iconMetaData.View3D.Kind = View3DKind.None; // The group's in the 3D view as a whole. In the group, it's sorted as in 2D.

        List<RendererMetaData> ktItems = new List<RendererMetaData>(iconMetaData.KeepTogetherGroup!.Count + 1) {
            iconMetaData
        };
        ktItems.AddRange(iconMetaData.KeepTogetherGroup);
        iconMetaData.KeepTogetherGroup.Clear();

        ktItems.Sort();

        Texture ktTexture;
        var canCache = TryGetKeepTogetherContents(handle, iconMetaData, ktItems, size, margin);
        if (canCache && _keepTogetherCache.Find() is { } cached) {
            ktTexture = cached.Texture.Texture;
            layers = cached.Layers;
        } else {
            var finished = DrawKeepTogether(handle, iconMetaData, ktItems, size, margin, layers = canCache ? new() : RentLayers());

            ktTexture = finished.Texture;
            if (canCache)
                _keepTogetherCache.Add(finished, layers);
            else
                _renderTargetPool.ReturnAtEndOfFrame(finished);
        }

        //now restore the original color, alpha, blend, and transform so they can be applied to the render target as a whole
        iconMetaData.TransformToApply = ktParentTransform;
        iconMetaData.ColorToApply = ktParentColor;
        iconMetaData.AlphaToApply = ktParentAlpha;
        iconMetaData.ColorMatrixToApply = ktParentColorMatrix;
        iconMetaData.WithoutFilters = false;
        iconMetaData.BlendMode = ktParentBlendMode;
        iconMetaData.View3D.Kind = ktParentKind;
        _drawScale = drawScale;

        return ktTexture;
    }

    /// <summary>
    /// Draws a keep-together group
    /// </summary>
    /// <param name="handle">Draws onto the current render target</param>
    /// <param name="iconMetaData">The icon whose group this is, without what's applied to the group as a whole</param>
    /// <param name="sprites">Everything in the group, in the order it's drawn in</param>
    /// <param name="size">The size of the texture</param>
    /// <param name="margin">The room to leave around the icon</param>
    /// <param name="layers">Gets what the texture is made of</param>
    /// <returns>The finished group, to be returned to the pool</returns>
    private IRenderTexture DrawKeepTogether(DrawingHandleWorld handle, RendererMetaData iconMetaData, List<RendererMetaData> sprites, Vector2i size, Vector2i margin, TextureLayers layers) {
        var outerLayers = _drawnLayers;
        _drawnLayers = layers;

        var group = _renderTargetPool.Rent(size);

        handle.RenderInRenderTarget(group, () => {
            foreach (RendererMetaData ktItem in sprites) {
                //BLEND_INSET_OVERLAY only shows where there's something behind it, so it needs to see that
                if (ktItem.BlendMode == BlendMode.InsertOverlay) {
                    var behind = _renderTargetPool.Rent(size);
                    handle.RenderInRenderTarget(behind, () => {
                        handle.UseShader(_groupCopyInstance);
                        handle.SetTransform(CreateRenderTargetFlipMatrix(size, Vector2.Zero));
                        handle.DrawTextureRect(group.Texture, new Box2(Vector2.Zero, size));
                    }, new Color());

                    _renderTargetPool.ReturnAtEndOfFrame(behind);
                    _groupBehind = behind.Texture;
                }

                //draw the icon in the centre of the KT render target, based on the main icon position
                DrawIcon(handle, size, ktItem, -iconMetaData.Position + (Vector2)margin / IconSize);
                _groupBehind = null;
            }
        }, new Color()); // Not Color.Transparent, which is white and shows through anything see-through

        _drawnLayers = outerLayers;
        return group;
    }

    /// <summary>
    /// Creates a transformation matrix that counteracts RT's
    /// <see cref="DrawingHandleBase.RenderInRenderTarget(IRenderTarget,Action,System.Nullable{Robust.Shared.Maths.Color})"/> quirks
    /// <br/>
    /// If you are using render targets, you will almost certainly want to use this
    /// </summary>
    /// <param name="renderTargetSize">Size of the render target</param>
    /// <param name="renderPosition">The translation to draw the icon at</param>
    /// <remarks>Due to RT applying transformations out of order, render the icon at Vector2.Zero</remarks>
    public static Matrix3x2 CreateRenderTargetFlipMatrix(Vector2i renderTargetSize, Vector2 renderPosition) {
        // RT flips the texture when doing a RenderInRenderTarget(), so we use _flipMatrix to reverse it
        // We must also handle translations here, since RT applies its own transform in an unexpected order
        return FlipMatrix * Matrix3x2.CreateTranslation(renderPosition.X, renderTargetSize.Y - renderPosition.Y);
    }

    /// <param name="transform">An appearance's transform, in [a,d,b,e,c,f] order</param>
    public static Matrix3x2 CreateTransformMatrix(float[] transform) {
        return new(transform[0], transform[1], transform[2], transform[3], transform[4], transform[5]);
    }

    /// <summary>
    /// Places something that's drawn at Vector2.Zero onto a render target
    /// </summary>
    /// <param name="transform">Moves, turns and resizes it around its center</param>
    /// <param name="pixelPosition">The position of its bottom left without the transform</param>
    /// <param name="frameSize">Its size</param>
    /// <param name="renderTargetSize">Size of the render target</param>
    public static Matrix3x2 CalculateDrawingMatrix(Matrix3x2 transform, Vector2 pixelPosition, Vector2i frameSize, Vector2i renderTargetSize) {
        var center = (Vector2)frameSize / 2;

        return Matrix3x2.CreateTranslation(-center)
               * transform
               * Matrix3x2.CreateTranslation(center)
               * CreateRenderTargetFlipMatrix(renderTargetSize, pixelPosition);
    }

    /// <summary>
    /// The whole pixel a sprite is drawn at in 2D. As in BYOND, one that glides moves a pixel at a time, turned or not. Only its
    /// transform can move it by less.
    /// </summary>
    public Vector2 ToWholePixel(Vector2 pixelPosition, Vector2i renderTargetSize) {
        if (View3D.IsActive)
            return pixelPosition;

        // On the render target, where the engine does this to everything else that's drawn
        var snapped = ClickMap.Snap(pixelPosition with { Y = renderTargetSize.Y - pixelPosition.Y });
        return snapped with { Y = renderTargetSize.Y - snapped.Y };
    }
}

#region Render Toggle Commands
public sealed class ToggleScreenOverlayCommand : IConsoleCommand {
    // ReSharper disable once StringLiteralTypo
    public string Command => "togglescreenoverlay";
    public string Description => "Toggle rendering of screen objects";
    public string Help => "";

    public void Execute(IConsoleShell shell, string argStr, string[] args) {
        if (args.Length != 0) {
            shell.WriteError("This command does not take any arguments!");
            return;
        }

        IOverlayManager overlayManager = IoCManager.Resolve<IOverlayManager>();
        if (overlayManager.TryGetOverlay(typeof(DreamViewOverlay), out var overlay) &&
            overlay is DreamViewOverlay screenOverlay) {
            screenOverlay.ScreenOverlayEnabled = !screenOverlay.ScreenOverlayEnabled;
        }
    }
}

public sealed class ToggleMouseOverlayCommand : IConsoleCommand {
    // ReSharper disable once StringLiteralTypo
    public string Command => "togglemouseoverlay";
    public string Description => "Toggle rendering of mouse click area for screen objects";
    public string Help => "";

    public void Execute(IConsoleShell shell, string argStr, string[] args) {
        if (args.Length != 0) {
            shell.WriteError("This command does not take any arguments!");
            return;
        }

        IOverlayManager overlayManager = IoCManager.Resolve<IOverlayManager>();
        if (overlayManager.TryGetOverlay(typeof(DreamViewOverlay), out var overlay) &&
            overlay is DreamViewOverlay screenOverlay) {
            screenOverlay.MouseMapRenderEnabled = !screenOverlay.MouseMapRenderEnabled;
        }
    }
}
#endregion
