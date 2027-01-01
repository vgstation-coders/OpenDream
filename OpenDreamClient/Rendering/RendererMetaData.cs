using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using OpenDreamClient.Rendering.Particles;
using OpenDreamClient.Rendering.View3D;

namespace OpenDreamClient.Rendering;

internal sealed class RendererMetaData : IComparable<RendererMetaData> {
    public DreamIcon? MainIcon;
    public Vector2 Position;
    public int Plane; //true plane value may be different from appearance plane value, due to special flags
    public float Layer; //ditto for layer
    public EntityUid Uid;
    public EntityUid RootUid; //the UID of the object this is shown on (ie, for vis_contents)
    public EntityUid ClickUid; //the UID of the object clicks on this should be passed to (ie, for overlays)
    public bool IsScreen;
    public int TieBreaker; //Used for biasing render order (ie, for overlays)

    /// <summary>
    /// What this is an overlay, an underlay, in the vis_contents or the maptext of
    /// </summary>
    public RendererMetaData? AttachedTo;

    /// <summary>
    /// How many things there are from here to the atom by <see cref="AttachedTo"/>
    /// </summary>
    public int AttachedDepth;

    public AttachedOrder AttachedAs;

    /// <summary>
    /// This is the client image drawn instead of the atom it's on (image.override)
    /// </summary>
    public bool OverridesAtom;

    /// <summary>
    /// The layer of an overlay or underlay among the others on the same thing. It's only set if it's negative (FLOAT_LAYER).
    /// </summary>
    public float FloatLayer;

    public Color ColorToApply;
    public ColorMatrix ColorMatrixToApply;
    public float AlphaToApply;

    /// <summary>
    /// The client.color to draw this with. It's already in <see cref="ColorToApply"/> instead if it can be.
    /// </summary>
    public ClientColorMatrix? ClientColor;

    /// <summary>
    /// What this has to be drawn with to look like its plane master would make it, as it isn't on its own plane. It's already
    /// in <see cref="ColorToApply"/> instead if it can be.
    /// </summary>
    public PlaneColor? PlaneColor;

    /// <summary>
    /// The part of <see cref="AlphaToApply"/> that's from its plane master, so what comes after <see cref="ClientColor"/>
    /// </summary>
    public float PlaneAlpha;

    public Matrix3x2 TransformToApply;
    public Vector2 RenderPosOffset;
    public string? RenderSource;
    public string? RenderTarget;

    /// <summary>
    /// The sprite drawn on our <see cref="RenderSource"/>, which gets our clicks if we have PASS_MOUSE
    /// </summary>
    public RendererMetaData? PassMouseTo;

    public List<RendererMetaData>? KeepTogetherGroup;

    /// <summary>
    /// Part of the KEEP_TOGETHER group of something it's on
    /// </summary>
    public bool InKeepTogetherGroup;

    public VisFlags VisFlags;
    public bool IsVisContent;
    public AppearanceFlags AppearanceFlags;
    public BlendMode BlendMode;
    public MouseOpacity MouseOpacity;
    public AtomDirection? InheritedDir; //shown instead of its own dir (VIS_INHERIT_DIR)
    public Texture? TextureOverride;

    /// <summary>
    /// <see cref="TextureOverride"/> is one of our render targets, so its colors aren't like an icon's. See
    /// <see cref="RenderTargetPool.ColorFormat"/>.
    /// </summary>
    public bool OverrideIsRendered;

    /// <summary>
    /// What <see cref="TextureOverride"/> is made of, if it's a render target's
    /// </summary>
    public TextureLayers? OverrideLayers;

    /// <summary>
    /// The texture this was last drawn with. Other sprites can have the same <see cref="MainIcon"/>, such as its maptext.
    /// </summary>
    public Texture? DrawnTexture;

    /// <summary>
    /// <see cref="DrawnTexture"/> is one of our render targets, as with <see cref="OverrideIsRendered"/>
    /// </summary>
    public bool DrawnIsRendered;

