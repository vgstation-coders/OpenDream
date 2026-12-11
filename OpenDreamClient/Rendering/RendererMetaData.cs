using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using OpenDreamClient.Rendering.Particles;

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
    public Color ColorToApply;
    public ColorMatrix ColorMatrixToApply;
    public float AlphaToApply;
    public Matrix3x2 TransformToApply;
    public Vector2 RenderPosOffset;
    public string? RenderSource;
    public string? RenderTarget;
    public List<RendererMetaData>? KeepTogetherGroup;
    public VisFlags VisFlags;
    public bool IsVisContent;
    public AppearanceFlags AppearanceFlags;
    public BlendMode BlendMode;
    public MouseOpacity MouseOpacity;
    public AtomDirection? InheritedDir; //shown instead of its own dir (VIS_INHERIT_DIR)
    public Texture? TextureOverride;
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
    /// Shows the light the client draws on its tile, from the lights made with opendream_light()
    /// </summary>
    public bool ShowsLightmap;

    /// <summary>
    /// How the 3D view (opendream.view3d) draws this, decided by the map atom it belongs to
    /// </summary>
    public View3DKind Kind3D;

    /// <summary>
    /// Which kind of box this is (3D view, <see cref="View3DKind.Block"/>)
    /// </summary>
    public View3DBox Box3D;

    /// <summary>
    /// The corner at the right angle of the half of its tile this fills (3D view, <see cref="View3DBox.Half"/>)
    /// </summary>
    public AtomDirection HalfCorner3D;

    /// <summary>
    /// The bottom-left corner of the tile the map atom this belongs to is on, in map coordinates (3D view)
    /// </summary>
    public Vector2 AtomBase;

    /// <summary>
    /// The grid tile the map atom this belongs to is on (3D view)
    /// </summary>
    public Vector2i AtomTile;

    /// <summary>
    /// The sprite of the map atom this belongs to, which this may be an overlay of (3D view)
    /// </summary>
    public RendererMetaData? Atom3D;

    /// <summary>
    /// The point of the map atom's 2D drawing that's at its feet: the middle of its sprite's bottom edge (3D view)
    /// </summary>
    public Vector2 Anchor2D;

    /// <summary>
    /// Where the map atom stands on the ground, in map coordinates (3D view)
    /// </summary>
    public Vector2 Ground3D;

    /// <summary>
    /// How high off the ground this stands, in tiles: on the top of the table it's on (3D view)
    /// </summary>
    public float Lift3D;

    /// <summary>
    /// How wide the shadow under the map atom is, in tiles, or 0 for none (3D view). Only on the atom's own sprite.
    /// </summary>
    public float ShadowWidth3D;

    /// <summary>
    /// How far its feet are drawn from the middle of the bottom of the map atom's card, right and up, in tiles (3D view)
    /// </summary>
    public Vector2 ShadowFoot3D;

    /// <summary>
    /// Out of the side of the box this hangs on (3D view, <see cref="View3DKind.Mounted"/>)
    /// </summary>
    public Vector2 MountNormal;

    /// <summary>
    /// The map atom this belongs to hangs on a window if it's on a window's tile (3D view)
    /// </summary>
    public bool HangsOnWindow;

    /// <summary>
    /// How far from its 2D place this shows, in map coordinates (3D view, <see cref="View3DKind.Text"/>)
    /// </summary>
    public Vector2 TextShift3D;

    /// <summary>
    /// Where the panel stands on the ground, in map coordinates (3D view, <see cref="View3DKind.Panel"/>)
    /// </summary>
    public Box2 PanelFootprint;

    /// <summary>
    /// The point of this sprite's 2D drawing with the color of the panel's glass, in map coordinates, and what to multiply
    /// its opacity by, if this is the glass (3D view, <see cref="View3DKind.Panel"/>)
    /// </summary>
    public (Vector2 Point, float Fade)? PanelGlass;

    /// <summary>
    /// What the player's sight flags let them see this through (3D view)
    /// </summary>
    public View3DSeen Seen3D;

    /// <summary>
    /// How far ahead of the camera this stands, for drawing far things first (3D view)
    /// </summary>
    public float Depth3D;

    /// <summary>
    /// How far to the side of the camera this stands, for drawing far things first among those as far ahead (3D view)
    /// </summary>
    public float Lateral3D;

    /// <summary>
    /// Which way this is seen from in the 3D view, in quarter turns clockwise from looking north. Its dir and smoothing
    /// junction are turned back by this much, so it shows the side the camera sees.
    /// </summary>
    public int Heading3D;

    /// <summary>
    /// The boxes of the map atom this belongs to (3D view, <see cref="View3DKind.Model"/>)
    /// </summary>
    public List<Icon3DResource.Part>? ModelParts;

    /// <summary>
    /// This sprite's own 3D textures, if it has any: each goes on the atom's box with its number, or makes another box if
    /// the atom has none. Without, it's painted on the front of its atom's boxes.
    /// </summary>
    public List<Icon3DResource.Part>? SpriteParts3D;

    /// <summary>
    /// This is the map atom's own sprite, whose 3D textures make the box (3D view)
    /// </summary>
    public bool ModelBase;

    /// <summary>
    /// Where the map atom's 2D drawing has its bottom-left corner, which its box is measured from (3D view)
    /// </summary>
    public Vector2 ModelOrigin;

    /// <summary>
    /// The box's footprint, in tiles: x to the right and y to the back, as seen from in front of it (3D view, tables)
    /// </summary>
    public Box2 ModelFootprint;

    /// <summary>
    /// The point the box turns about to face its dir, in tiles right and back from <see cref="ModelOrigin"/>
    /// </summary>
    public Vector2 ModelPivot;

    /// <summary>
    /// The way the box's front faces, in quarter turns clockwise from south (3D view)
    /// </summary>
    public int ModelFacing;

    /// <summary>
    /// Where what's on this model rests, if it's something to lie on (3D view)
    /// </summary>
    public Icon3DResource.Rest? ModelRest;

    /// <summary>
    /// There's something in this model's vis_contents with boxes of its own, such as a crate on a shelf (3D view)
    /// </summary>
    public bool ModelHolds;

    /// <summary>
    /// How much higher than the model that holds it this is drawn in 2D, in tiles (3D view)
    /// </summary>
    public float ModelRise;

    /// <summary>
    /// How high up the shelf above this is, in pixels (3D view)
    /// </summary>
    public float ModelCeiling;

    /// <summary>
    /// Draws only the boxes of a bed that are in front of who's lying on it, such as its headboard (3D view)
    /// </summary>
    public bool ModelRails;

    /// <summary>
    /// Added to the map coordinates of this sprite's 2D drawing (3D view, <see cref="View3DKind.Lying"/>). In 2D someone
    /// lying down is moved to where the bed's sprite shows its mattress. In 3D they lie along its middle.
    /// </summary>
    public Vector2 LyingShift;

    /// <summary>
    /// The shape this stands out of the ground with, once it's been drawn this frame (3D view, <see cref="View3DKind.Relief"/>)
    /// </summary>
    public DreamViewOverlay.ReliefTile? Relief3D;

    /// <summary>
    /// This is a valve or pump, rather than a pipe (3D view, <see cref="View3DKind.Relief"/>)
    /// </summary>
    public bool ReliefBoxy3D;

    /// <summary>
    /// Stands up off the ground in the 3D view, so it's drawn after what lies flat, far to near
    /// </summary>
    public bool Sort3D => Kind3D is View3DKind.Upright or View3DKind.Mounted or View3DKind.Model or View3DKind.Block or View3DKind.Panel or
        View3DKind.Grating or View3DKind.Fence or View3DKind.BlockLight or View3DKind.Lying;

    public bool IsPlaneMaster => (AppearanceFlags & AppearanceFlags.PlaneMaster) != 0;
    public bool HasRenderSource => !string.IsNullOrEmpty(RenderSource);
    public bool ShouldPassMouse => HasRenderSource && (AppearanceFlags & AppearanceFlags.PassMouse) != 0;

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
        ColorToApply = Color.White;
        ColorMatrixToApply = ColorMatrix.Identity;
        AlphaToApply = 1.0f;
        TransformToApply = Matrix3x2.Identity;
        RenderPosOffset = Vector2.Zero;
        RenderSource = "";
        RenderTarget = "";
        KeepTogetherGroup = null; //don't actually need to allocate this 90% of the time
        VisFlags = VisFlags.None;
        IsVisContent = false;
        AppearanceFlags = AppearanceFlags.None;
        BlendMode = BlendMode.Default;
        MouseOpacity = MouseOpacity.Transparent;
        InheritedDir = null;
        TextureOverride = null;
        Maptext = null;
        MaptextSize = null;
        Particles = null;
        WithoutFilters = false;
        ShadowMasked = false;
        ShowsLightmap = false;
        Kind3D = View3DKind.None;
        Box3D = View3DBox.Wall;
        HalfCorner3D = AtomDirection.None;
        AtomBase = Vector2.Zero;
        AtomTile = Vector2i.Zero;
        Atom3D = null;
        Anchor2D = Vector2.Zero;
        Ground3D = Vector2.Zero;
        Lift3D = 0;
        ShadowWidth3D = 0;
        ShadowFoot3D = Vector2.Zero;
        TextShift3D = Vector2.Zero;
        MountNormal = Vector2.Zero;
        HangsOnWindow = false;
        PanelFootprint = default;
        PanelGlass = null;
        Seen3D = View3DSeen.Normally;
        Depth3D = 0;
        Lateral3D = 0;
        Heading3D = 0;
        ModelParts = null;
        SpriteParts3D = null;
        ModelBase = false;
        ModelOrigin = Vector2.Zero;
        ModelFootprint = default;
        ModelPivot = Vector2.Zero;
        ModelFacing = 0;
        ModelRest = null;
        ModelHolds = false;
        ModelRise = 0;
        ModelCeiling = float.MaxValue;
        ModelRails = false;
        LyingShift = Vector2.Zero;
        Relief3D = null;
        ReliefBoxy3D = false;
    }

    public Texture? GetTexture(DreamViewOverlay viewOverlay, DrawingHandleWorld handle) {
        if (MainIcon == null)
            return null;

        var texture = MainIcon.GetTexture(viewOverlay, handle, this, TextureOverride, Flick);
        MainIcon.LastRenderedTexture = texture;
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
        val = IsScreen ? 0 : Sort3D.CompareTo(other.Sort3D);
        if (val != 0) {
            return val;
        }

        if (Sort3D && !IsScreen) {
            val = other.Depth3D.CompareTo(Depth3D);
            if (val != 0) {
                return val;
            }

            val = other.Lateral3D.CompareTo(Lateral3D);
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

        //FLOAT_LAYER must be sorted local to the thing they're floating on, and since all overlays/underlays share their parent's UID, we
        //can do that here.
        if (Uid == other.Uid && MainIcon?.Appearance?.Layer < -1 && other.MainIcon?.Appearance?.Layer < -1) { //if these are FLOAT_LAYER, sort amongst them
            val = MainIcon.Appearance.Layer.CompareTo(other.MainIcon.Appearance.Layer);
            if (val != 0) {
                return val;
            }
        }

        return TieBreaker.CompareTo(other.TieBreaker);
    }
}
