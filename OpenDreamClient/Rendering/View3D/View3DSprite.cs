using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared.Dream;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// What the 3D view knows about a sprite: the part of <see cref="RendererMetaData"/> that only means something to it.
/// <see cref="AtomClassifier"/> and <see cref="SpritePlacer"/> fill it in, and the drawers read it.
/// </summary>
internal sealed class View3DSprite {
    /// <summary>
    /// How this is drawn, decided by the map atom it belongs to
    /// </summary>
    public View3DKind Kind;

    /// <summary>
    /// Which kind of box this is (<see cref="View3DKind.Block"/>)
    /// </summary>
    public View3DBox Box;

    /// <summary>
    /// What the player's sight flags let them see this through
    /// </summary>
    public View3DSeen Seen;

    /// <summary>
    /// The sprite of the map atom this belongs to, which this may be an overlay of
    /// </summary>
    public RendererMetaData? Atom;

    /// <summary>
    /// The map atom is a turf
    /// </summary>
    public bool IsTurf;

    /// <summary>
    /// The bottom-left corner of the tile the map atom is on, in map coordinates
    /// </summary>
    public Vector2 AtomBase;

    /// <summary>
    /// The grid tile the map atom is on
    /// </summary>
    public Vector2i AtomTile;

    /// <summary>
    /// The point of the map atom's 2D drawing that's at its feet: the middle of its sprite's bottom edge
    /// </summary>
    public Vector2 Anchor2D;

    /// <summary>
    /// Where the map atom stands on the ground, in map coordinates
    /// </summary>
    public Vector2 Ground;

    /// <summary>
    /// How high off the ground this is, in tiles: on the top of the table it's on, or less than 0 under the floor
    /// </summary>
    public float Lift;

    /// <summary>
    /// The map atom stands in water, so part of it is under the surface (<see cref="View3DKind.Upright"/>)
    /// </summary>
    public bool IsWading;

    /// <summary>
    /// Which way this is seen from, in quarter turns clockwise from looking north. Its dir and smoothing junction are
    /// turned back by this much, so it shows the side the camera sees.
    /// </summary>
    public int Heading;

    /// <summary>
    /// How far ahead of the camera this stands, for drawing far things first
    /// </summary>
    public float Depth;

    /// <summary>
    /// How far to the side of the camera this stands, for drawing far things first among those as far ahead
    /// </summary>
    public float Lateral;

    /// <summary>
    /// How wide the shadow under the map atom is, in tiles, or 0 for none. Only on the atom's own sprite.
    /// </summary>
    public float ShadowWidth;

    /// <summary>
    /// How far its feet are drawn from the middle of the bottom of the map atom's card, right and up, in tiles
    /// </summary>
    public Vector2 ShadowFoot;

    /// <summary>
    /// How far from its 2D place this shows, in map coordinates (<see cref="View3DKind.Text"/>)
    /// </summary>
    public Vector2 TextShift;

    /// <summary>
    /// The map atom hangs on a window if it's on a window's tile
    /// </summary>
    public bool HangsOnWindow;

    /// <summary>
    /// Out of the side of the box this hangs on (<see cref="View3DKind.Mounted"/>)
    /// </summary>
    public Vector2 MountNormal;

    /// <summary>
    /// The corner at the right angle of the half of its tile this fills (<see cref="View3DBox.Half"/>)
    /// </summary>
    public AtomDirection HalfCorner;

    /// <summary>
    /// The part of its tile a table or flap covers, in tiles
    /// </summary>
    public Box2 Footprint;

    /// <summary>
    /// Where the panel stands on the ground, in map coordinates (<see cref="View3DKind.Panel"/>)
    /// </summary>
    public Box2 PanelFootprint;

    /// <summary>
    /// The point of this sprite's 2D drawing with the color of the panel's glass, in map coordinates, and what to multiply
    /// its opacity by, if this is the glass (<see cref="View3DKind.Panel"/>)
    /// </summary>
    public (Vector2 Point, float Fade)? PanelGlass;

    /// <summary>
    /// The boxes of the map atom (<see cref="View3DKind.Model"/>)
    /// </summary>
    public List<Icon3DResource.Part>? ModelParts;

    /// <summary>
    /// This sprite's own 3D textures, if it has any: each goes on the atom's box with its number, or makes another box if
    /// the atom has none. Without, it's painted on the front of its atom's boxes.
    /// </summary>
    public List<Icon3DResource.Part>? SpriteParts;