    /// <summary>
    /// What <see cref="DrawnTexture"/> is made of, if it's a render target's
    /// </summary>
    public TextureLayers? DrawnLayers;

    /// <summary>
    /// The <see cref="DreamIcon.TextureRenderOffset"/> this was last drawn with
    /// </summary>
    public Vector2 DrawnOffset;

    /// <summary>
    /// For a plane master with a color matrix: how much of each pixel its plane's sprites cover
    /// </summary>
    public Texture? PlaneCoverage;

    public string? Maptext;
    public Vector2i? MaptextSize;
    public ParticleSystem? Particles;
    public ClientAppearanceSystem.Flick? Flick;

    /// <summary>
    /// Drawn without its filters, as they're for the whole KEEP_TOGETHER group it's being drawn into
    /// </summary>
    public bool WithoutFilters;

    /// <summary>
    /// Drawn on the map through the line-of-sight shadow mask (opendream.pixel_shadows)
    /// </summary>
    public bool ShadowMasked;

    /// <summary>
    /// Only drawn where the line-of-sight shadow mask hides the map (opendream.pixel_shadows)
    /// </summary>
    public bool OnlyInShadow;

    /// <summary>
    /// This is the blackness over tiles the player can't see (SEE_BLACKNESS), and how much it covers in icon pixels. It has no
    /// icon.
    /// </summary>
    public Vector2i? BlacknessSize;

    /// <summary>
    /// This maptext is drawn over the finished view, at the resolution of the screen, instead of onto its plane
    /// </summary>
    public bool DrawnOnScreen;

    /// <summary>
    /// Shows the light the client draws on its tile, from the lights made with opendream_light()
    /// </summary>
    public bool ShowsLightmap;

    /// <summary>
    /// How the 3D view (opendream.view3d) draws this
    /// </summary>
    public readonly View3DSprite View3D = new();

    public bool IsPlaneMaster => (AppearanceFlags & AppearanceFlags.PlaneMaster) != 0;
    public bool HasRenderSource => !string.IsNullOrEmpty(RenderSource);
    public bool ShouldPassMouse => HasRenderSource && (AppearanceFlags & AppearanceFlags.PassMouse) != 0;

    /// <summary>
    /// The sprite that clicks on this go to, if it has any mouse opacity
    /// </summary>
    public RendererMetaData? ClickTarget => ShouldPassMouse ? PassMouseTo : this;

    /// <summary>
    /// The size of what can be clicked, or null if nothing can. That's what was drawn. With mouse_opacity = 2, an icon that
    /// has nothing to draw for its icon_state still catches the mouse: vgstation13 covers the screen with one to start a drag.
    /// </summary>
    public Vector2i? ClickSize => MouseOpacity == MouseOpacity.Opaque ? OpaqueClickSize : DrawnTexture?.Size;

    /// <summary>
    /// What <see cref="ClickSize"/> is with mouse_opacity = 2
    /// </summary>
    public Vector2i? OpaqueClickSize => DrawnTexture?.Size ?? _emptyIconSize;

    /// <summary>
    /// A screen object that lets the mouse through. The server may have changed that, which the client hasn't heard of yet.
    /// </summary>
    public bool IsHiddenFromMouse => MouseOpacity == MouseOpacity.Transparent && IsScreen && !IsPlaneMaster && (OverridesAtom || AttachedAs == AttachedOrder.Itself);

    /// <summary>The size of an atom's icon that had nothing to draw</summary>
    private Vector2i? _emptyIconSize;

    /// <summary>
    /// What clicks look at, which is what was drawn last
    /// </summary>
    public ClickableArea Clickable {
        get => new(DrawnTexture, DrawnLayers, DrawnOffset, _emptyIconSize);
        set => (DrawnTexture, DrawnLayers, DrawnOffset, _emptyIconSize) = value;
    }

    /// <param name="Texture">See <see cref="DrawnTexture"/></param>
    /// <param name="Layers">See <see cref="DrawnLayers"/></param>
    /// <param name="Offset">See <see cref="DrawnOffset"/></param>
    /// <param name="EmptyIconSize">The size of an icon that had nothing to draw</param>
    public readonly record struct ClickableArea(Texture? Texture, TextureLayers? Layers, Vector2 Offset, Vector2i? EmptyIconSize);

    /// <summary>
    /// What clicks look at instead, if <see cref="DrawnTexture"/> has particles or text in it. They can't be clicked.
    /// </summary>
    public ClickableArea? WithoutUnclickable;

    public RendererMetaData() {
        Reset();
    }

    public void Reset() {
        MainIcon = null;
        Position = Vector2.Zero;
        Plane = 0;
        Layer = 0;
        Uid = EntityUid.Invalid;
        RootUid = EntityUid.Invalid;
        ClickUid = EntityUid.Invalid;
        IsScreen = false;
        TieBreaker = 0;
        AttachedTo = null;
        AttachedDepth = 0;
        AttachedAs = AttachedOrder.Itself;
        OverridesAtom = false;
        FloatLayer = 0;
        ColorToApply = Color.White;
        ColorMatrixToApply = ColorMatrix.Identity;
        AlphaToApply = 1.0f;
        ClientColor = null;
        PlaneColor = null;
        PlaneAlpha = 1.0f;
        TransformToApply = Matrix3x2.Identity;
        RenderPosOffset = Vector2.Zero;
        RenderSource = "";
        RenderTarget = "";
        PassMouseTo = null;
        KeepTogetherGroup = null; //don't actually need to allocate this 90% of the time
        InKeepTogetherGroup = false;
        VisFlags = VisFlags.None;
        IsVisContent = false;
        AppearanceFlags = AppearanceFlags.None;
        BlendMode = BlendMode.Default;
        MouseOpacity = MouseOpacity.Transparent;
        InheritedDir = null;
        TextureOverride = null;
        OverrideIsRendered = false;
        OverrideLayers = null;
        DrawnTexture = null;
        DrawnIsRendered = false;
        DrawnLayers = null;
        _emptyIconSize = null;
        DrawnOffset = Vector2.Zero;
        Maptext = null;
        MaptextSize = null;
        Particles = null;
        WithoutUnclickable = null;
        WithoutFilters = false;
        ShadowMasked = false;
        OnlyInShadow = false;
        BlacknessSize = null;
        DrawnOnScreen = false;
        ShowsLightmap = false;
        PlaneCoverage = null;
        View3D.Reset();
    }

    /// <summary>
    /// Has this drawn with one of our render targets, instead of its icon
    /// </summary>
    /// <param name="texture">The render target's texture</param>
    /// <param name="layers">What it's made of</param>
    public void SetRenderedTexture(Texture texture, TextureLayers? layers = null) {
        TextureOverride = texture;
        OverrideIsRendered = true;
        OverrideLayers = layers;
    }

    public Texture? GetTexture(DreamViewOverlay viewOverlay, DrawingHandleWorld handle) {
        if (MainIcon == null)
            return null;

        var texture = MainIcon.GetTexture(viewOverlay, handle, this, TextureOverride, Flick);
        MainIcon.LastRenderedTexture = texture;
        MainIcon.LastTextureIsRendered = DrawnIsRendered;
        DrawnTexture = texture;
        DrawnOffset = MainIcon.TextureRenderOffset;

        // Not an overlay's or underlay's: the atom it's on catches the mouse
        var isAtom = OverridesAtom || AttachedAs is AttachedOrder.Itself or AttachedOrder.VisContent or AttachedOrder.VisUnderlay;
        var dmi = MainIcon.DMI ?? (OverridesAtom ? AttachedTo!.MainIcon!.DMI : null);
        _emptyIconSize = texture == null && isAtom && !HasRenderSource ? dmi?.IconSize : null;
        return texture;
    }