    /// <summary>
    /// This is the sprite whose 3D textures make the boxes: the map atom's own
    /// </summary>
    public bool IsModelBase;

    /// <summary>
    /// Where the map atom's 2D drawing has its bottom-left corner, which a model's boxes are measured from
    /// </summary>
    public Vector2 ModelOrigin;

    /// <summary>
    /// The point a model turns about to face its dir, in tiles right and back from <see cref="ModelOrigin"/>
    /// </summary>
    public Vector2 ModelPivot;

    /// <summary>
    /// The way a model's front faces, in quarter turns clockwise from south
    /// </summary>
    public int ModelFacing;

    /// <summary>
    /// Where what's on this model rests, if it's something to lie on
    /// </summary>
    public Icon3DResource.Rest? ModelRest;

    /// <summary>
    /// There's something in this model's vis_contents with boxes of its own, such as a crate on a shelf
    /// </summary>
    public bool HoldsOthers;

    /// <summary>
    /// How much higher than the model that holds it this is drawn in 2D, in tiles
    /// </summary>
    public float ModelRise;

    /// <summary>
    /// How high up the shelf above this is, in pixels
    /// </summary>
    public float ModelCeiling;

    /// <summary>
    /// Draws only the boxes of a bed that are in front of who's lying on it, such as its headboard
    /// </summary>
    public bool IsRails;

    /// <summary>
    /// Added to the map coordinates of this sprite's 2D drawing (<see cref="View3DKind.Lying"/>). In 2D someone lying down
    /// is moved to where the bed's sprite shows its mattress. In 3D they lie along its middle.
    /// </summary>
    public Vector2 LyingShift;

    /// <summary>
    /// The shape this stands out of the ground with, once it's been drawn this frame (<see cref="View3DKind.Relief"/>)
    /// </summary>
    public ReliefShapes.Shape? Relief;

    /// <summary>
    /// This is a valve or pump, rather than a pipe (<see cref="View3DKind.Relief"/>)
    /// </summary>
    public bool IsBoxyRelief;

    /// <summary>
    /// Stands up off the ground, so it's drawn after what lies flat, far to near
    /// </summary>
    public bool StandsUp => Kind is View3DKind.Upright or View3DKind.Mounted or View3DKind.Model or View3DKind.Block or View3DKind.Panel or
        View3DKind.Grating or View3DKind.Fence or View3DKind.BlockLight or View3DKind.Lying or View3DKind.Water;

    /// <summary>
    /// Where a card's feet are in the 3D world
    /// </summary>
    public Vector3 Foot => new(Ground, Lift);

    public View3DSprite() {
        Reset();
    }

    /// <summary>
    /// Where a point of the model is on the ground, in map coordinates
    /// </summary>
    /// <param name="point">The point, in the model's own coordinates: tiles to the right and back from the front-left</param>
    public Vector2 ModelToGround(Vector2 point) {
        return ModelOrigin + ModelPivot + View3DTurn.TurnClockwise(point - ModelPivot, ModelFacing);
    }

    /// <summary>
    /// The other way around from <see cref="ModelToGround"/>
    /// </summary>
    public Vector2 GroundToModel(Vector2 ground) {
        return View3DTurn.TurnClockwise(ground - ModelOrigin - ModelPivot, 4 - ModelFacing) + ModelPivot;
    }

    public void Reset() {
        Kind = View3DKind.None;
        Box = View3DBox.Wall;
        Seen = View3DSeen.Normally;
        Atom = null;
        IsTurf = false;
        AtomBase = Vector2.Zero;
        AtomTile = Vector2i.Zero;
        Anchor2D = Vector2.Zero;
        Ground = Vector2.Zero;
        Lift = 0;
        IsWading = false;
        Heading = 0;
        Depth = 0;
        Lateral = 0;
        ShadowWidth = 0;
        ShadowFoot = Vector2.Zero;
        TextShift = Vector2.Zero;
        HangsOnWindow = false;
        MountNormal = Vector2.Zero;
        HalfCorner = AtomDirection.None;
        Footprint = default;
        PanelFootprint = default;
        PanelGlass = null;
        ModelParts = null;
        SpriteParts = null;
        IsModelBase = false;
        ModelOrigin = Vector2.Zero;
        ModelPivot = Vector2.Zero;
        ModelFacing = 0;
        ModelRest = null;
        HoldsOthers = false;
        ModelRise = 0;
        ModelCeiling = float.MaxValue;
        IsRails = false;
        LyingShift = Vector2.Zero;
        Relief = null;
        IsBoxyRelief = false;
    }
}