    public int CompareTo(RendererMetaData? other) {
        if (other == null)
            return 1;

        //Render target and source ordering is done first.
        //Anything with a render target goes first
        int val = (!string.IsNullOrEmpty(RenderTarget)).CompareTo(!string.IsNullOrEmpty(other.RenderTarget));
        if (val != 0) {
            return -val;
        }

        //Anything with a render source which points to a render target must come *after* that render_target
        if (HasRenderSource && RenderSource == other.RenderTarget) {
            return 1;
        }

        //We now return to your regularly scheduled sprite render order

        //Plane
        val =  Plane.CompareTo(other.Plane);
        if (val != 0) {
            return val;
        }

        //Plane master objects go first for any given plane
        val = IsPlaneMaster.CompareTo(IsPlaneMaster);
        if (val != 0) {
            return -val; //sign flip because we want 1 < -1
        }

        //sub-plane (ie, HUD vs not HUD)
        val = IsScreen.CompareTo(other.IsScreen);
        if (val != 0) {
            return val;
        }

        //3D view: what stands up is drawn after what lies flat, from far to near. Screen objects keep their own order.
        val = IsScreen ? 0 : View3D.StandsUp.CompareTo(other.View3D.StandsUp);
        if (val != 0) {
            return val;
        }

        if (View3D.StandsUp && !IsScreen) {
            val = other.View3D.Depth.CompareTo(View3D.Depth);
            if (val != 0) {
                return val;
            }

            val = other.View3D.Lateral.CompareTo(View3D.Lateral);
            if (val != 0) {
                return val;
            }
        }

        //depending on world.map_format, either layer or physical position
        //TODO
        val = Layer.CompareTo(other.Layer);
        if (val != 0) {
            return val;
        }

        //Finally, tie-breaker - in BYOND, this is order of creation of the sprites
        //for us, we use EntityUID, with a tie-breaker (for underlays/overlays and vis_contents)
        val = RootUid.CompareTo(other.RootUid);
        if (val != 0) {
            return val;
        }

        return CompareAttached(this, other);
    }

    public void AttachTo(RendererMetaData parent, AttachedOrder order, float floatLayer = 0) {
        AttachedTo = parent;
        AttachedDepth = parent.AttachedDepth + 1;
        AttachedAs = order;
        FloatLayer = floatLayer;
    }

    /// <summary>
    /// Sorts what's drawn on one atom: whatever's on an overlay stays with that overlay. FLOAT_LAYERs only count among the
    /// overlays, or underlays, of the same thing.
    /// </summary>
    /// <remarks>
    /// All turfs share one UID. They're compared as if they were one turf, so that no turf covers another's overlays.
    /// </remarks>
    private static int CompareAttached(RendererMetaData a, RendererMetaData b) {
        if (ReferenceEquals(a, b))
            return 0;

        int val;
        if (a.AttachedDepth > b.AttachedDepth) {
            val = CompareAttached(a.AttachedTo!, b);
            return val != 0 ? val : ((sbyte)a.AttachedAs).CompareTo((sbyte)AttachedOrder.Itself);
        }

        if (a.AttachedDepth < b.AttachedDepth) {
            val = CompareAttached(a, b.AttachedTo!);
            return val != 0 ? val : ((sbyte)AttachedOrder.Itself).CompareTo((sbyte)b.AttachedAs);
        }

        if (a.AttachedDepth == 0)
            return 0;

        val = CompareAttached(a.AttachedTo!, b.AttachedTo!);
        if (val != 0)
            return val;

        val = ((sbyte)a.AttachedAs).CompareTo((sbyte)b.AttachedAs); // Comparing the enum itself would allocate
        if (val != 0)
            return val;

        val = a.FloatLayer.CompareTo(b.FloatLayer);
        return val != 0 ? val : a.TieBreaker.CompareTo(b.TieBreaker);
    }
}

/// <summary>
/// The order in which what's on something is drawn
/// </summary>
internal enum AttachedOrder : sbyte {
    RenderTarget = -3,
    VisUnderlay = -2,
    Underlay = -1,
    Itself = 0,
    Overlay = 1,
    VisContent = 2,
    Maptext = 3
}
