using System.Globalization;
using System.Runtime.InteropServices;
using OpenDreamClient.Resources;
using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Console;
using Robust.Shared.Timing;

namespace OpenDreamClient.Rendering;

/// <summary>
/// How the 3D view (opendream.view3d) draws a sprite
/// </summary>
internal enum View3DKind : byte {
    /// <summary>Drawn on the screen as in 2D: screen objects, or anything while the 3D view is off</summary>
    None,

    /// <summary>Lies on the ground: turfs, pipes, wires, blood, lying mobs, and lighting away from boxes</summary>
    Flat,

    /// <summary>Lies on the ground but stands out of it, see <see cref="SpriteRelief"/>: exposed pipes and cables</summary>
    Relief,

    /// <summary>Stands as a card facing the camera: objects and mobs</summary>
    Upright,

    /// <summary>Lies flat on top of a bed or table: whoever's lying down there</summary>
    Lying,

    /// <summary>Hangs flat against the side of a box: things mounted on walls, such as APCs and signs</summary>
    Mounted,

    /// <summary>A box filling its tile, with its sprite on the top and on the sides: walls, doors, windows, girders</summary>
    Block,

    /// <summary>
    /// A box as thin as the strip its sprite fills along one edge of its tile: side windows, closed border firelocks
    /// </summary>
    Panel,

    /// <summary>A see-through sprite standing up across the middle of its tile, towards what's beside it: grilles</summary>
    Grating,

    /// <summary>
    /// A thin sheet along the edge of its tile that its dir is towards: a fence, a railing (opendream.view3d_fences)
    /// </summary>
    Fence,

    /// <summary>
    /// Boxes made from its icon's 3D textures (a ".3d.dmi" file beside its ".dmi"), turned to face its dir: machines.
    /// Its overlays go on the boxes' fronts, or on their sides too if they have 3D textures of their own.
    /// </summary>
    Model,

    /// <summary>
    /// Text too wide for its atom's tile, which floats over the atom: what it says. It's as big and as sharp as in 2D,
    /// however far away the atom is.
    /// </summary>
    Text,

    /// <summary>Lighting, until it's known whether there's a box on its tile (see <see cref="DreamViewOverlay.Resolve3D"/>)</summary>
    Light,

    /// <summary>Lighting on a box's tile, spread over the faces of the box</summary>
    BlockLight
}

/// <summary>
/// What a box (<see cref="View3DKind.Block"/>) is like in the 3D view
/// </summary>
internal enum View3DBox : byte {
    /// <summary>
    /// Its whole sprite on the top and on each side: walls, windows, girders. A side only joins up with what's beside it,
    /// whatever the sprite joins up with from above.
    /// </summary>
    Wall,

    /// <summary>
    /// Its whole sprite on the two sides people go through, and the edges of its sprite carried across the top and the
    /// other two sides, which would look like more doors otherwise (opendream.view3d_doors)
    /// </summary>
    Door,

    /// <summary>
    /// A low box, with the top of its sprite on top and the sprite's front edge on its sides. Things stand on it
    /// (opendream.view3d_tables).
    /// </summary>
    Table,

    /// <summary>
    /// A flap in a counter, picked with the tables but with "door" in its icon state: a board as high as the counter, or
    /// standing on its side if it's open
    /// </summary>
    Flap,

    /// <summary>A wall cut in half along a diagonal, whose sprite fills only that half: corner walls</summary>
    Half,

    /// <summary>The lighting of a tile with a closed curtain across it: on the ground and on the curtain</summary>
    Curtain
}

/// <summary>
/// What the player sees a map atom through in the 3D view, with SEE_MOBS and the like
/// </summary>
internal enum View3DSeen : byte {
    Normally,

    /// <summary>Lies flat where some of the ground is out of sight and covered. It's drawn on top of that.</summary>
    Shade,

    /// <summary>On a tile that's out of sight. It's drawn on top of everything, as nothing hides it in 2D.</summary>
    Walls
}

/// <summary>
/// opendream.view3d, which isn't BYOND behaviour: the map is drawn through a tilted perspective camera, which can turn
/// to look along any of the four directions.
/// </summary>
/// <remarks>
/// The map is still drawn sprite by sprite onto its planes, the same as in 2D, so plane masters, blend modes, colours,
/// filters and the lighting plane all keep working. Only where each sprite lands changes:
/// <list type="bullet">
/// <item>What lies flat (turfs, pipes, lighting) is laid on the ground, each corner put through the camera.</item>
/// <item>What stands up (objects, mobs) is a card standing where its sprite's bottom edge is, facing the camera. A card
/// is all the same distance from the camera, so it's the 2D sprite scaled and moved.</item>
/// <item>A card whose pixel offset puts it on a wall instead hangs flat against that wall's side.</item>
/// <item>Opaque atoms (walls, closed doors), and the see-through ones opendream.view3d_boxes names (windows, open doors,
/// girders), are boxes. Their sprite is drawn on the top and on each side the camera can see. A see-through one whose
/// sprite only fills a strip along an edge of its tile (side windows) is a thin panel on that edge.</item>
/// <item>Gratings (opendream.view3d_gratings: grilles) are a single sheet across their tile, to be seen through. So are
/// curtains without 3D textures (opendream.view3d_curtains).</item>
/// <item>An atom whose icon has 3D textures for its icon state is a box made from them (see <see cref="Icon3DResource"/>).</item>
/// <item>Pipes and cables with no floor over them stand out of the ground, rounded (see <see cref="SpriteRelief"/>).</item>
/// <item>What's on a table or a bed is lifted onto it. Whoever lies on a bed turns with it.</item>
/// </list>
/// Cards and what hangs on walls show the dir, and the smoothing junction, that faces the camera, so they stay put in
/// the world as the camera turns.
/// What stands up has no depth buffer to sort it, so it's drawn far to near onto one plane of its own (the 3D world
/// plane), which is put just below the lighting plane. What lies flat is drawn first, so it never covers anything.
/// The camera only tilts and turns about the point it looks at, so far to near is along the way it looks.
/// The planes are drawn at the map's on-screen resolution (opendream.view3d_full_resolution): scaled up from one pixel
/// per icon pixel, the perspective's resampling shows as big crawling pixels whenever anything moves.
/// </remarks>
internal sealed partial class DreamViewOverlay {
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IDreamResourceManager _dreamResources = default!;

    /// <summary>
    /// The most tiles the 3D view looks out in any direction. RT sends entities within net.pvs_range (25) of the eye.
    /// </summary>
    private const int View3DMaxRange = 24;

    /// <summary>
    /// Further than anything in view is from anything else, see <see cref="View3DSeen"/>
    /// </summary>
    private const float View3DSeenDepth = 1000;

    /// <summary>
    /// Vertices queued before they're drawn, at most
    /// </summary>
    private const int View3DMaxBatchVertices = 6 * 2048;

    /// <summary>
    /// How far into a box's tile a card's foot has to be to hang on that box, in tiles. Wall-mounted things are offset a
    /// whole tile or 24 pixels of 32; things merely nudged towards a wall shouldn't stick to it.
    /// </summary>
    private const float View3DMountDepth = 0.2f;

    /// <summary>
    /// How far off a box's side what hangs on it is, in tiles
    /// </summary>
    private const float View3DMountGap = 0.02f;

    /// <summary>
    /// How quickly the camera turns to a new heading (1/seconds): it closes about 70% of the gap each tenth of a second
    /// </summary>
    private const float View3DTurnRate = 12f;

    /// <summary>
    /// How high curtains are, as their sprite is, and how thick their lighting takes them to be, in tiles
    /// </summary>
    private const float View3DCurtainHeight = 1f, View3DCurtainThickness = 4f / 32;

    /// <summary>
    /// The column of a door's sprite that's carried across the sides people don't go through, in pixels from its left
    /// </summary>
    private const float View3DDoorSideColumn = 0.5f;

    /// <summary>
    /// How thick the flap of a counter is, and how high it stands when it's open, in tiles
    /// </summary>
    private const float View3DFlapThickness = 0.1f, View3DFlapLength = 0.7f;

    /// <summary>
    /// How far into a half wall's sprite its cut side shows, from the diagonal, in pixels along its other sides
    /// </summary>
    private const float View3DCutDepth = 20f;

    /// <summary>
    /// How thick a fence is, and how far from the middle of its tile the posts at its ends are, in tiles
    /// </summary>
    private const float View3DFenceThickness = 0.125f, View3DFenceEnd = 0.4375f;

    /// <summary>
    /// The most opaque a panel's glass gets. Some icons draw theirs nearly solid, as it's only seen from above in 2D.
    /// </summary>
    private const float View3DGlassAlpha = 0.5f;

    /// <summary>
    /// What's in the middle of a box's sprite is glass if it's less opaque than this
    /// </summary>
    private const float View3DWindowAlpha = 0.75f;

    private bool _view3DEnabled, _view3DFollow, _view3DFullResolution;
    private float _view3DTilt, _view3DDistance, _view3DWallHeight, _view3DTableHeight, _view3DFraming;
    private int _view3DTableFront;

    private readonly View3DAtomRules _view3DBoxes = new(), _view3DGratings = new(), _view3DCurtains = new(),
        _view3DDoors = new(), _view3DTables = new(), _view3DFences = new(), _view3DCards = new(), _view3DLyingFlat = new(),
        _view3DClearWalls = new();

    private int _view3DUprightPlane, _view3DHeading;
    private float _view3DUprightLayer, _view3DWindowLayer;

    /// <summary>
    /// The way the camera looks, in radians clockwise from north. It turns smoothly to each new heading.
    /// </summary>
    private float _view3DYaw;

    private bool _view3DYawSet;

    /// <summary>
    /// The heading nearest the way the camera looks this frame: 0 north, 1 east, 2 south, 3 west
    /// </summary>
    private int _view3DQuarter;

    /// <summary>
    /// The 3D textures of each icon the 3D view has drawn, by its resource ID: null if it has none, or until they load
    /// </summary>
    private readonly Dictionary<int, Icon3DResource?> _icon3D = new();

    private int _icon3DReloads;

    /// <summary>
    /// The map is being drawn through the 3D view's camera this frame
    /// </summary>
    public bool View3DActive { get; private set; }

    /// <summary>
    /// Pixels of the planes' render targets per pixel of an icon: 1, or the viewport's scale when the 3D view draws at
    /// full resolution
    /// </summary>
    public int ViewScale { get; private set; } = 1;

    /// <summary>
    /// What's being drawn is scaled up this much, onto a plane at <see cref="ViewScale"/>
    /// </summary>
    private int _drawScale = 1;

    /// <summary>
    /// The tiles whose visibility is worked out this frame, centred on the eye. The view in 2D, bigger in 3D.
    /// </summary>
    private ViewRange _tileViewRange;

    private Vector2i _view3DEyeTile;

    /// <summary>
    /// The tiles with a box on them this frame
    /// </summary>
    private readonly HashSet<Vector2i> _view3DBoxTiles = new();

    /// <summary>
    /// The tiles with a see-through box as high up as windows on them this frame (opendream.view3d_window_layer)
    /// </summary>
    private readonly HashSet<Vector2i> _view3DWindowTiles = new();

    /// <summary>
    /// The tiles with a grating on them this frame
    /// </summary>
    private readonly HashSet<Vector2i> _view3DGratingTiles = new();

    /// <summary>
    /// The fences this frame: their tile, and the edge of it they're on, as <see cref="ModelFacingOf"/>
    /// </summary>
    private readonly HashSet<(Vector2i Tile, int Facing)> _view3DFenceEdges = new();

    /// <summary>
    /// The tiles with something opaque on them this frame that isn't a box: a closed curtain, a mech, smoke
    /// </summary>
    private readonly HashSet<Vector2i> _view3DOpaqueCardTiles = new();

    /// <summary>
    /// The tiles with a door's box on them this frame, and the door's sprite
    /// </summary>
    private readonly Dictionary<Vector2i, RendererMetaData> _view3DDoorTiles = new();

    /// <summary>
    /// The tiles with a table on them this frame, and the table's sprite
    /// </summary>
    private readonly Dictionary<Vector2i, RendererMetaData> _view3DTableTiles = new();

    /// <summary>
    /// The tiles with a model to lie on this frame (a bed, an operating table), and the model's sprite
    /// </summary>
    private readonly Dictionary<Vector2i, RendererMetaData> _view3DBedTiles = new();

    /// <summary>
    /// The beds with someone lying on them this frame
    /// </summary>
    private readonly HashSet<RendererMetaData> _view3DUsedBeds = new();

    /// <summary>
    /// The text floating over atoms this frame, and where its lines show in the 2D view's map coordinates, of those placed
    /// so far
    /// </summary>
    private readonly List<RendererMetaData> _view3DTexts = new();

    private readonly List<(RendererMetaData Atom, Box2 Lines)> _view3DPlacedTexts = new();

    private static readonly Comparison<RendererMetaData> NearTextFirst = (a, b) => {
        var byDepth = a.Depth3D.CompareTo(b.Depth3D);
        return byDepth != 0 ? byDepth : a.Position.X.CompareTo(b.Position.X);
    };

    /// <summary>
    /// The tiles with a wall cut in half along a diagonal this frame, and the corner at its right angle
    /// </summary>
    private readonly Dictionary<Vector2i, AtomDirection> _view3DHalfTiles = new();

    /// <summary>
    /// The tiles with lighting of their own this frame
    /// </summary>
    private readonly Dictionary<Vector2i, RendererMetaData> _view3DLitTiles = new();

    /// <summary>
    /// The tiles under fog as high as a wall this frame, which hides the sides of boxes next to it
    /// </summary>
    private readonly HashSet<Vector2i> _view3DFogTiles = new();

    /// <summary>
    /// The tiles whose turf is opaque, of those drawn this frame. Turfs are collected before movables.
    /// </summary>
    private readonly HashSet<Vector2i> _view3DWallTurfs = new();

    /// <summary>
    /// The tiles filled by a window, a grating or anything else like a wall this frame and the last one, which machines
    /// face away from. Not doors, or machines would turn as they open. The last frame's are complete, whatever order
    /// things are collected in.
    /// </summary>
    private HashSet<Vector2i> _view3DFilledTiles = new(), _view3DFilledTilesLast = new();

    /// <summary>
    /// The tiles with a model whose dir doesn't say which way it faces, this frame and the last one. Those that have been
    /// moved aren't in it, or a crate pulled past a machine would turn it.
    /// </summary>
    private HashSet<Vector2i> _view3DMachineTiles = new(), _view3DMachineTilesLast = new();

    /// <summary>
    /// The tiles with a curtain on them this frame and the last one
    /// </summary>
    private HashSet<Vector2i> _view3DCurtainTiles = new(), _view3DCurtainTilesLast = new();

    /// <summary>
    /// The way the models whose dir doesn't say face, this frame and the last one, see <see cref="FindModelFacing3D"/>
    /// </summary>
    private Dictionary<EntityUid, (Vector2i Tile, int Facing, bool Moved)> _modelFacings = new(), _modelFacingsLast = new();

    /// <summary>
    /// The boxes of the model being drawn that are still to be drawn, and the faces to put on each
    /// </summary>
    private readonly List<(Icon3DResource.Part Box, Icon3DResource.Part Faces)> _modelQueue = new();

    // This frame's camera, in map coordinates (tiles; x east, y north, z up)
    private Box2 _camWorldAABB;
    private Vector2 _camTarget;
    private Vector2 _camScreen; // The middle of the view, where the point it looks at shows
    private Vector2 _camForward, _camRight; // On the ground: the way it looks, and its right
    private Vector3 _camPos;
    private float _camSin, _camCos, _camDistance;

    /// <summary>
    /// The lowest plane above the player's mob whose plane master multiplies onto what's below it (the lighting plane).
    /// Map atoms on it or above lie on the ground as light.
    /// </summary>
    private int _view3DLightingPlane = int.MaxValue;

    /// <summary>
    /// The 3D world plane is drawn just before this plane
    /// </summary>
    private int _world3DInsertBefore = int.MaxValue;

    /// <summary>
    /// Everything that stands up, drawn far to near
    /// </summary>
    private DreamPlane? _world3DPlane;

    private readonly List<DrawVertexUV2DColor> _view3DVertices = new();
    private Texture? _view3DBatchTexture;
    private ShaderInstance? _view3DBatchShader;

    // A quad's corners, reused
    private readonly Vector2[] _quadMap = new Vector2[4];
    private readonly Vector2[] _quadUV = new Vector2[4];
    private readonly Vector3[] _quadWorld = new Vector3[4], _quadFace = new Vector3[4], _quadPiece = new Vector3[4];
    private readonly Vector2[] _quadFaceUV = new Vector2[4];
    private readonly Vector2[] _quadProjected = new Vector2[4];
    private readonly Color[] _quadColors = new Color[4];

    // A model face's corners, in its own coordinates (pixels right, back and up), and the pixels of its texture there
    private readonly Vector3[] _modelCorners = new Vector3[4];
    private readonly Vector2[] _modelPixels = new Vector2[4];

    /// <summary>
    /// A texture to put on a face, as DrawPrimitives() draws it
    /// </summary>
    private readonly record struct FaceImage(Texture Source, Box2 UV, Vector2 Size) {
        public FaceImage(Texture texture) : this(GetSourceTexture(texture, out var uv), uv, texture.Size) { }

        /// <summary>
        /// The texture coordinates of a point of the image, in pixels from its top-left
        /// </summary>
        public Vector2 UVAt(Vector2 pixel) {
            return new Vector2(UV.Left + UV.Width * pixel.X / Size.X, UV.Top - UV.Height * pixel.Y / Size.Y);
        }
    }

    private static readonly Comparison<RendererMetaData> World3DOrder = (a, b) => {
        var val = b.Depth3D.CompareTo(a.Depth3D);
        if (val != 0)
            return val;

        val = b.Lateral3D.CompareTo(a.Lateral3D);
        return val != 0 ? val : a.CompareTo(b);
    };

    private void InitView3D() {
        _configurationManager.OnValueChanged(OpenDreamCVars.View3D, value => {
            _view3DEnabled = value;
            DirtyTileVisibility();
        }, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DTilt, value => {
            _view3DTilt = value;
            DirtyTileVisibility();
        }, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DDistance, value => {
            _view3DDistance = value;
            DirtyTileVisibility();
        }, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DWallHeight, value => _view3DWallHeight = value, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DUprightPlane, value => _view3DUprightPlane = value, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DHeading, value => _view3DHeading = value, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DFollow, value => _view3DFollow = value, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DBoxes, _view3DBoxes.Parse, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DGratings, _view3DGratings.Parse, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DCurtains, _view3DCurtains.Parse, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DFences, _view3DFences.Parse, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DCards, _view3DCards.Parse, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DFlat, _view3DLyingFlat.Parse, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DClearWalls, _view3DClearWalls.Parse, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DUprightLayer, value => _view3DUprightLayer = value, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DWindowLayer, value => _view3DWindowLayer = value, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DDoors, _view3DDoors.Parse, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DTables, _view3DTables.Parse, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DTableHeight, value => _view3DTableHeight = value, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DTableFront, value => _view3DTableFront = value, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DFullResolution, value => _view3DFullResolution = value, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DFraming, value => {
            _view3DFraming = value;
            DirtyTileVisibility();
        }, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DShadows, value => _view3DShadows = value, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DFog, value => _view3DFog = value, true);
        _configurationManager.OnValueChanged(OpenDreamCVars.View3DOpenTurfs, ParseView3DOpenTurfs, true);
        InitRelief3D();
    }

    /// <summary>
    /// Sets up this frame's camera, looking at the middle of the view. The camera turns to follow
    /// <paramref name="eye"/>, the player's mob, if opendream.view3d_follow is on.
    /// </summary>
    private void SetupView3D(Box2 worldAABB, Vector2i eyeTile, EntityUid eye) {
        View3DActive = _view3DEnabled && !_entityManager.System<ClientVerbSystem>().IsInLobby();
        _view3DTexts.Clear();
        _view3DDoorTiles.Clear();
        _view3DFenceEdges.Clear();
        _view3DOpaqueCardTiles.Clear();
        _view3DBoxTiles.Clear();
        _view3DWindowTiles.Clear();
        _view3DGratingTiles.Clear();
        _view3DTableTiles.Clear();
        _view3DBedTiles.Clear();
        _view3DUsedBeds.Clear();
        BeginRelief3D();
        _view3DHalfTiles.Clear();
        _view3DLitTiles.Clear();
        _view3DFogTiles.Clear();
        _view3DWallTurfs.Clear();
        (_view3DFilledTiles, _view3DFilledTilesLast) = (_view3DFilledTilesLast, _view3DFilledTiles);
        _view3DFilledTiles.Clear();
        (_view3DMachineTiles, _view3DMachineTilesLast) = (_view3DMachineTilesLast, _view3DMachineTiles);
        _view3DMachineTiles.Clear();
        (_view3DCurtainTiles, _view3DCurtainTilesLast) = (_view3DCurtainTilesLast, _view3DCurtainTiles);
        _view3DCurtainTiles.Clear();
        (_modelFacings, _modelFacingsLast) = (_modelFacingsLast, _modelFacings);
        _modelFacings.Clear();
        if (_icon3DReloads != _dreamResources.Icon3DReloads) {
            _icon3DReloads = _dreamResources.Icon3DReloads;
            _icon3D.Clear();
        }

        if (!View3DActive) {
            _tileViewRange = _interfaceManager.View;
            _view3DYawSet = false;
            if (_world3DPlane != null) {
                _world3DPlane.Dispose();
                _world3DPlane = null;
            }

            return;
        }

        if (_view3DFollow && _spriteQuery.TryGetComponent(eye, out var eyeSprite) &&
            eyeSprite.Icon.Appearance?.Direction is { } facing && HeadingOf(facing) is { } heading &&
            heading != _view3DHeading) {
            // Kept in the cvar, so the camera stays put when following stops
            _configurationManager.SetCVar(OpenDreamCVars.View3DHeading, heading);
        }

        var targetYaw = (((_view3DHeading % 4) + 4) % 4) * MathF.PI / 2;
        if (!_view3DYawSet) {
            _view3DYaw = targetYaw;
            _view3DYawSet = true;
        } else {
            var turn = WrapAngle(targetYaw - _view3DYaw);
            var share = 1f - MathF.Exp(-View3DTurnRate * (float)_gameTiming.RealFrameTime.TotalSeconds);
            _view3DYaw = MathF.Abs(turn) < 0.001f ? targetYaw : WrapAngle(_view3DYaw + turn * share);
        }

        _view3DQuarter = ((int)MathF.Round(_view3DYaw / (MathF.PI / 2)) % 4 + 4) % 4;

        var tilt = MathHelper.DegreesToRadians(Math.Clamp(_view3DTilt, 0f, 75f));
        _camSin = MathF.Sin(tilt);
        _camCos = MathF.Cos(tilt);
        _camDistance = Math.Max(2f, _view3DDistance);
        _camForward = new Vector2(MathF.Sin(_view3DYaw), MathF.Cos(_view3DYaw));
        _camRight = new Vector2(_camForward.Y, -_camForward.X);
        _camWorldAABB = worldAABB;
        _camScreen = worldAABB.Center;
        _camPos = new Vector3(0, 0, _camDistance * _camCos);

        // The player stands ahead of what the camera looks at by however far the ground shown at its height on the screen is
        var framing = Math.Clamp(_view3DFraming, 0.1f, 0.9f) - 0.5f;
        var lead = View3DGroundOffset(new Vector2(0, framing * worldAABB.Height))?.Y ?? 0;
        _camTarget = worldAABB.Center - _camForward * lead;
        var camGround = _camTarget - _camForward * (_camDistance * _camSin);
        _camPos = new Vector3(camGround.X, camGround.Y, _camDistance * _camCos);
        _view3DEyeTile = eyeTile;
        _tileViewRange = View3DTileRange(worldAABB, lead);
    }

    /// <summary>
    /// The heading (0 north, 1 east, 2 south, 3 west) that looks the way a direction points, if it's a cardinal one
    /// </summary>
    private static int? HeadingOf(AtomDirection direction) {
        return direction switch {
            AtomDirection.North => 0,
            AtomDirection.East => 1,
            AtomDirection.South => 2,
            AtomDirection.West => 3,
            _ => null
        };
    }

    /// <summary>
    /// The same angle, between -π and π
    /// </summary>
    private static float WrapAngle(float angle) {
        angle %= MathF.Tau;
        if (angle > MathF.PI)
            angle -= MathF.Tau;
        else if (angle < -MathF.PI)
            angle += MathF.Tau;

        return angle;
    }

    /// <summary>
    /// The tiles the camera can see: far more ahead of it than the 2D view, where the ground recedes. The same whichever
    /// way the camera looks, so turning it doesn't redo the tile visibility every frame.
    /// </summary>
    /// <param name="worldAABB">The 2D view</param>
    /// <param name="lead">How far ahead of what the camera looks at the player stands, in tiles</param>
    private ViewRange View3DTileRange(Box2 worldAABB, float lead) {
        var view = _interfaceManager.View;
        float reach = Math.Max(view.CenterX, view.CenterY);
        var half = worldAABB.Size / 2;

        for (var i = 0; i < 4; i++) {
            var corner = new Vector2((i & 1) == 0 ? -half.X : half.X, (i & 2) == 0 ? -half.Y : half.Y);
            var ground = View3DGroundOffset(corner);
            if (ground == null) { // Looking above the horizon
                reach = View3DMaxRange;
                break;
            }

            reach = Math.Max(reach, Math.Max(Math.Abs(ground.Value.X), Math.Abs(ground.Value.Y - lead)));
        }

        // The tops of walls past the far edge still show
        var range = Math.Clamp((int)MathF.Ceiling(reach) + 2, Math.Max(view.CenterX, view.CenterY), View3DMaxRange);
        return new ViewRange(range * 2 + 1, range * 2 + 1);
    }

    /// <summary>
    /// Where a point in the 3D world shows up in the 2D view
    /// </summary>
    /// <param name="point">The point: its map coordinates, and its height above the ground in tiles</param>
    /// <param name="projected">Where it shows up, in the 2D view's map coordinates</param>
    /// <param name="scale">How much bigger things are there than in the 2D view</param>
    /// <returns>False if the point is behind the camera</returns>
    private bool Project3D(Vector3 point, out Vector2 projected, out float scale) {
        var d = point - _camPos;
        var ahead = d.X * _camForward.X + d.Y * _camForward.Y;
        var side = d.X * _camRight.X + d.Y * _camRight.Y;
        var depth = ahead * _camSin - d.Z * _camCos;
        if (depth < 0.05f) {
            projected = default;
            scale = 0;
            return false;
        }

        scale = _camDistance / depth;
        projected = _camScreen + new Vector2(side, ahead * _camCos + d.Z * _camSin) * scale;
        return true;
    }

    /// <summary>
    /// Where the line of sight through a point of the screen meets the ground, relative to what the camera looks at
    /// </summary>
    /// <param name="screenOffset">The point, in tiles from the middle of the view</param>
    /// <returns>Tiles to the camera's right and ahead of it, or null if that line of sight never meets the ground</returns>
    private Vector2? View3DGroundOffset(Vector2 screenOffset) {
        var a = screenOffset.X / _camDistance;
        var b = screenOffset.Y / _camDistance;
        var direction = new Vector3(a, b * _camCos + _camSin, b * _camSin - _camCos); // Right, ahead, up
        if (direction.Z > -0.01f)
            return null;

        var distance = -_camPos.Z / direction.Z;
        return new Vector2(direction.X * distance, direction.Y * distance - _camDistance * _camSin);
    }

    /// <summary>
    /// The point on the ground shown at a point of the view
    /// </summary>
    /// <param name="viewPosition">The point, in the 2D view's map coordinates</param>
    /// <returns>Null if the 3D view is off, or the point shows no ground</returns>
    public Vector2? View3DScreenToGround(Vector2 viewPosition) {
        if (!View3DActive)
            return null;

        var ground = View3DGroundOffset(viewPosition - _camScreen);
        return ground == null ? null : _camTarget + _camRight * ground.Value.X + _camForward * ground.Value.Y;
    }

    /// <summary>
    /// The point of a sprite's 2D drawing that shows at a point of the view
    /// </summary>
    /// <param name="sprite">The sprite, as this frame drew it</param>
    /// <param name="viewPosition">The point, in the 2D view's map coordinates</param>
    public Vector2 View3DUnproject(RendererMetaData sprite, Vector2 viewPosition) {
        if (!View3DActive || sprite.Kind3D == View3DKind.None)
            return viewPosition;

        // A hung card is near enough to facing the camera for working out where on it was clicked
        if (sprite.Kind3D is View3DKind.Upright or View3DKind.Mounted) {
            if (!Project3D(Foot3D(sprite), out var foot, out var scale))
                return viewPosition;

            return sprite.Anchor2D + (viewPosition - foot) / scale;
        }

        var ground = View3DScreenToGround(viewPosition);
        if (ground != null && sprite.Kind3D == View3DKind.Lying) {
            // Up at the bed's top, turned back from how the bed faces
            var onBed = Vector2.Lerp(ground.Value, new Vector2(_camPos.X, _camPos.Y), sprite.Lift3D / _camPos.Z);
            var middle = sprite.ModelOrigin + sprite.ModelPivot;

            return middle + TurnClockwise(onBed - middle, 4 - sprite.ModelFacing) - sprite.LyingShift;
        }

        if (ground != null && sprite.Box3D == View3DBox.Table) {
            // Up at the table's top, which shows the rows of its sprite above its front edge
            var top = Vector2.Lerp(ground.Value, new Vector2(_camPos.X, _camPos.Y), _view3DTableHeight / _camPos.Z);
            var onTop = Vector2.Clamp(top - sprite.AtomBase, Vector2.Zero, new Vector2(0.99f));
            var front = _view3DTableFront / (float)IconSize;

            return sprite.AtomBase + onTop with { Y = front + onTop.Y * (1 - front) };
        }

        return ground ?? viewPosition;
    }

    /// <summary>
    /// Finds the lighting plane, so the map atoms on it can be laid on the ground. It's above the player's mob, or the
    /// mob wouldn't be lit: lower planes that multiply (vgstation13's space parallax) only darken what's under the map.
    /// </summary>
    private void FindView3DLightingPlane(EntityUid eye) {
        _view3DLightingPlane = int.MaxValue;

        var above = int.MinValue;
        if (_spriteQuery.TryGetComponent(eye, out var eyeSprite) && eyeSprite.Icon.Appearance is { } eyeAppearance)
            above = ResolvePlane(eyeAppearance.Plane);

        foreach (var uid in _screenOverlaySystem.ScreenObjects) {
            if (!_spriteQuery.TryGetComponent(uid, out var sprite))
                continue;

            var appearance = sprite.Icon.Appearance;
            if (appearance == null || (appearance.AppearanceFlags & AppearanceFlags.PlaneMaster) == 0 ||
                appearance.BlendMode != BlendMode.Multiply)
                continue;

            var plane = ResolvePlane(appearance.Plane);
            if (plane > above)
                _view3DLightingPlane = Math.Min(_view3DLightingPlane, plane);
        }
    }

    /// <summary>
    /// A plane with FLOAT_PLANE taken off, as it is for anything without a parent
    /// </summary>
    private static int ResolvePlane(int plane) {
        return plane < -10000 ? plane + 32767 : plane;
    }

    /// <summary>
    /// Decides how a map atom's sprites are drawn in 3D
    /// </summary>
    /// <param name="firstSprite">The atom's first sprite in the sprite list. Its sprites run to the end of the list, the
    /// last being the atom's own.</param>
    /// <param name="atomBase">The bottom-left corner of the atom's tile, in map coordinates</param>
    /// <param name="tile">The atom's grid tile</param>
    /// <param name="isTurf">The atom is a turf</param>
    /// <param name="opaque">The atom's opacity is set</param>
    /// <param name="outOfSight">The atom's tile isn't drawn, but the player's sight flags let them see the atom anyway</param>
    private void Classify3D(int firstSprite, Vector2 atomBase, Vector2i tile, bool isTurf, bool opaque, bool outOfSight = false) {
        var count = _spriteContainer.Count;
        if (!View3DActive || firstSprite >= count)
            return;

        var atom = _spriteContainer[count - 1];
        List<Icon3DResource.Part>? model = null;
        var panel = default(Box2);
        (Vector2, float)? glass = null;
        View3DKind kind;
        var movingDoor = IsMovingDoor3D(atom);
        var isCurtain = !isTurf && _view3DCurtains.Matches(atom);
        var isWall = isTurf && (opaque || _view3DClearWalls.Matches(atom));
        var onWall = false;
        if (atom.Plane == _view3DLightingPlane)
            kind = View3DKind.Light;
        else if ((isTurf || !_view3DWallTurfs.Contains(tile)) && (model = FindIcon3D(atom)) != null) // A wall would hide it
            kind = View3DKind.Model; // Even above the lighting (vgstation13's solar panels in the sun)
        else if (atom.Plane > _view3DLightingPlane)
            kind = View3DKind.Light;
        else if (isCurtain)
            kind = View3DKind.Grating; // Even if it's opaque
        else if (!isTurf && _view3DFences.Matches(atom))
            kind = View3DKind.Fence;
        else if (isWall || (!isTurf && opaque && IsOpaqueBox3D(atom)) ||
                 ((movingDoor || _view3DBoxes.Matches(atom)) && !_view3DCards.Matches(atom) && !HangsOnWall3D(atom, atomBase, tile)))
            kind = isTurf || !FindEdgePanel3D(atom, opaque, out panel, out glass) ? View3DKind.Block :
                IsOpen3D(atom) ? View3DKind.Flat : View3DKind.Panel;
        else if (_view3DGratings.Matches(atom))
            kind = View3DKind.Grating;
        else if (isTurf)
            kind = View3DKind.Flat;
        else if (LiesFlat3D(atom.Plane, atom.Layer) || _view3DLyingFlat.Matches(atom)) {
            onWall = IsOnWall3D(atom, atomBase, tile);
            kind = onWall ? View3DKind.Block : View3DKind.Flat;
        } else if (IsOnItsSide3D(atom.TransformToApply))
            kind = View3DKind.Flat;
        else
            kind = View3DKind.Upright;

        if (isTurf) {
            _view3DTurfPlanes[tile] = atom.Plane;
            if (isWall)
                _view3DWallTurfs.Add(tile);
        } else if (opaque && kind != View3DKind.Block) {
            _view3DOpaqueCardTiles.Add(tile);
        }

        var isTable = kind == View3DKind.Upright && _view3DTables.Matches(atom);
        if (_sight3DActive && !isTurf) {
            var partOfRoom = isTable || kind is View3DKind.Block or View3DKind.Panel or View3DKind.Grating or View3DKind.Fence;
            if (IsCutBySight3D(atom, kind) && !IsOpaqueTile3D(tile) && !IsInSight3D(atomBase, tile, partOfRoom)) {
                _spriteContainer.RemoveRange(firstSprite, count - firstSprite);
                return;
            }

            if (kind == View3DKind.Flat && !atom.ShadowMasked && !_sight3DSeesTurfs)
                atom.Seen3D = View3DSeen.Shade;
        }

        // Seeing the walls too, there's nothing to make up for
        if (outOfSight && !_sight3DSeesTurfs && kind != View3DKind.Light)
            atom.Seen3D = View3DSeen.Walls;

        var boxy = false;
        if (kind == View3DKind.Flat && !isTurf && HasRelief3D(atom, tile, out boxy))
            kind = View3DKind.Relief;

        var box = View3DBox.Wall;
        var halfCorner = AtomDirection.None;
        if (isTable) {
            kind = View3DKind.Block;
            box = atom.MainIcon?.IconState?.Contains("door", StringComparison.Ordinal) == true ? View3DBox.Flap : View3DBox.Table;
        } else if (kind == View3DKind.Block && (movingDoor || _view3DDoors.Matches(atom))) {
            box = View3DBox.Door;
        } else if (onWall && _view3DHalfTiles.TryGetValue(tile, out halfCorner)) {
            box = View3DBox.Half;
        } else if (kind == View3DKind.Block && atom.MainIcon is { DMI: { } dmi } icon &&
                   dmi.GetHalfCorner(icon.IconState, icon.Direction) is { } corner) {
            box = View3DBox.Half;
            halfCorner = corner;
            _view3DHalfTiles[tile] = corner;
        }

        var windowHigh = atom.Plane == _view3DUprightPlane && atom.Layer >= _view3DWindowLayer;
        var footprint = default(Box2);
        if (isTable) {
            footprint = box == View3DBox.Flap ? FlapFootprint3D(atom) : TableFootprint3D(atom);
            _view3DTableTiles[tile] = atom;
        } else if (kind == View3DKind.Block) {
            _view3DBoxTiles.Add(tile);
            if (windowHigh && !opaque)
                _view3DWindowTiles.Add(tile);
            if (box == View3DBox.Door) {
                _view3DDoorTiles[tile] = atom;

                var doorSize = atom.MainIcon?.DMI?.IconSize ?? new Vector2i(IconSize, IconSize);
                for (var i = 1; i < doorSize.X / IconSize; i++)
                    _view3DBoxTiles.Add(tile + (IsWideEastWest3D(atom, doorSize.Y) ? new Vector2i(i, 0) : new Vector2i(0, i)));
            } else {
                _view3DFilledTiles.Add(tile);
            }
        } else if (isCurtain) {
            _view3DCurtainTiles.Add(tile);
        } else if (kind == View3DKind.Grating) {
            _view3DGratingTiles.Add(tile);
            _view3DFilledTiles.Add(tile); // Windows are often panes around a grille
        } else if (kind == View3DKind.Light && atom.Plane == _view3DLightingPlane) {
            _view3DLitTiles[tile] = atom;
        }

        // A card stands half a tile north of its sprite's bottom edge: on its tile's middle, unless its pixel offset
        // moves it. Its overlays stand with it.
        var iconWidth = atom.MainIcon?.DMI?.IconSize.X ?? IconSize;
        var anchor = atom.Position with { X = atom.Position.X + iconWidth / (2f * IconSize) };
        var ground = kind switch {
            View3DKind.Upright => anchor + new Vector2(0, 0.5f),
            View3DKind.Panel => panel.Center,
            _ => atomBase + new Vector2(0.5f)
        };

        var isCloud = kind == View3DKind.Upright && IsCentred3D(atom, atomBase);
        if (kind == View3DKind.Upright && !isCloud && !outOfSight && IsOnHiddenWall3D(ground - atomBase, tile)) {
            _spriteContainer.RemoveRange(firstSprite, count - firstSprite);
            return;
        }

        if (isCloud) {
            anchor = atomBase + new Vector2(0.5f, 0);
            ground = atomBase + new Vector2(0.5f);
        } else if (kind == View3DKind.Fence) {
            var facing = ModelFacingOf(atom.MainIcon?.Direction ?? AtomDirection.South);

            ground += (Vector2)FacingStep(facing) * (0.5f - View3DFenceThickness / 2);
            _view3DFenceEdges.Add((tile, facing));
        }

        for (var i = firstSprite; i < count; i++) {
            var sprite = _spriteContainer[i];

            sprite.Kind3D = !string.IsNullOrWhiteSpace(sprite.Maptext) && sprite.MaptextSize?.X > IconSize ? View3DKind.Text : kind;
            sprite.Box3D = box;
            sprite.HalfCorner3D = halfCorner;
            sprite.ModelFootprint = footprint;
            sprite.AtomBase = atomBase;
            sprite.AtomTile = tile;
            sprite.Atom3D = atom;
            sprite.Anchor2D = anchor;
            sprite.Ground3D = ground;
            sprite.HangsOnWindow = windowHigh;
            sprite.PanelFootprint = panel;
            sprite.PanelGlass = sprite == atom ? glass : null;
            sprite.Seen3D = atom.Seen3D;
            sprite.ReliefBoxy3D = boxy;
            if (box == View3DBox.Door && sprite.MainIcon is { } doorIcon)
                sprite.Heading3D = DoorHeading3D(doorIcon);
            else if (kind == View3DKind.Fence) // As it's drawn facing south: the only way it's drawn from the front
                sprite.Heading3D = ModelFacingOf(sprite.MainIcon?.Direction ?? AtomDirection.South);
        }

        if (model != null)
            SetupModel3D(firstSprite, atom, model);
        else if (kind == View3DKind.Upright && !isCloud)
            SetupShadow3D(atom, hasOverlays: count - firstSprite > 1 || atom.KeepTogetherGroup != null);
    }

    /// <summary>
    /// The boxes a sprite's 3D textures make, if it has any for its icon state
    /// </summary>
    private List<Icon3DResource.Part>? FindIcon3D(RendererMetaData sprite) {
        return sprite.MainIcon is { DMI: { } dmi } icon ? FindIcon3D(dmi, icon.IconState) : null;
    }

    private List<Icon3DResource.Part>? FindIcon3D(DMIResource dmi, string? iconState) {
        if (!_icon3D.TryGetValue(dmi.Id, out var icon3D)) {
            // Asked for once per icon. It shows up as a box once they've loaded.
            var iconId = dmi.Id;

            _icon3D.Add(iconId, null);
            _dreamResources.LookupIcon3DAsync(iconId, icon3DId => {
                if (icon3DId != 0)
                    _dreamResources.LoadResourceAsync<Icon3DResource>(icon3DId, loaded => _icon3D[iconId] = loaded);
            });
        }

        return icon3D?.GetParts(iconState);
    }

    /// <summary>
    /// Works out where a model's boxes go, and how its sprites go on them
    /// </summary>
    private void SetupModel3D(int firstSprite, RendererMetaData atom, List<Icon3DResource.Part> model) {
        // A flick() plays on the model if its icon state has 3D textures too, otherwise the model stays as it is
        if (atom.Flick is { } flick && FindIcon3D(flick.Icon, flick.IconState) is { } flicked)
            model = flicked;
        else
            atom.Flick = null;

        var size = atom.MainIcon!.DMI!.IconSize;
        var width = size.X / (float)IconSize;
        var depth = Math.Min(width, size.Y / (float)IconSize);
        var footprint = model[0].Footprint;
        for (var i = 1; i < model.Count; i++)
            footprint = footprint.Union(model[i].Footprint);

        // An icon state drawn in one direction doesn't say which way it faces (vgstation13's machines are all left
        // facing south, whichever wall they stand against), so it faces away from the wall behind it
        var icon3D = _icon3D.GetValueOrDefault(atom.MainIcon.DMI.Id);
        int facing;
        if (_view3DCurtains.Matches(atom))
            facing = CurtainRunsNorthSouth3D(atom.AtomTile) ? 1 : 0;
        else if (atom.MainIcon.DMI.Description.GetStateOrDefault(atom.MainIcon.IconState)?.Directions.Count > 1)
            facing = ModelFacingOf(atom.MainIcon.Direction);
        else if (icon3D?.IsFixed(atom.MainIcon.IconState) == true)
            facing = 0;
        else
            facing = FindModelFacing3D(atom.ClickUid, atom.AtomTile);

        var pivot = new Vector2(width / 2, depth / 2);
        var origin = atom.Position;
        var center = ModelToGround(origin, pivot, facing, footprint.Center / IconSize);

        if (icon3D?.GetRest(atom.MainIcon.IconState) is { } rest) {
            atom.ModelRest = rest;
            _view3DBedTiles[atom.AtomTile] = atom;
        }

        for (var i = firstSprite; i < _spriteContainer.Count; i++) {
            var sprite = _spriteContainer[i];
            var isBase = sprite == atom;

            sprite.ModelParts = model;
            sprite.ModelBase = isBase;
            sprite.SpriteParts3D = isBase ? model : FindIcon3D(sprite);
            sprite.ModelOrigin = origin;
            sprite.ModelPivot = pivot;
            sprite.ModelFacing = facing;
            sprite.Ground3D = center;

            // Its 2D sprites are seen from in front, whichever way the box faces
            sprite.Heading3D = facing;
        }

        SetupHeld3D(firstSprite, atom);
    }

    /// <summary>
    /// The way a model's front faces for a dir, in quarter turns clockwise from south (0 south, 1 west, 2 north, 3 east).
    /// Also the heading of a camera looking straight at it. Diagonals face east or west, as BYOND draws them.
    /// </summary>
    private static int ModelFacingOf(AtomDirection direction) {
        if ((direction & AtomDirection.East) != 0)
            return 3;
        if ((direction & AtomDirection.West) != 0)
            return 1;

        return direction == AtomDirection.North ? 2 : 0;
    }

    private static readonly int[] FacingPreference = [0, 2, 1, 3]; // South, north, west, east

    /// <summary>
    /// The way a model faces if its dir doesn't say, as <see cref="ModelFacingOf"/>. Once it moves it keeps facing that way
    /// (a crate being pulled along a wall), unless that's into a wall.
    /// </summary>
    private int FindModelFacing3D(EntityUid uid, Vector2i tile) {
        var keep = _modelFacingsLast.TryGetValue(uid, out var last) && (last.Moved || last.Tile != tile) &&
                   !IsWall3D(tile + FacingStep(last.Facing));
        var facing = keep ? last.Facing : FaceAwayFromWalls3D(tile);

        if (!keep)
            _view3DMachineTiles.Add(tile);

        _modelFacings[uid] = (tile, facing, keep);
        return facing;
    }

    /// <summary>
    /// The way a model on this tile faces if nothing else says, as <see cref="ModelFacingOf"/>: away from a wall behind it,
    /// else away from a window, else towards open floor, south first. One in a corner faces the room rather than the next
    /// one along the wall.
    /// </summary>
    private int FaceAwayFromWalls3D(Vector2i tile) {
        for (var pass = 0; pass < 4; pass++) {
            var nextToMachine = pass >= 2; // Only if there's no other way
            var fromWindow = pass % 2 == 1;

            foreach (var facing in FacingPreference) {
                var ahead = FacingStep(facing);
                if (IsWallOrWindow(tile + ahead) || (!nextToMachine && _view3DMachineTilesLast.Contains(tile + ahead)))
                    continue;

                if (fromWindow ? IsWallOrWindow(tile - ahead) : IsWall3D(tile - ahead))
                    return facing;
            }
        }

        foreach (var facing in FacingPreference) {
            if (!IsWall3D(tile + FacingStep(facing)))
                return facing;
        }

        return 0;

        bool IsWallOrWindow(Vector2i other) => IsWall3D(other) || _view3DFilledTilesLast.Contains(other);
    }

    private bool CurtainRunsNorthSouth3D(Vector2i tile) {
        return SpriteJoins.RunsNorthSouth(tile, _view3DCurtainTilesLast.Contains,
            beside => IsWall3D(beside) || _view3DFilledTilesLast.Contains(beside));
    }

    private static Vector2i FacingStep(int facing) => facing switch {
        0 => new Vector2i(0, -1),
        1 => new Vector2i(-1, 0),
        2 => new Vector2i(0, 1),
        _ => new Vector2i(1, 0)
    };

    /// <summary>
    /// Where a point of a model's box is on the ground, in map coordinates
    /// </summary>
    /// <param name="origin">The bottom-left corner of the model's 2D drawing</param>
    /// <param name="pivot">The point it turns about, in the box's own coordinates</param>
    /// <param name="facing">Quarter turns clockwise from facing south</param>
    /// <param name="point">The point, in the box's own coordinates: tiles to the right and back from the front-left</param>
    private static Vector2 ModelToGround(Vector2 origin, Vector2 pivot, int facing, Vector2 point) {
        return origin + pivot + TurnClockwise(point - pivot, facing);
    }

    private static Vector2 ModelToGround(RendererMetaData sprite, Vector2 point) {
        return ModelToGround(sprite.ModelOrigin, sprite.ModelPivot, sprite.ModelFacing, point);
    }

    /// <summary>
    /// Turns a direction on the ground clockwise as seen from above, a quarter turn at a time
    /// </summary>
    private static Vector2 TurnClockwise(Vector2 direction, int quarterTurns) {
        for (var i = 0; i < quarterTurns; i++)
            direction = new Vector2(direction.Y, -direction.X);

        return direction;
    }

    /// <summary>
    /// The heading (0 north, 1 east, 2 south, 3 west) nearest a direction on the ground
    /// </summary>
    private static int HeadingOf(Vector2 direction) {
        if (MathF.Abs(direction.X) > MathF.Abs(direction.Y))
            return direction.X > 0 ? 1 : 3;

        return direction.Y >= 0 ? 0 : 2;
    }

    /// <summary>
    /// Finishes classifying the map's sprites once all of them are known, before they're sorted: lighting goes onto
    /// the boxes on its tile, cards that meet a box hang on it, and everything gets its distance from the camera.
    /// </summary>
    private void Resolve3D() {
        if (!View3DActive)
            return;

        foreach (var sprite in _spriteContainer) {
            switch (sprite.Kind3D) {
                case View3DKind.None:
                    LightPlayer3D(sprite);
                    continue;
                case View3DKind.Text:
                    sprite.Depth3D = Vector2.Dot(sprite.Ground3D, _camForward);
                    _view3DTexts.Add(sprite);
                    continue;
                case View3DKind.Light:
                    sprite.Kind3D = _view3DBoxTiles.Contains(sprite.AtomTile) ? View3DKind.BlockLight : View3DKind.Flat;
                    if (_view3DHalfTiles.TryGetValue(sprite.AtomTile, out var half)) {
                        sprite.Box3D = View3DBox.Half;
                        sprite.HalfCorner3D = half;
                    } else if (sprite.Kind3D == View3DKind.Flat && IsOpaqueTile3D(sprite.AtomTile) && _view3DCurtainTiles.Contains(sprite.AtomTile)) {
                        // What's behind a closed one isn't seen, so there's no lighting there for it to show
                        sprite.Kind3D = View3DKind.BlockLight;
                        sprite.Box3D = View3DBox.Curtain;
                    }

                    break;
                case View3DKind.Upright:
                    // A card shows the side of it the camera sees; hung on a wall, the side that faces out of the wall
                    MountOnBox3D(sprite);
                    if (sprite.Kind3D == View3DKind.Mounted) {
                        sprite.Heading3D = HeadingOf(-sprite.MountNormal);
                    } else {
                        sprite.Heading3D = _view3DQuarter;
                        CenterCard3D(sprite);
                    }

                    break;
            }

            sprite.Depth3D = Vector2.Dot(sprite.Ground3D, _camForward);
            sprite.Lateral3D = MathF.Abs(Vector2.Dot(sprite.Ground3D - _camTarget, _camRight));
            if (sprite.Atom3D is { } atom && _view3DCurtains.Matches(atom))
                sprite.Depth3D -= 0.001f; // In front of someone right on its middle, as in 2D
            else if (sprite is { Kind3D: View3DKind.Block, Box3D: View3DBox.Door })
                sprite.Depth3D -= 0.05f; // In front of what's in it: a counter with a shutter, and what's on that
            else if (sprite.Kind3D == View3DKind.Model)
                sprite.Depth3D += 0.001f; // Behind someone right on its middle: in a chair, seen from the side
            if (sprite.Kind3D is View3DKind.Upright or View3DKind.Model)
                StandOnTable3D(sprite);
            else if (sprite.Kind3D == View3DKind.Flat)
                LieOnBed3D(sprite);

            // Before or after everything that's seen normally, but still far to near
            if (sprite.Seen3D == View3DSeen.Shade)
                sprite.Depth3D += View3DSeenDepth;
            else if (sprite.Seen3D == View3DSeen.Walls)
                sprite.Depth3D -= View3DSeenDepth;

            if (sprite.Heading3D != 0 && sprite.KeepTogetherGroup != null) {
                foreach (var member in sprite.KeepTogetherGroup)
                    member.Heading3D = sprite.Heading3D;
            }
        }

        foreach (var bed in _view3DUsedBeds)
            AddRails3D(bed);

        PlaceTexts3D();
    }

    /// <summary>
    /// Puts the text floating over atoms right above where they show. Text over something nearer stays where it is, and
    /// what would overlap it moves up, out of the way.
    /// </summary>
    private void PlaceTexts3D() {
        var pixel = 1f / IconSize;

        _view3DPlacedTexts.Clear();
        _view3DTexts.Sort(NearTextFirst);
        foreach (var text in _view3DTexts) {
            var atom = text.Atom3D!;
            if (!Project3D(new Vector3(atom.Ground3D, atom.Lift3D + HeightOf3D(atom)), out var top, out _)) {
                text.TextShift3D = new Vector2(0, View3DSeenDepth); // Behind the camera
                continue;
            }

            // In 2D it's placed over the atom's icon
            var iconSize = (Vector2)(atom.MainIcon?.DMI?.IconSize ?? new Vector2i(IconSize, IconSize)) / IconSize;
            var shift = top - atom.Position - iconSize with { X = iconSize.X / 2 };

            // The lines are at the bottom of the text's box, in the middle
            var boxSize = MaptextBoxSize(text);
            var lineSize = (Vector2)_mapTextTextures.GetLineSize(text.Maptext!, boxSize, _interfaceManager.DefaultMap?.MapTextDefaults ?? default) / IconSize;
            var corner = text.Position + shift + new Vector2((boxSize.X * pixel - lineSize.X) / 2, 0);
            var placed = corner;
            if (_camWorldAABB.Contains(top)) {
                placed.X = Math.Clamp(placed.X, _camWorldAABB.Left, Math.Max(_camWorldAABB.Left, _camWorldAABB.Right - lineSize.X));
                placed.Y = Math.Min(placed.Y, _camWorldAABB.Top - lineSize.Y);
            }

            for (var i = 0; i < _view3DPlacedTexts.Count; i++) {
                var (otherAtom, other) = _view3DPlacedTexts[i];
                if (otherAtom == atom || placed.X >= other.Right || placed.X + lineSize.X <= other.Left ||
                    placed.Y >= other.Top || placed.Y + lineSize.Y <= other.Bottom)
                    continue;

                placed.Y = other.Top + pixel;
                i = -1; // It may be in the way of another one now. It only ever goes up, so this ends.
            }

            _view3DPlacedTexts.Add((atom, Box2.FromDimensions(placed, lineSize)));

            // On whole pixels, or some of them would be drawn wider than others
            shift += placed - corner;
            var fromCorner = (text.Position + shift - _camWorldAABB.BottomLeft) * IconSize;
            text.TextShift3D = shift + (new Vector2(MathF.Round(fromCorner.X), MathF.Round(fromCorner.Y)) - fromCorner) * pixel;
        }
    }

    /// <summary>
    /// How far an atom's top is above what it stands on, in tiles
    /// </summary>
    private float HeightOf3D(RendererMetaData atom) {
        switch (atom.Kind3D) {
            case View3DKind.Model when atom.ModelParts is { } parts:
                var top = 0f;
                foreach (var part in parts)
                    top = MathF.Max(top, part.Top);

                return top / IconSize;
            case View3DKind.Block:
                return atom.Box3D is View3DBox.Table or View3DBox.Flap ? _view3DTableHeight : _view3DWallHeight;
            case View3DKind.Panel or View3DKind.Grating:
                return _view3DWallHeight;
            case View3DKind.Fence:
                return 1;
            case View3DKind.Upright or View3DKind.Mounted:
                return (atom.MainIcon?.DMI?.IconSize.Y ?? IconSize) / (float)IconSize;
            default:
                return 0.5f;
        }
    }

    /// <summary>
    /// Stands a screen object up where the player does, if it lights them in the dark: it's on the lighting plane, over the
    /// middle of the view, and doesn't cover all of it. The player isn't drawn in the middle of the view in 3D.
    /// </summary>
    private void LightPlayer3D(RendererMetaData sprite) {
        if (!sprite.IsScreen || sprite.IsPlaneMaster || sprite.Plane != _view3DLightingPlane ||
            sprite.MainIcon?.DMI is not { } dmi || CoversView(sprite, dmi))
            return;

        var player = _camWorldAABB.Center;
        var offset = sprite.Position + dmi.IconSize / (2f * IconSize) - player;
        if (MathF.Abs(offset.X) > 0.5f || MathF.Abs(offset.Y) > 0.5f)
            return;

        sprite.Kind3D = View3DKind.Upright;
        sprite.Anchor2D = player - new Vector2(0, 0.5f);
        sprite.Ground3D = player;
    }

    /// <summary>
    /// Whether a screen object is as big as the view
    /// </summary>
    private bool CoversView(RendererMetaData sprite, DMIResource dmi) {
        var view = _interfaceManager.View;

        return MathF.Abs(sprite.TransformToApply.M11) * dmi.IconSize.X >= view.Width * IconSize &&
               MathF.Abs(sprite.TransformToApply.M22) * dmi.IconSize.Y >= view.Height * IconSize;
    }

    /// <summary>
    /// Turns a card about the middle of what's drawn on it, rather than the middle of its icon, so something drawn to one
    /// side (a candle at the end of a table) stays in place as the camera turns. Mobs are drawn in the middle, whatever
    /// they hold.
    /// </summary>
    private void CenterCard3D(RendererMetaData sprite) {
        if (sprite.Atom3D is not { MainIcon: { DMI: { } dmi } icon } atom || atom.Plane != _view3DUprightPlane ||
            !atom.TransformToApply.IsIdentity)
            return;

        var frame = new UIBox2i(Vector2i.Zero, dmi.IconSize);
        if (dmi.GetFilledPixels(icon.IconState, icon.Direction, frame) is not { } drawn ||
            dmi.GetFilledPixels(icon.IconState, View3DTurn.TurnDirection(icon.Direction, -_view3DQuarter), frame) is not { } shown)
            return;

        var shownOffset = (shown.Left + shown.Right - dmi.IconSize.X) / (2f * IconSize);

        sprite.Ground3D.X += (drawn.Left + drawn.Right - dmi.IconSize.X) / (2f * IconSize);
        sprite.Anchor2D.X += shownOffset;
        if (sprite == atom)
            sprite.ShadowFoot3D.X -= shownOffset;
    }

    /// <summary>
    /// The way to the wall that what's on a card is fixed to, if its sprite shows it on that edge of its tile or beyond:
    /// it's moved most of the way there by its pixel offset (an air alarm), or it's drawn on the edge its dir points to or
    /// away from (a light, a shower)
    /// </summary>
    private Vector2i FindWallDrawnOn3D(RendererMetaData sprite) {
        if (sprite.Atom3D is not { MainIcon: { DMI: { } dmi } icon } atom)
            return Vector2i.Zero;

        var offset = atom.Position - atom.AtomBase;
        if (MathF.Abs(offset.X) > 0.5f || MathF.Abs(offset.Y) > 0.5f) {
            if (dmi.GetFilledPixels(icon.IconState, icon.Direction, new UIBox2i(Vector2i.Zero, dmi.IconSize)) is not { } drawn)
                return Vector2i.Zero;

            var middle = offset + new Vector2(drawn.Left + drawn.Right, 2 * dmi.IconSize.Y - drawn.Top - drawn.Bottom) / (2f * IconSize);
            return new Vector2i(
                offset.X > 0.5f && middle.X > 1 ? 1 : offset.X < -0.5f && middle.X < 0 ? -1 : 0,
                offset.Y > 0.5f && middle.Y > 1 ? 1 : offset.Y < -0.5f && middle.Y < 0 ? -1 : 0);
        }

        return icon.Direction switch {
            AtomDirection.North => new Vector2i(0, 1),
            AtomDirection.South => new Vector2i(0, -1),
            AtomDirection.East => new Vector2i(1, 0),
            AtomDirection.West => new Vector2i(-1, 0),
            _ => Vector2i.Zero
        } * dmi.GetEdgeFaced(icon.IconState);
    }

    /// <summary>
    /// The way to the tile next to its own that a card's pixel offset moves it onto, if it does
    /// </summary>
    /// <param name="into">Where it stands, from its own tile's bottom-left corner</param>
    private static Vector2i MountStep3D(Vector2 into) {
        return new Vector2i(
            into.X > 1 + View3DMountDepth ? 1 : into.X < -View3DMountDepth ? -1 : 0,
            into.Y > 1 + View3DMountDepth ? 1 : into.Y < -View3DMountDepth ? -1 : 0);
    }

    /// <summary>
    /// Whether a card is moved onto a wall the player has no line of sight to. With nothing to hang on, it'd stand in the
    /// fog that covers the wall: a sign on the tile of an airlock, for the wall beside it.
    /// </summary>
    /// <param name="into">Where it stands, from its own tile's bottom-left corner</param>
    /// <param name="tile">Its own tile</param>
    private bool IsOnHiddenWall3D(Vector2 into, Vector2i tile) {
        var step = MountStep3D(into);

        return step != Vector2i.Zero && !_sight3DSeesTurfs && FindTile3D(tile + step) is { OpaqueTurf: true, Visibility: 0 };
    }

    /// <summary>
    /// Hangs a card on the side of a box if it stands in that box: pixel offset onto the wall next to it (an APC, a
    /// fire alarm), or on a wall's or window's own tile (a sign), where it goes on the side facing the camera. So does
    /// what's drawn on the edge of its tile next to the box (<see cref="FindWallDrawnOn3D"/>). What's on an airlock's tile
    /// but offset onto the wall beside it hangs as it would on the wall's own tile, rather than in the doorway.
    /// </summary>
    private void MountOnBox3D(RendererMetaData sprite) {
        var ground = sprite.Ground3D;
        var corner = sprite.AtomBase;
        var into = ground - corner;

        // What a door is drawn over in 2D is in the door, instead of on it
        if (into is { X: >= 0 and <= 1, Y: >= 0 and <= 1 } && sprite.Atom3D is { } atom &&
            _view3DDoorTiles.TryGetValue(sprite.AtomTile, out var door) &&
            (atom.Plane < door.Plane || (atom.Plane == door.Plane && atom.Layer < door.Layer)))
            return;

        var step = MountStep3D(into);
        if (step == Vector2i.Zero && !IsSolidTile3D(sprite.AtomTile)) {
            step = FindWallDrawnOn3D(sprite);
            if (!_view3DBoxTiles.Contains(sprite.AtomTile + step) && !_view3DGratingTiles.Contains(sprite.AtomTile + step))
                step = Vector2i.Zero;
        }

        var hung = sprite.AtomTile;
        if (step != Vector2i.Zero && _view3DDoorTiles.ContainsKey(hung) && IsWall3D(hung + step)) {
            hung += step;
            corner += step;
            step = Vector2i.Zero;
        }

        Vector2 normal; // Out of the box's side, towards where the card hangs
        if (step != Vector2i.Zero) {
            if (!_view3DBoxTiles.Contains(sprite.AtomTile + step) && !_view3DGratingTiles.Contains(sprite.AtomTile + step))
                return;

            // Hang it on the side it went in through the most
            var overX = step.X > 0 ? into.X - 1 : -into.X;
            var overY = step.Y > 0 ? into.Y - 1 : -into.Y;
            if (step.X != 0 && (step.Y == 0 || overX >= overY)) {
                normal = new Vector2(-step.X, 0);
                ground.X = step.X > 0 ? corner.X + 1 - View3DMountGap : corner.X + View3DMountGap;
            } else {
                normal = new Vector2(0, -step.Y);
                ground.Y = step.Y > 0 ? corner.Y + 1 - View3DMountGap : corner.Y + View3DMountGap;
            }
        } else if (IsSolidTile3D(hung) || (sprite.HangsOnWindow &&
                   (_view3DWindowTiles.Contains(hung) || _view3DGratingTiles.Contains(hung)))) {
            // On a wall's own tile: on the side its dir points out of (a camera, a sign), so it stays put as the
            // camera turns, else on the side facing the camera
            var outward = sprite.MainIcon?.Direction switch {
                AtomDirection.North => new Vector2i(0, 1),
                AtomDirection.South => new Vector2i(0, -1),
                AtomDirection.East => new Vector2i(1, 0),
                AtomDirection.West => new Vector2i(-1, 0),
                _ => Vector2i.Zero
            };

            if (outward != Vector2i.Zero && !IsSolidTile3D(hung + outward) && !_view3DBoxTiles.Contains(hung + outward)) {
                normal = outward;
                if (outward.X != 0)
                    ground.X = outward.X > 0 ? corner.X + 1 + View3DMountGap : corner.X - View3DMountGap;
                else
                    ground.Y = outward.Y > 0 ? corner.Y + 1 + View3DMountGap : corner.Y - View3DMountGap;
            } else if (MathF.Abs(_camForward.X) > MathF.Abs(_camForward.Y)) {
                normal = new Vector2(-MathF.Sign(_camForward.X), 0);
                ground.X = _camForward.X > 0 ? corner.X - View3DMountGap : corner.X + 1 + View3DMountGap;
            } else {
                normal = new Vector2(0, -MathF.Sign(_camForward.Y));
                ground.Y = _camForward.Y > 0 ? corner.Y - View3DMountGap : corner.Y + 1 + View3DMountGap;
            }
        } else {
            return;
        }

        sprite.Kind3D = View3DKind.Mounted;
        sprite.Ground3D = ground;
        sprite.MountNormal = normal;
    }

    /// <summary>
    /// Whether an atom's sprite only fills a strip along one edge of its icon, no deeper than a third of it and at least
    /// half as long as that edge: a side window, a border firelock
    /// </summary>
    /// <param name="atom">The atom's own sprite</param>
    /// <param name="onlyFull">Leave out the rows of the strip that don't go all the way along it: the struts of a
    /// barricade</param>
    /// <param name="footprint">The strip, in map coordinates</param>
    /// <param name="glass">If it's see-through, see <see cref="RendererMetaData.PanelGlass"/></param>
    private bool FindEdgePanel3D(RendererMetaData atom, bool onlyFull, out Box2 footprint, out (Vector2 Point, float Fade)? glass) {
        footprint = default;
        glass = null;
        if (atom.MainIcon is not { DMI: { } dmi } icon)
            return false;

        var frames = dmi.GetState(icon.IconState)?.GetFrames(icon.Direction);
        if (frames is not { Length: > 0 } || dmi.GetFrameShape(frames[0]) is not { } shape)
            return false;

        var size = dmi.IconSize;
        var bounds = shape.Bounds;
        var onEdge = bounds.Width * 2 >= size.X && (bounds.Top * 3 >= size.Y * 2 || bounds.Bottom * 3 <= size.Y) ||
                     bounds.Height * 2 >= size.Y && (bounds.Left * 3 >= size.X * 2 || bounds.Right * 3 <= size.X);
        if (!onEdge)
            return false;
        if (onlyFull)
            bounds = OnlyFullRows(bounds);

        footprint = new Box2(PixelToMap(bounds.Left, bounds.Bottom), PixelToMap(bounds.Right, bounds.Top));
        if (shape.Glass is { } pixel)
            glass = (PixelToMap(pixel.X + 0.5f, pixel.Y + 0.5f), MathF.Min(1, View3DGlassAlpha / shape.GlassAlpha));

        return true;

        // Pixels count down from the icon's top, and map coordinates go up
        Vector2 PixelToMap(float x, float y) => atom.Position + new Vector2(x, size.Y - y) / IconSize;

        UIBox2i OnlyFullRows(UIBox2i strip) {
            if (strip.Width >= strip.Height) {
                while (strip is { Height: > 1, Top: > 0 } && !IsFull(strip with { Bottom = strip.Top + 1 }))
                    strip.Top++;
                while (strip.Height > 1 && strip.Bottom < size.Y && !IsFull(strip with { Top = strip.Bottom - 1 }))
                    strip.Bottom--;
            } else {
                while (strip is { Width: > 1, Left: > 0 } && !IsFull(strip with { Right = strip.Left + 1 }))
                    strip.Left++;
                while (strip.Width > 1 && strip.Right < size.X && !IsFull(strip with { Left = strip.Right - 1 }))
                    strip.Right--;
            }

            return strip;
        }

        bool IsFull(UIBox2i row) => dmi.GetFilledPixels(icon.IconState, icon.Direction, row) == row;
    }

    /// <summary>
    /// Whether something opaque that isn't a turf is a box: not a mob or what's drawn with them (a mech), nor bigger than
    /// its tile both ways (smoke), nor picked by opendream.view3d_cards
    /// </summary>
    private bool IsOpaqueBox3D(RendererMetaData atom) {
        if (_view3DBoxes.Matches(atom) || _view3DDoors.Matches(atom))
            return true;

        return atom.Plane <= _view3DUprightPlane && !IsBig3D(atom) && !_view3DCards.Matches(atom);
    }

    private bool IsBig3D(RendererMetaData atom) {
        return atom.MainIcon?.DMI?.IconSize is { } size && size.X > IconSize && size.Y > IconSize;
    }

    /// <summary>
    /// Whether an atom is drawn over the tiles all around its own: smoke, an explosion. Its middle is right above the middle
    /// of its tile, instead of its bottom edge standing on the ground.
    /// </summary>
    private bool IsCentred3D(RendererMetaData atom, Vector2 atomBase) {
        if (!IsBig3D(atom))
            return false;

        var middle = atom.Position + (Vector2)atom.MainIcon!.DMI!.IconSize / (2f * IconSize) - atomBase - new Vector2(0.5f);
        return MathF.Abs(middle.X) < 0.25f && MathF.Abs(middle.Y) < 0.25f;
    }

    /// <summary>
    /// Whether a panel is an open door, going by its icon state. Only its track is left, which lies on the floor.
    /// </summary>
    private static bool IsOpen3D(RendererMetaData atom) {
        return atom.MainIcon?.IconState?.Contains("open", StringComparison.OrdinalIgnoreCase) ?? false;
    }

    /// <summary>
    /// Whether an atom is a door sliding open or closed, going by the name of the flick() it's playing. It may already be on
    /// the layer of an open one, which lies on the floor.
    /// </summary>
    private static bool IsMovingDoor3D(RendererMetaData atom) {
        return atom.Flick?.IconState is { } state && state.Contains("door", StringComparison.Ordinal) &&
               (state.Contains("opening", StringComparison.Ordinal) || state.Contains("closing", StringComparison.Ordinal));
    }

    /// <summary>
    /// Whether people go through a door from north to south, rather than from east to west: it stands between what's on
    /// the other two sides of it
    /// </summary>
    private bool PassesNorthSouth3D(Vector2i tile) {
        return BarrierAt(1, 0) + BarrierAt(-1, 0) >= BarrierAt(0, 1) + BarrierAt(0, -1);

        int BarrierAt(int x, int y) {
            var beside = tile + new Vector2i(x, y);
            if (IsWall3D(beside))
                return 3;

            // Other doors count the least, as there may be one after another
            return _view3DFilledTiles.Contains(beside) ? 2 : _view3DBoxTiles.Contains(beside) ? 1 : 0;
        }
    }

    /// <summary>
    /// Whether a door several tiles wide goes from west to east. It does unless its icon has room for one going north and
    /// that's its dir.
    /// </summary>
    private bool IsWideEastWest3D(RendererMetaData? door, float iconHeight) {
        return iconHeight <= IconSize || door?.MainIcon?.Direction is not (AtomDirection.North or AtomDirection.South);
    }

    /// <summary>
    /// Whether the side of a box towards the next tile is hidden by a box there. A wall's isn't by a see-through box, and
    /// none is by the open half of a half wall. Fog as high as a wall hides any.
    /// </summary>
    private bool IsSideHidden3D(Vector2i tile, Vector2i next) {
        if (_view3DFogTiles.Contains(next) || IsFogAgainst3D(tile, next))
            return true;
        if (!_view3DBoxTiles.Contains(next) || (!IsOpaqueTile3D(next) && IsOpaqueTile3D(tile)))
            return false;

        if (!_view3DHalfTiles.TryGetValue(next, out var half))
            return true;

        var towards = (tile - next) switch {
            { X: > 0 } => AtomDirection.East,
            { X: < 0 } => AtomDirection.West,
            { Y: > 0 } => AtomDirection.North,
            _ => AtomDirection.South
        };

        return (half & towards) != 0;
    }

    /// <summary>
    /// The map atoms a cvar picks, separated by commas: "plane:layer" matches an atom's plane and layer, or
    /// "plane:lowest-highest" a range of layers, "!name" leaves out atoms with that in their name, and anything else is
    /// looked for in their name. With ":state" after it, only those with that in their icon state, and with ":!state" those
    /// without it.
    /// </summary>
    private sealed class View3DAtomRules {
        private readonly List<(int Plane, float Lowest, float Highest, string? IconState)> _layers = new();
        private readonly List<(string Name, string? IconState)> _names = new(), _leftOut = new();

        public void Parse(string rules) {
            _layers.Clear();
            _names.Clear();
            _leftOut.Clear();

            foreach (var rule in rules.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
                var parts = rule.Split(':');
                var layers = parts.Length > 1 ? parts[1] : string.Empty;
                var dash = layers.Length > 1 ? layers.IndexOf('-', 1) : -1; // Not a minus sign
                if (parts.Length is 2 or 3 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var plane) &&
                    float.TryParse(dash == -1 ? layers : layers[..dash], NumberStyles.Float, CultureInfo.InvariantCulture, out var lowest) &&
                    float.TryParse(layers[(dash + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var highest))
                    _layers.Add((plane, lowest, highest, parts.Length == 3 ? parts[2] : null));
                else if (rule.Length > 1 && rule[0] == '!')
                    _leftOut.Add((parts[0][1..], parts.Length > 1 ? parts[1] : null));
                else
                    _names.Add((parts[0], parts.Length > 1 ? parts[1] : null));
            }
        }

        public bool Matches(RendererMetaData atom) {
            var picked = false;
            foreach (var (plane, lowest, highest, iconState) in _layers) {
                picked |= atom.Plane == plane && atom.Layer > lowest - 0.0001f && atom.Layer < highest + 0.0001f &&
                          HasIconState(atom, iconState);
            }

            if (!picked && _names.Count == 0)
                return false;

            return (picked || IsNamed(atom, _names)) && !IsNamed(atom, _leftOut);
        }

        private static bool IsNamed(RendererMetaData atom, List<(string Name, string? IconState)> rules) {
            if (atom.MainIcon?.Appearance?.Name is not { } name)
                return false;

            foreach (var (part, iconState) in rules) {
                if (name.Contains(part, StringComparison.OrdinalIgnoreCase) && HasIconState(atom, iconState))
                    return true;
            }

            return false;
        }

        private static bool HasIconState(RendererMetaData atom, string? rule) {
            if (rule == null)
                return true;

            var without = rule.StartsWith('!');
            var has = atom.MainIcon?.IconState?.Contains(without ? rule[1..] : rule, StringComparison.OrdinalIgnoreCase) ?? false;
            return has != without;
        }
    }

    /// <summary>
    /// The part of its tile a table's top covers, in tiles. The rows of its sprite above its front edge show its top,
    /// squashed by the 2D view's angle, so they're stretched from the front of the tile to the back.
    /// </summary>
    private Box2 TableFootprint3D(RendererMetaData table) {
        if (table.MainIcon is not { DMI: { } dmi } icon)
            return new Box2(0, 0, 1, 1);

        var size = dmi.IconSize;
        var rows = Math.Clamp(size.Y - _view3DTableFront, 1, size.Y);
        if (dmi.GetFilledPixels(icon.IconState, icon.Direction, new UIBox2i(0, 0, size.X, rows)) is not { } top)
            return new Box2(0, 0, 1, 1);

        return new Box2(top.Left / (float)size.X, 1 - top.Bottom / (float)rows, top.Right / (float)size.X,
            1 - top.Top / (float)rows);
    }

    /// <summary>
    /// The part of its tile a counter's flap covers, in tiles. Across a counter that goes east to west, its sprite is
    /// squashed as the counter's top is.
    /// </summary>
    private Box2 FlapFootprint3D(RendererMetaData flap) {
        if (flap.MainIcon is not { DMI: { } dmi } icon ||
            dmi.GetFilledPixels(icon.IconState, icon.Direction, new UIBox2i(Vector2i.Zero, dmi.IconSize)) is not { } filled)
            return new Box2(0, 0, 1, 1);

        var size = dmi.IconSize;
        var alongX = (icon.Direction & (AtomDirection.East | AtomDirection.West)) == 0;
        var rows = alongX ? Math.Clamp(size.Y - _view3DTableFront, 1, size.Y) : size.Y;

        return new Box2(filled.Left / (float)size.X, alongX ? 0 : 1 - filled.Bottom / (float)rows, filled.Right / (float)size.X,
            1 - filled.Top / (float)rows);
    }

    /// <summary>
    /// Whether there's a table on a tile, other than the flap of a counter
    /// </summary>
    private bool IsTable3D(Vector2i tile) {
        return _view3DTableTiles.TryGetValue(tile, out var table) && table.Box3D == View3DBox.Table;
    }

    /// <summary>
    /// The table whose front edge goes on the sides of this one, if its icon has no front for them
    /// (<see cref="DMIResource.GetTableSide"/>). Where a table joins one to the south, its sprite shows
    /// more of its top in place of its front, so it's the last one it joins to the south.
    /// </summary>
    private RendererMetaData TableWithFront3D(RendererMetaData table) {
        for (var i = 0; i < View3DMaxRange * 2; i++) {
            if (table.MainIcon is not { DMI: { } dmi } icon)
                break;

            // Legs leave a gap in the middle of the bottom row
            var size = dmi.IconSize;
            var middle = new UIBox2i(size.X / 4, size.Y - 1, size.X - size.X / 4, size.Y);
            if (dmi.GetFilledPixels(icon.IconState, icon.Direction, middle) != middle ||
                !_view3DTableTiles.TryGetValue(table.AtomTile - new Vector2i(0, 1), out var next) || next.Box3D != View3DBox.Table)
                break;

            table = next;
        }

        return table;
    }

    /// <summary>
    /// The table or bed on an atom's tile, if the atom is drawn above it in 2D
    /// </summary>
    /// <param name="atom">The atom's own sprite</param>
    /// <param name="height">How high up its top is, in tiles</param>
    private RendererMetaData? FindTopUnder3D(RendererMetaData atom, out float height) {
        if (_view3DBedTiles.TryGetValue(atom.AtomTile, out var bed) && IsAbove(bed)) {
            height = bed.ModelRest!.Value.Height / IconSize;
            return bed;
        }

        height = _view3DTableHeight;
        return _view3DTableTiles.TryGetValue(atom.AtomTile, out var table) && IsAbove(table) ? table : null;

        bool IsAbove(RendererMetaData other) {
            return atom != other && (atom.Plane > other.Plane || (atom.Plane == other.Plane && atom.Layer > other.Layer));
        }
    }

    /// <summary>
    /// Lays someone lying down on top of the bed or table on their tile, along the way the bed is turned
    /// </summary>
    private void LieOnBed3D(RendererMetaData sprite) {
        if (sprite.Atom3D is not { } atom || !IsOnItsSide3D(atom.TransformToApply) ||
            FindTopUnder3D(atom, out var height) is not { } bed)
            return;

        var offset = (atom.MainIcon?.Appearance?.TotalPixelOffset ?? Vector2i.Zero) / (float)IconSize;

        sprite.Kind3D = View3DKind.Lying;
        sprite.Seen3D = bed.Seen3D;
        sprite.Lift3D = height;
        sprite.LyingShift = -offset;
        sprite.ModelOrigin = atom.Position - offset;
        sprite.ModelPivot = new Vector2(0.5f);
        sprite.ModelFacing = bed.ModelFacing;
        PutOnBed3D(sprite, bed);
        if (bed.ModelRest != null)
            _view3DUsedBeds.Add(bed);
    }

    /// <summary>
    /// Draws a sprite right after the bed or table it's on, in the same order as in 2D among what's on it
    /// </summary>
    private void PutOnBed3D(RendererMetaData sprite, RendererMetaData bed) {
        sprite.Depth3D = Vector2.Dot(bed.Ground3D, _camForward) - 0.01f;
        sprite.Lateral3D = MathF.Abs(Vector2.Dot(bed.Ground3D - _camTarget, _camRight));
    }

    /// <summary>
    /// Draws the boxes of a bed that are in front of who's lying on it again, over them
    /// </summary>
    private void AddRails3D(RendererMetaData bed) {
        var rails = RentRendererMetaData();

        rails.MainIcon = bed.MainIcon;
        rails.Flick = bed.Flick;
        rails.Position = bed.Position;
        rails.Plane = bed.Plane;
        rails.Layer = bed.Layer;
        rails.Uid = bed.Uid;
        rails.RootUid = bed.RootUid;
        rails.ClickUid = bed.ClickUid;
        rails.TieBreaker = bed.TieBreaker;
        rails.ColorToApply = bed.ColorToApply;
        rails.ColorMatrixToApply = bed.ColorMatrixToApply;
        rails.AlphaToApply = bed.AlphaToApply;
        rails.TransformToApply = bed.TransformToApply;
        rails.AppearanceFlags = bed.AppearanceFlags;
        rails.BlendMode = bed.BlendMode;
        rails.MouseOpacity = bed.MouseOpacity;
        rails.ShadowMasked = bed.ShadowMasked;
        rails.Kind3D = View3DKind.Model;
        rails.AtomBase = bed.AtomBase;
        rails.AtomTile = bed.AtomTile;
        rails.Atom3D = bed;
        rails.Anchor2D = bed.Anchor2D;
        rails.Ground3D = bed.Ground3D;
        rails.Lift3D = bed.Lift3D;
        rails.Seen3D = bed.Seen3D;
        rails.Heading3D = bed.Heading3D;
        rails.ModelParts = bed.ModelParts;
        rails.SpriteParts3D = bed.SpriteParts3D;
        rails.ModelBase = true;
        rails.ModelOrigin = bed.ModelOrigin;
        rails.ModelPivot = bed.ModelPivot;
        rails.ModelFacing = bed.ModelFacing;
        rails.ModelRest = bed.ModelRest;
        rails.ModelRails = true;
        PutOnBed3D(rails, bed);
        rails.Depth3D -= 0.0005f + (bed.Seen3D == View3DSeen.Walls ? View3DSeenDepth : 0);
        _spriteContainer.Add(rails);
    }

    /// <summary>
    /// Whether a box of a bed is in front of who's lying on it. They lie on top of what's where they are, such as a pillow.
    /// </summary>
    private bool IsRail3D(Icon3DResource.Part box, Icon3DResource.Rest rest, Vector3 camera) {
        var body = new Box2(rest.Left, IconSize / 4f, rest.Right, IconSize * 3 / 4f);
        var isUnder = box.Footprint.Left < body.Right && box.Footprint.Right > body.Left &&
                      box.Footprint.Bottom < body.Top && box.Footprint.Top > body.Bottom;

        return box.Top > rest.Height && !isUnder && box.CanCover(body, rest.Height, rest.Height + 1, camera);
    }

    /// <summary>
    /// Stands a card or model on top of the table or bed on its tile, if it's drawn above that in 2D, and draws it
    /// after that
    /// </summary>
    private void StandOnTable3D(RendererMetaData sprite) {
        if (sprite.Atom3D is not { } atom || FindTopUnder3D(atom, out var height) is not { } table)
            return;

        sprite.Lift3D = height;

        // A bedsheet goes along the bed, over who's in it
        if (sprite.Kind3D == View3DKind.Model && table.ModelRest != null) {
            sprite.ModelFacing = table.ModelFacing;
            sprite.Heading3D = table.ModelFacing;
            PutOnBed3D(sprite, table);
            return;
        }

        // A card's lowest filled pixel is on the table, instead of the bottom edge of its icon
        if (sprite.Kind3D == View3DKind.Upright && atom.MainIcon is { DMI: { } dmi } icon && dmi.GetFilledPixels(icon.IconState,
                View3DTurn.TurnDirection(icon.Direction, -_view3DQuarter), new UIBox2i(Vector2i.Zero, dmi.IconSize)) is { } filled)
            sprite.Anchor2D.Y += (dmi.IconSize.Y - filled.Bottom) / (float)IconSize;

        // The table is drawn by how far away its middle is. What stands on its far half still goes after it, far to near.
        // So does what's right on its middle, where rounding could put it either way.
        var behind = sprite.Depth3D - Vector2.Dot(table.Ground3D, _camForward);
        if (behind > -0.01f)
            sprite.Depth3D -= behind + 0.01f * (1 - Math.Clamp(behind, 0f, 0.9f));
    }

    /// <summary>
    /// Whether a movable on this plane and layer lies on the ground, rather than standing up
    /// </summary>
    private bool LiesFlat3D(int plane, float layer) {
        if (plane == 0)
            return layer < 3; // Below OBJ_LAYER

        return plane < _view3DUprightPlane || (plane == _view3DUprightPlane && layer < _view3DUprightLayer);
    }

    /// <summary>
    /// Whether an atom's transform turns it nearer a quarter turn than upright or upside down. Games lay mobs down
    /// that way, so in 3D it lies on the ground instead of standing up sideways.
    /// </summary>
    private static bool IsOnItsSide3D(Matrix3x2 transform) {
        return MathF.Abs(transform.M12) > MathF.Abs(transform.M11);
    }

    /// <summary>
    /// Whether a movable can't be standing on its tile: it's on a wall's tile, or its pixel offset moves it off its own, as
    /// for what hangs on the wall next to it
    /// </summary>
    private bool HangsOnWall3D(RendererMetaData atom, Vector2 atomBase, Vector2i tile) {
        return _view3DWallTurfs.Contains(tile) || IsOffItsTile3D(atom, atomBase);
    }

    private bool IsOffItsTile3D(RendererMetaData atom, Vector2 atomBase) {
        var offset = atom.Position - atomBase;
        offset.X += ((atom.MainIcon?.DMI?.IconSize.X ?? IconSize) - IconSize) / (2f * IconSize); // Wide icons are centred

        return MathF.Abs(offset.X) > 0.5f || MathF.Abs(offset.Y) > 0.5f;
    }

    /// <summary>
    /// Whether what lies flat is on top of a wall's sprite, such as blood or a painted sign, so it's on the wall's sides and
    /// top rather than on the ground in the wall
    /// </summary>
    private bool IsOnWall3D(RendererMetaData atom, Vector2 atomBase, Vector2i tile) {
        return _view3DWallTurfs.Contains(tile) && _view3DTurfPlanes.TryGetValue(tile, out var plane) && atom.Plane >= plane &&
               atom.MainIcon?.DMI?.IconSize == new Vector2i(IconSize, IconSize) && !IsOffItsTile3D(atom, atomBase);
    }

    private bool IsOpaqueTile3D(Vector2i tile) {
        return FindTile3D(tile)?.Opaque ?? false;
    }

    /// <summary>
    /// Whether a tile is filled by something opaque, rather than only having a closed curtain across it, or a mech on it
    /// </summary>
    private bool IsSolidTile3D(Vector2i tile) {
        return FindTile3D(tile) is { } info &&
               (info.OpaqueTurf || (info.Opaque && (_view3DBoxTiles.Contains(tile) || !_view3DOpaqueCardTiles.Contains(tile))));
    }

    /// <summary>
    /// Whether a tile's turf is opaque, drawn this frame or not
    /// </summary>
    private bool IsWall3D(Vector2i tile) {
        return FindTile3D(tile)?.OpaqueTurf ?? false;
    }

    private ViewAlgorithm.Tile? FindTile3D(Vector2i tile) {
        if (_tileInfo == null)
            return null;

        var index = tile - _view3DEyeTile + _tileViewRange.Center + Vector2i.One;
        if (index.X < 0 || index.Y < 0 || index.X >= _tileInfo.GetLength(0) || index.Y >= _tileInfo.GetLength(1))
            return null;

        return _tileInfo[index.X, index.Y];
    }

    /// <summary>
    /// Readies the 3D world plane for this frame, and works out where it goes among the planes
    /// </summary>
    /// <param name="size">The planes' render target size</param>
    private void PrepareWorld3DPlane(Vector2i size) {
        if (_world3DPlane == null) {
            _world3DPlane = new(_clyde.CreateRenderTarget(size, new(RenderTargetColorFormat.Rgba8Srgb), name: "3D World"));
        } else {
            if (_world3DPlane.RenderTarget.Size != size)
                _world3DPlane.SetMainRenderTarget(_clyde.CreateRenderTarget(size, new(RenderTargetColorFormat.Rgba8Srgb), name: "3D World"));

            _world3DPlane.Clear();
        }

        if (_view3DLightingPlane != int.MaxValue) {
            _world3DInsertBefore = _view3DLightingPlane;
            return;
        }

        // No lighting plane: just above the highest plane anything stands up on
        var highest = int.MinValue;
        foreach (var sprite in _spriteContainer) {
            if (sprite.Sort3D)
                highest = Math.Max(highest, sprite.Plane);
        }

        _world3DInsertBefore = highest == int.MinValue ? int.MaxValue : highest + 1;
    }

    /// <summary>
    /// Whether this sprite goes on the 3D world plane instead of its own
    /// </summary>
    private bool OnWorld3DPlane(RendererMetaData sprite) {
        return View3DActive && (sprite.Sort3D || sprite.Seen3D != View3DSeen.Normally) && sprite.Plane < _world3DInsertBefore;
    }

    private void SortWorld3DPlane() {
        _world3DPlane?.Sprites.Sort(World3DOrder);
    }

    private void DrawWorld3DPlane(DrawingHandleWorld handle, Box2 worldAABB, IRenderTexture target, bool skipShadowMasked) {
        var plane = _world3DPlane!;

        plane.Draw(this, handle, worldAABB, skipShadowMasked);
        handle.UseShader(null);
        handle.SetTransform(CreateRenderTargetFlipMatrix(target.Size, Vector2.Zero));
        handle.DrawTextureRect(plane.RenderTarget.Texture, Box2.FromTwoPoints(Vector2.Zero, target.Size));
    }

    /// <summary>
    /// Starts drawing a plane's sprites onto its render target, which may be bigger than one pixel per icon pixel
    /// </summary>
    /// <returns>The size to draw the sprites as, in icon pixels</returns>
    public Vector2i BeginPlaneDraw(Vector2i renderTargetSize) {
        _drawScale = ViewScale;
        return renderTargetSize / ViewScale;
    }

    public void EndPlaneDraw(DrawingHandleWorld handle) {
        FlushView3D(handle);
        _drawScale = 1;
    }

    /// <summary>
    /// Draws a sprite's quad onto the current render target, through the 3D view's camera if the sprite is in it
    /// </summary>
    /// <param name="handle">Draws onto the current render target</param>
    /// <param name="texture">The quad's texture</param>
    /// <param name="size">The quad's size, in icon pixels</param>
    /// <param name="drawMatrix">Places the quad in 2D, see <see cref="CalculateDrawingMatrix"/></param>
    /// <param name="color">Multiplies the texture's colors</param>
    /// <param name="sprite">The sprite the quad draws</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    /// <param name="shader">Draws the quad, or null for the default</param>
    /// <param name="project3D">Drawn onto a plane, rather than a render_target or KEEP_TOGETHER group</param>
    public void DrawSpriteQuad(DrawingHandleWorld handle, Texture texture, Vector2 size, Matrix3x2 drawMatrix, Color color,
        RendererMetaData sprite, Vector2i renderTargetSize, ShaderInstance? shader, bool project3D) {
        project3D &= View3DActive && sprite.Kind3D != View3DKind.None;
        if (project3D && sprite.Kind3D is not (View3DKind.Upright or View3DKind.Text)) {
            QueueProjectedQuad(handle, texture, size, drawMatrix, color, sprite, renderTargetSize, shader);
            return;
        }

        FlushView3D(handle);
        if (project3D && sprite.Kind3D == View3DKind.Text)
            drawMatrix *= Matrix3x2.CreateTranslation(sprite.TextShift3D.X * IconSize, -sprite.TextShift3D.Y * IconSize);
        else if (project3D)
            drawMatrix *= UprightTransform(sprite, renderTargetSize);
        if (_drawScale != 1)
            drawMatrix *= Matrix3x2.CreateScale(_drawScale);

        handle.UseShader(shader);
        handle.SetTransform(drawMatrix);
        handle.DrawTextureRect(texture, Box2.FromDimensions(Vector2.Zero, size), color);
    }

    /// <summary>
    /// Scales a matrix that draws in icon pixels to draw onto the current render target
    /// </summary>
    public Matrix3x2 ScaleToTarget(Matrix3x2 matrix) {
        return _drawScale == 1 ? matrix : matrix * Matrix3x2.CreateScale(_drawScale);
    }

    /// <summary>
    /// Moves render target pixels of a sprite's 2D drawing to where they show in 3D, as if the sprite stood up.
    /// Exact for upright sprites, since a card facing the camera is all the same distance from it.
    /// </summary>
    public Matrix3x2 UprightTransform(RendererMetaData sprite, Vector2i renderTargetSize) {
        if (!Project3D(Foot3D(sprite), out var foot, out var scale))
            return Matrix3x2.CreateScale(0);

        var from = MapToRenderTarget(sprite.Anchor2D, renderTargetSize);
        var to = MapToRenderTarget(foot, renderTargetSize);
        return new Matrix3x2(scale, 0, 0, scale, to.X - scale * from.X, to.Y - scale * from.Y);
    }

    /// <summary>
    /// Where a card's feet are in the 3D world
    /// </summary>
    private static Vector3 Foot3D(RendererMetaData sprite) {
        return new Vector3(sprite.Ground3D, sprite.Lift3D);
    }

    private Vector2 MapToRenderTarget(Vector2 map, Vector2i renderTargetSize) {
        return new Vector2((map.X - _camWorldAABB.Left) * IconSize,
            renderTargetSize.Y - (map.Y - _camWorldAABB.Bottom) * IconSize);
    }

    private Vector2 RenderTargetToMap(Vector2 pixel, Vector2i renderTargetSize) {
        return new Vector2(pixel.X / IconSize + _camWorldAABB.Left,
            (renderTargetSize.Y - pixel.Y) / IconSize + _camWorldAABB.Bottom);
    }

    /// <summary>
    /// Queues a quad that isn't a card, each corner put through the camera: lying flat, hung on a box, or a box
    /// </summary>
    private void QueueProjectedQuad(DrawingHandleWorld handle, Texture texture, Vector2 size, Matrix3x2 drawMatrix,
        Color color, RendererMetaData sprite, Vector2i renderTargetSize, ShaderInstance? shader) {
        var source = GetSourceTexture(texture, out var uv);

        FlushHeld3D(handle, sprite);

        // Corners in the order Clyde gives a texture rect its texture coordinates
        _quadMap[0] = RenderTargetToMap(Vector2.Transform(Vector2.Zero, drawMatrix), renderTargetSize);
        _quadMap[1] = RenderTargetToMap(Vector2.Transform(size with { Y = 0 }, drawMatrix), renderTargetSize);
        _quadMap[2] = RenderTargetToMap(Vector2.Transform(size, drawMatrix), renderTargetSize);
        _quadMap[3] = RenderTargetToMap(Vector2.Transform(size with { X = 0 }, drawMatrix), renderTargetSize);
        _quadUV[0] = uv.BottomLeft;
        _quadUV[1] = uv.BottomRight;
        _quadUV[2] = uv.TopRight;
        _quadUV[3] = uv.TopLeft;

        if (sprite.Kind3D == View3DKind.Relief && QueueRelief3D(texture, size, color, sprite, renderTargetSize, shader))
            return;

        FlushRelief3D(handle);
        if (sprite.Kind3D is View3DKind.Flat or View3DKind.Relief) {
            // The lights on a valve or pump are on top of it
            var lift = sprite.ReliefBoxy3D && sprite != sprite.Atom3D ? SpriteRelief.BoxHeight / (float)IconSize : 0;
            for (var i = 0; i < 4; i++)
                _quadWorld[i] = new Vector3(_quadMap[i], lift);

            QueueInPieces3D(handle, source, shader, color, renderTargetSize);
            return;
        }

        if (sprite.Kind3D == View3DKind.Lying) {
            for (var i = 0; i < 4; i++) {
                var offset = _quadMap[i] + sprite.LyingShift - sprite.ModelOrigin;

                _quadWorld[i] = new Vector3(ModelToGround(sprite, offset), sprite.Lift3D);
            }

            QueueInPieces3D(handle, source, shader, color, renderTargetSize);
            return;
        }

        if (sprite.Kind3D == View3DKind.Model) {
            QueueModel3D(handle, source, uv, size, color, sprite, renderTargetSize, shader);
            return;
        }

        if (sprite.Kind3D == View3DKind.Mounted) {
            // Flat against the side, upright, read left to right by someone facing that side
            var normal = sprite.MountNormal;
            var ground = sprite.Ground3D;
            if (Vector2.Dot(new Vector2(_camPos.X, _camPos.Y) - ground, normal) <= 0)
                return; // The camera's behind the side it hangs on

            // Fog doesn't cover what glows, as that's drawn after the lighting
            var outward = new Vector2i((int)MathF.Round(normal.X), (int)MathF.Round(normal.Y));
            var front = sprite.AtomTile + (ground + normal * 0.5f - sprite.AtomBase).Floored();
            if (IsFogAgainst3D(front - outward, front))
                return;

            var along = new Vector2(-normal.Y, normal.X);
            for (var i = 0; i < 4; i++) {
                var offset = _quadMap[i] - sprite.Anchor2D;
                _quadWorld[i] = new Vector3(ground + along * offset.X, offset.Y);
            }

            QueueInPieces3D(handle, source, shader, color, renderTargetSize);
            return;
        }

        if (sprite.Kind3D == View3DKind.Panel) {
            QueuePanel3D(handle, source, color, sprite, renderTargetSize, shader);
            return;
        }

        if (sprite.Kind3D == View3DKind.Fence) {
            QueueFence3D(handle, texture, source, size, color, sprite, renderTargetSize, shader);
            return;
        }

        if (sprite.Kind3D == View3DKind.Grating) {
            QueueGrating3D(handle, source, color, sprite, renderTargetSize, shader);
            return;
        }

        var corner = sprite.AtomBase;
        var tile = sprite.AtomTile;
        var height = _view3DWallHeight;
        var light = sprite.Kind3D == View3DKind.BlockLight;

        if (sprite.Box3D == View3DBox.Table) {
            QueueTable3D(handle, source, uv, size, color, sprite, renderTargetSize, shader);
            return;
        }

        if (sprite.Box3D == View3DBox.Flap) {
            QueueFlap3D(handle, color, sprite, renderTargetSize, shader);
            return;
        }

        if (sprite.Box3D == View3DBox.Curtain) {
            QueueCurtainLight3D(handle, source, color, sprite, renderTargetSize, shader);
            return;
        }

        if (sprite.Box3D == View3DBox.Door) {
            QueueDoor3D(handle, texture, source, size, color, sprite, renderTargetSize, shader);
            return;
        }

        if (sprite.Box3D == View3DBox.Half) {
            QueueHalfWall3D(handle, source, color, sprite, renderTargetSize, shader,
                light || sprite.Plane >= _view3DLightingPlane);
            return;
        }

        // What each side of a wall shows depends on what's beside it
        DMIResource.WallSides? sides = null;
        var turns = false;
        if (!light && sprite == sprite.Atom3D && sprite.MainIcon is { DMI: { } dmi } icon && dmi.Texture == source) {
            var iconState = sprite.Flick?.IconState ?? icon.IconState;

            // A framed window that doesn't say what it joins up with has its sprite turned on each side, with the edge the
            // side is on at the bottom. Its frame then goes on into the next window's from every side.
            sides = dmi.GetWallSides(iconState);
            turns = sides == null && dmi.GetPixel(iconState, icon.Direction, dmi.IconSize / 2) is { A: > 0 and < View3DWindowAlpha };
        }

        // The sides the camera sees, unless another box covers them. Each side's sprite reads left to right to someone
        // facing it.
        if (_camPos.X < corner.X && !IsSideHidden3D(tile, tile + new Vector2i(-1, 0))) { // West
            if (light) {
                QueueLightFace(handle, source, shader, color, renderTargetSize, uv, height, edgeAxis: 0, takeMax: false,
                    ownLight: FacesSpace3D(tile + new Vector2i(-1, 0)), p => new Vector3(corner.X, p.Y, 0));
            } else {
                QueueSide(new Vector2i(-1, 0));
            }
        }

        if (_camPos.X > corner.X + 1 && !IsSideHidden3D(tile, tile + new Vector2i(1, 0))) { // East
            if (light) {
                QueueLightFace(handle, source, shader, color, renderTargetSize, uv, height, edgeAxis: 0, takeMax: true,
                    ownLight: FacesSpace3D(tile + new Vector2i(1, 0)), p => new Vector3(corner.X + 1, p.Y, 0));
            } else {
                QueueSide(new Vector2i(1, 0));
            }
        }

        if (_camPos.Y < corner.Y && !IsSideHidden3D(tile, tile + new Vector2i(0, -1))) { // South
            if (light) {
                QueueLightFace(handle, source, shader, color, renderTargetSize, uv, height, edgeAxis: 1, takeMax: false,
                    ownLight: FacesSpace3D(tile + new Vector2i(0, -1)), p => new Vector3(p.X, corner.Y, 0));
            } else {
                QueueSide(new Vector2i(0, -1));
            }
        }

        if (_camPos.Y > corner.Y + 1 && !IsSideHidden3D(tile, tile + new Vector2i(0, 1))) { // North
            if (light) {
                QueueLightFace(handle, source, shader, color, renderTargetSize, uv, height, edgeAxis: 1, takeMax: true,
                    ownLight: FacesSpace3D(tile + new Vector2i(0, 1)), p => new Vector3(p.X, corner.Y + 1, 0));
            } else {
                QueueSide(new Vector2i(0, 1));
            }
        }

        // Top
        for (var i = 0; i < 4; i++)
            _quadWorld[i] = new Vector3(_quadMap[i], height);

        QueueQuad3D(handle, source, shader, color, _quadWorld, _quadUV, renderTargetSize);
        return;

        void QueueSide(Vector2i outward) {
            var toRight = new Vector2i(-outward.Y, outward.X); // Of someone facing it
            var left = corner + new Vector2(0.5f) + (Vector2)(outward - toRight) / 2;
            for (var i = 0; i < 4; i++) {
                var offset = _quadMap[i] - corner;
                if (turns) {
                    var middle = offset - new Vector2(0.5f);
                    offset = new Vector2(0.5f + Vector2.Dot(middle, toRight), 0.5f - Vector2.Dot(middle, outward));
                }

                _quadWorld[i] = new Vector3(left + (Vector2)toRight * offset.X, offset.Y * height);
            }

            var faceUV = _quadUV;
            if (sides?.Frames[(Joins(-toRight) ? 1 : 0) | (Joins(toRight) ? 2 : 0)] is { } frame) {
                GetSourceTexture(frame, out var frameUV);
                faceUV = _quadFaceUV;
                faceUV[0] = frameUV.BottomLeft;
                faceUV[1] = frameUV.BottomRight;
                faceUV[2] = frameUV.TopRight;
                faceUV[3] = frameUV.TopLeft;
            }

            QueueQuad3D(handle, source, shader, color, _quadWorld, faceUV, renderTargetSize);

            // The side goes on past its edge, unless a wall coming out of the one beside it ends it there
            bool Joins(Vector2i beside) => (sides.Joins & View3DTurn.DirectionOf(beside)) != 0 && !IsWall3D(tile + beside + outward);
        }
    }

    /// <summary>
    /// The heading that shows a door's sprite upright. If it has one for each dir, it's on its side for some of them: east
    /// and west if it's a tile wide (shutters), north and south if it's wider.
    /// </summary>
    private int DoorHeading3D(DreamIcon icon) {
        var facing = ModelFacingOf(icon.Direction);

        return icon.DMI?.IconSize.X > IconSize ? (facing + 1) % 4 : facing;
    }

    /// <summary>
    /// Queues a sprite of a door: on the side people go through that faces the camera. The door's own sprite also has its
    /// edge carried across its ends, a row near its edge carried across its top, so that looks like the top of the door
    /// instead of a second door lying on it, and the edges of the gap in the middle carried through it as it opens.
    /// </summary>
    private void QueueDoor3D(DrawingHandleWorld handle, Texture texture, Texture source, Vector2 size, Color color,
        RendererMetaData sprite, Vector2i renderTargetSize, ShaderInstance? shader) {
        var tile = sprite.AtomTile;
        var corner = sprite.AtomBase;
        var height = _view3DWallHeight;
        var camera = new Vector2(_camPos.X, _camPos.Y);
        var width = Math.Max(1, (int)MathF.Round(size.X / IconSize));
        var passesNorthSouth = width > 1 ? IsWideEastWest3D(sprite.Atom3D, size.Y) : PassesNorthSouth3D(tile);
        var outward = passesNorthSouth
            ? new Vector2i(0, camera.Y > corner.Y + 0.5f ? 1 : -1)
            : new Vector2i(camera.X > corner.X + 0.5f ? 1 : -1, 0);
        var toRight = new Vector2i(-outward.Y, outward.X); // Of someone facing it
        var right = (Vector2)toRight;
        var through = -(Vector2)outward;
        var left = corner + new Vector2(0.5f) + (outward - right) / 2;
        var leftTile = tile - toRight;
        var rightTile = tile + toRight;
        if (toRight.X + toRight.Y < 0) {
            left -= right * (width - 1);
            leftTile = tile - toRight * width;
        } else {
            rightTile = tile + toRight * width;
        }

        var across = Vector2.Dot(camera - left, right); // How far along the door the camera is
        var isDoor = sprite == sprite.Atom3D;
        var topRow = 2;

        if (isDoor) {
            if (texture is AtlasTexture frame && sprite.MainIcon?.DMI is { } dmi && dmi.Texture == source) {
                topRow = dmi.GetDoorTopRow(frame);
                if (dmi.GetGap(frame) is { } gap) {
                    if (gap.Left > 0 && across * IconSize > gap.Left)
                        QueueAcross((float)gap.Left / IconSize, gap.Left - 0.5f);
                    if (gap.Right < size.X && across * IconSize < gap.Right)
                        QueueAcross((float)gap.Right / IconSize, gap.Right + 0.5f);
                }
            }

            if (across < 0 && !IsSideHidden3D(tile, leftTile))
                QueueAcross(0, View3DDoorSideColumn);
            else if (across > width && !IsSideHidden3D(tile, rightTile))
                QueueAcross(width, size.X - View3DDoorSideColumn);
        }

        if (Vector2.Dot(camera - left, outward) > 0 && !IsSideHidden3D(tile, tile + outward)) {
            for (var i = 0; i < 4; i++) {
                var offset = _quadMap[i] - corner;
                _quadWorld[i] = new Vector3(left + right * offset.X, offset.Y * height);
            }

            if (isDoor && width > 1 && IsOpen3D(sprite) && !IsMovingDoor3D(sprite)) {
                // The edge of a middle panel that's slid up would hang in the air
                QueueJamb(0, 0.25f);
                QueueJamb(0.75f, 1);
            } else {
                QueueQuad3D(handle, source, shader, color, _quadWorld, _quadUV, renderTargetSize);
            }
        }

        if (!isDoor)
            return;

        var row = MathF.Min(topRow + 0.5f, size.Y - 0.5f) / size.Y;
        var leftUV = Vector2.Lerp(_quadUV[3], _quadUV[0], row);
        var rightUV = Vector2.Lerp(_quadUV[2], _quadUV[1], row);

        _quadWorld[0] = new Vector3(left, height);
        _quadWorld[1] = new Vector3(left + right * width, height);
        _quadWorld[2] = new Vector3(left + right * width + through, height);
        _quadWorld[3] = new Vector3(left + through, height);
        _quadFaceUV[0] = leftUV;
        _quadFaceUV[1] = rightUV;
        _quadFaceUV[2] = rightUV;
        _quadFaceUV[3] = leftUV;
        QueueQuad3D(handle, source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        return;

        // The part of the front from one fraction of the way along it to another
        void QueueJamb(float from, float to) {
            _quadFace[0] = Vector3.Lerp(_quadWorld[0], _quadWorld[1], from);
            _quadFace[1] = Vector3.Lerp(_quadWorld[0], _quadWorld[1], to);
            _quadFace[2] = Vector3.Lerp(_quadWorld[3], _quadWorld[2], to);
            _quadFace[3] = Vector3.Lerp(_quadWorld[3], _quadWorld[2], from);
            _quadFaceUV[0] = Vector2.Lerp(_quadUV[0], _quadUV[1], from);
            _quadFaceUV[1] = Vector2.Lerp(_quadUV[0], _quadUV[1], to);
            _quadFaceUV[2] = Vector2.Lerp(_quadUV[3], _quadUV[2], to);
            _quadFaceUV[3] = Vector2.Lerp(_quadUV[3], _quadUV[2], from);
            QueueQuad3D(handle, source, shader, color, _quadFace, _quadFaceUV, renderTargetSize);
        }

        // A side from the front to the back this far along the door, which shows one column of the sprite all the way
        void QueueAcross(float along, float column) {
            var front = left + right * along;
            var bottomUV = Vector2.Lerp(_quadUV[0], _quadUV[1], column / size.X);
            var topUV = Vector2.Lerp(_quadUV[3], _quadUV[2], column / size.X);

            _quadWorld[0] = new Vector3(front, 0);
            _quadWorld[1] = new Vector3(front + through, 0);
            _quadWorld[2] = new Vector3(front + through, height);
            _quadWorld[3] = new Vector3(front, height);
            _quadFaceUV[0] = bottomUV;
            _quadFaceUV[1] = bottomUV;
            _quadFaceUV[2] = topUV;
            _quadFaceUV[3] = topUV;
            QueueQuad3D(handle, source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        }
    }

    /// <summary>
    /// Queues the flap of a counter: a board as high as the counter, with the edges of its sprite carried down its sides.
    /// An open one stands up where its sprite shows its edge.
    /// </summary>
    private void QueueFlap3D(DrawingHandleWorld handle, Color color, RendererMetaData sprite, Vector2i renderTargetSize,
        ShaderInstance? shader) {
        if (sprite != sprite.Atom3D || sprite.MainIcon is not { DMI: { } dmi, IconState: { } iconState } icon)
            return;

        var open = IsOpen3D(sprite);
        var direction = icon.Direction;
        var footprint = sprite.ModelFootprint.Translated(sprite.AtomBase);
        var top = open ? _view3DTableHeight + View3DFlapLength : _view3DTableHeight;
        var bottom = open ? _view3DTableHeight - View3DFlapThickness : top - View3DFlapThickness;
        if (!FindDrawn(iconState, out var drawn, out var source, out var uv))
            return;

        // Standing up, its wide sides show what's its top when it's closed
        var wide = drawn;
        var wideUV = uv;
        var showsWide = open && FindDrawn(iconState.Replace("open", "closed"), out wide, out _, out wideUV);
        var wideAlongX = footprint.Width > footprint.Height;

        if (_camPos.Y > footprint.Top) // The far sides are hidden, so the order doesn't matter
            QueueSide(footprint.TopRight, footprint.TopLeft, new Vector2(drawn.Right, drawn.Top + 0.5f), new Vector2(drawn.Left, drawn.Top + 0.5f), wideAlongX);
        if (_camPos.Y < footprint.Bottom)
            QueueSide(footprint.BottomLeft, footprint.BottomRight, new Vector2(drawn.Left, drawn.Bottom - 0.5f), new Vector2(drawn.Right, drawn.Bottom - 0.5f), wideAlongX);
        if (_camPos.X < footprint.Left)
            QueueSide(footprint.TopLeft, footprint.BottomLeft, new Vector2(drawn.Left + 0.5f, drawn.Top), new Vector2(drawn.Left + 0.5f, drawn.Bottom), !wideAlongX);
        if (_camPos.X > footprint.Right)
            QueueSide(footprint.BottomRight, footprint.TopRight, new Vector2(drawn.Right - 0.5f, drawn.Bottom), new Vector2(drawn.Right - 0.5f, drawn.Top), !wideAlongX);

        if (_camPos.Z <= top)
            return;

        _quadWorld[0] = new Vector3(footprint.BottomLeft, top);
        _quadWorld[1] = new Vector3(footprint.BottomRight, top);
        _quadWorld[2] = new Vector3(footprint.TopRight, top);
        _quadWorld[3] = new Vector3(footprint.TopLeft, top);
        _quadFaceUV[0] = UVAt(uv, new Vector2(drawn.Left, drawn.Bottom));
        _quadFaceUV[1] = UVAt(uv, new Vector2(drawn.Right, drawn.Bottom));
        _quadFaceUV[2] = UVAt(uv, new Vector2(drawn.Right, drawn.Top));
        _quadFaceUV[3] = UVAt(uv, new Vector2(drawn.Left, drawn.Top));
        QueueQuad3D(handle, source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        return;

        bool FindDrawn(string state, out UIBox2i filled, out Texture texture, out Box2 frameUV) {
            filled = default;
            texture = dmi.Texture;
            frameUV = default;
            if (!dmi.HasState(state) || dmi.GetState(state)?.GetFrames(direction) is not { Length: > 0 } frames ||
                dmi.GetFilledPixels(state, direction, new UIBox2i(Vector2i.Zero, dmi.IconSize)) is not { } found)
                return false;

            filled = found;
            texture = GetSourceTexture(frames[0], out frameUV);
            return true;
        }

        // Pixels count down from the icon's top
        Vector2 UVAt(Box2 frameUV, Vector2 pixel) => new(frameUV.Left + frameUV.Width * pixel.X / dmi.IconSize.X,
            frameUV.Top - frameUV.Height * pixel.Y / dmi.IconSize.Y);

        void QueueSide(Vector2 from, Vector2 to, Vector2 fromPixel, Vector2 toPixel, bool isWide) {
            _quadWorld[0] = new Vector3(from, bottom);
            _quadWorld[1] = new Vector3(to, bottom);
            _quadWorld[2] = new Vector3(to, top);
            _quadWorld[3] = new Vector3(from, top);
            if (showsWide && isWide) {
                // It was lifted about the side it stands on
                var upright = (direction & (AtomDirection.East | AtomDirection.West)) != 0;

                _quadFaceUV[0] = UVAt(wideUV, new Vector2(wide.Left, wide.Bottom));
                _quadFaceUV[upright ? 1 : 3] = UVAt(wideUV, new Vector2(wide.Right, wide.Bottom));
                _quadFaceUV[2] = UVAt(wideUV, new Vector2(wide.Right, wide.Top));
                _quadFaceUV[upright ? 3 : 1] = UVAt(wideUV, new Vector2(wide.Left, wide.Top));
            } else {
                _quadFaceUV[0] = _quadFaceUV[3] = UVAt(uv, fromPixel);
                _quadFaceUV[1] = _quadFaceUV[2] = UVAt(uv, toPixel);
            }

            QueueQuad3D(handle, source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        }
    }

    /// <summary>
    /// Queues a sprite of a panel: a box as tall as a wall, standing on the panel's footprint. Its top has the part of
    /// the sprite above it in 2D. A glass panel has that part along its foot too, and plain glass between. An opaque one (a
    /// barricade) has it again and again from the ground to the top, like boards. Any other has it stretched that far.
    /// </summary>
    private void QueuePanel3D(DrawingHandleWorld handle, Texture source, Color color, RendererMetaData sprite,
        Vector2i renderTargetSize, ShaderInstance? shader) {
        var box = sprite.PanelFootprint;
        var glass = sprite.PanelGlass?.Point;
        var boards = glass == null && sprite.Atom3D?.MainIcon?.Appearance?.Opacity == true
            ? Math.Max(1, (int)MathF.Round(_view3DWallHeight / MathF.Max(1f / IconSize, MathF.Min(box.Width, box.Height))))
            : 1;

        // The mouse map's colors say what was clicked, so they can't fade
        var sideColor = color;
        if (sprite.PanelGlass is { } pane && shader != BlockColorInstance && shader != _shadowMaskedBlockColorInstance)
            sideColor = color.WithAlpha(color.A * pane.Fade);

        // A glass box on its tile (a full window) already has glass there
        if (glass == null || !_view3DWindowTiles.Contains(sprite.AtomTile)) {
            if (glass != null)
                QueueLevel(0);

            // Each side's corners from left to right, as someone facing it sees them, then those across the panel
            if (_camPos.Y < box.Bottom)
                QueueSide(box.BottomLeft, box.BottomRight, box.TopLeft, box.TopRight);
            else if (_camPos.Y > box.Top)
                QueueSide(box.TopRight, box.TopLeft, box.BottomRight, box.BottomLeft);

            if (_camPos.X < box.Left)
                QueueSide(box.TopLeft, box.BottomLeft, box.TopRight, box.BottomRight);
            else if (_camPos.X > box.Right)
                QueueSide(box.BottomRight, box.TopRight, box.BottomLeft, box.TopLeft);
        }

        QueueLevel(_view3DWallHeight);
        return;

        void QueueLevel(float z) {
            SetStandingCorner(0, new Vector3(box.BottomLeft, z), box.BottomLeft);
            SetStandingCorner(1, new Vector3(box.BottomRight, z), box.BottomRight);
            SetStandingCorner(2, new Vector3(box.TopRight, z), box.TopRight);
            SetStandingCorner(3, new Vector3(box.TopLeft, z), box.TopLeft);
            QueueQuad3D(handle, source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        }

        void QueueSide(Vector2 left, Vector2 right, Vector2 leftAcross, Vector2 rightAcross) {
            var isEnd = (right - left).LengthSquared() < (leftAcross - left).LengthSquared();
            if (isEnd) {
                if (glass != null) // The next window's glass goes on from it
                    return;

                // The end of the strip, the same from the ground to the top
                leftAcross = left = InsetEnd(left, leftAcross);
                rightAcross = right = InsetEnd(right, rightAcross);
            }

            for (var i = 0; i < boards; i++) {
                float bottom = _view3DWallHeight * i / boards, top = _view3DWallHeight * (i + 1) / boards;

                SetStandingCorner(0, new Vector3(left, bottom), glass ?? left);
                SetStandingCorner(1, new Vector3(right, bottom), glass ?? right);
                SetStandingCorner(2, new Vector3(right, top), glass ?? rightAcross);
                SetStandingCorner(3, new Vector3(left, top), glass ?? leftAcross);
                QueueQuad3D(handle, source, shader, sideColor, _quadWorld, _quadFaceUV, renderTargetSize);
            }
        }

        // Half a pixel in, so it doesn't pick up what's beside the strip
        Vector2 InsetEnd(Vector2 corner, Vector2 across) => corner + Vector2.Normalize(across - corner) * (0.5f / IconSize);
    }

    /// <summary>
    /// Queues a sprite of a fence or railing: a sheet along the edge of its tile. The fence's own sprite also has its top
    /// rows on top, as wide as the fence is thick, so it shows from its end too, and its first columns across an end that
    /// doesn't go on. Posts on it are as wide both ways.
    /// </summary>
    private void QueueFence3D(DrawingHandleWorld handle, Texture texture, Texture source, Vector2 size, Color color,
        RendererMetaData sprite, Vector2i renderTargetSize, ShaderInstance? shader) {
        if (sprite.Atom3D is not { } atom)
            return;

        var facing = ModelFacingOf(atom.MainIcon?.Direction ?? AtomDirection.South);
        var outward = FacingStep(facing);
        var toRight = new Vector2i(-outward.Y, outward.X); // Of someone facing it from outside its tile
        var middle = atom.Ground3D;
        var shift = atom.Position + new Vector2(0.5f, 0);

        // What's moved to the north end of one going north is drawn that far up
        var moved = sprite.Position - atom.Position;
        if (outward.X != 0 && MathF.Abs(moved.Y) > 0.5f)
            shift += moved with { X = -MathF.Sign(moved.Y) * outward.X * View3DFenceEnd };

        var shape = texture is AtlasTexture frame && sprite.MainIcon?.DMI is { } dmi && dmi.Texture == source
            ? dmi.GetFrameShape(frame)?.Bounds
            : null;

        QueueSheet(toRight, middle);
        if (shape is not { } drawn)
            return;

        if (sprite != atom) {
            if (drawn.Width <= IconSize / 4) {
                var along = (_quadMap[0].X + _quadMap[1].X) / 2 - shift.X;
                shift.X += along;
                QueueSheet(outward, middle + (Vector2)toRight * along);
            }

            return;
        }

        var top = (size.Y - drawn.Top) / IconSize;
        var half = (Vector2)outward * (View3DFenceThickness / 2);
        Vector2 left = AlongAt(drawn.Left), right = AlongAt(drawn.Right);
        var postWidth = Math.Min(View3DFenceThickness * IconSize, drawn.Width);

        // The far end first, then the top, then the near end
        var leftIsNear = Vector2.Dot(left - right, _camForward) < 0;
        QueueEnd(!leftIsNear);

        var rows = sprite.MainIcon!.DMI!.CountFullRows((AtlasTexture)texture, drawn, (int)(View3DFenceThickness * IconSize));
        _quadWorld[0] = new Vector3(left + half, top);
        _quadWorld[1] = new Vector3(right + half, top);
        _quadWorld[2] = new Vector3(right - half, top);
        _quadWorld[3] = new Vector3(left - half, top);
        _quadFaceUV[0] = UVAt(drawn.Left, drawn.Top + rows);
        _quadFaceUV[1] = UVAt(drawn.Right, drawn.Top + rows);
        _quadFaceUV[2] = UVAt(drawn.Right, drawn.Top);
        _quadFaceUV[3] = UVAt(drawn.Left, drawn.Top);
        QueueQuad3D(handle, source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        QueueEnd(leftIsNear);
        return;

        Vector2 AlongAt(float column) => middle + (Vector2)toRight * (column / IconSize - 0.5f);

        // Pixels count down from the icon's top
        Vector2 UVAt(float column, float row) =>
            _quadUV[3] + (_quadUV[2] - _quadUV[3]) * (column / size.X) + (_quadUV[0] - _quadUV[3]) * (row / size.Y);

        void QueueSheet(Vector2 along, Vector2 foot) {
            for (var i = 0; i < 4; i++) {
                var offset = _quadMap[i] - shift;
                _quadWorld[i] = new Vector3(foot + along * offset.X, offset.Y);
            }

            QueueQuad3D(handle, source, shader, color, _quadWorld, _quadUV, renderTargetSize);
        }

        void QueueEnd(bool isLeft) {
            if (_view3DFenceEdges.Contains((atom.AtomTile + (isLeft ? -toRight : toRight), facing)))
                return;

            var end = isLeft ? left : right;
            var from = isLeft ? drawn.Left : drawn.Right - postWidth;
            _quadWorld[0] = new Vector3(end - half, 0);
            _quadWorld[1] = new Vector3(end + half, 0);
            _quadWorld[2] = new Vector3(end + half, top);
            _quadWorld[3] = new Vector3(end - half, top);
            _quadFaceUV[0] = UVAt(from, drawn.Bottom);
            _quadFaceUV[1] = UVAt(from + postWidth, drawn.Bottom);
            _quadFaceUV[2] = UVAt(from + postWidth, drawn.Top);
            _quadFaceUV[3] = UVAt(from, drawn.Top);
            QueueQuad3D(handle, source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        }
    }

    /// <summary>
    /// Queues a sprite of a grating, standing on the line across the middle of its tile towards the boxes and gratings
    /// beside it. At a corner, it stands on both lines, only as far as what it joins. On its own, it stands across the
    /// way the camera looks. A curtain stands on the one line it runs along.
    /// </summary>
    private void QueueGrating3D(DrawingHandleWorld handle, Texture source, Color color, RendererMetaData sprite,
        Vector2i renderTargetSize, ShaderInstance? shader) {
        var height = _view3DWallHeight;
        if (sprite.Atom3D is { } atom && _view3DCurtains.Matches(atom)) {
            height = View3DCurtainHeight;
            QueueStanding(!CurtainRunsNorthSouth3D(sprite.AtomTile), 0f, 1f);
            return;
        }

        // Grilles are drawn with black between their bars
        if (sprite.MainIcon?.DMI is { } dmi && dmi.Texture == source)
            source = dmi.GetTextureWithoutBlack();

        var tile = sprite.AtomTile;
        bool east = Joins(1, 0), west = Joins(-1, 0), north = Joins(0, 1), south = Joins(0, -1);
        bool eastWest = east || west, northSouth = north || south;

        if (eastWest && northSouth) {
            QueueStanding(true, west ? 0f : 0.5f, east ? 1f : 0.5f);
            QueueStanding(false, south ? 0f : 0.5f, north ? 1f : 0.5f);
        } else {
            QueueStanding(eastWest || (!northSouth && MathF.Abs(_camForward.Y) >= MathF.Abs(_camForward.X)), 0f, 1f);
        }

        return;

        bool Joins(int x, int y) {
            var beside = tile + new Vector2i(x, y);
            return _view3DBoxTiles.Contains(beside) || _view3DGratingTiles.Contains(beside);
        }

        // The sprite's columns from one point along the line to another, and its rows from the ground to the top
        void QueueStanding(bool alongX, float from, float to) {
            for (var i = 0; i < 4; i++) {
                var along = i is 0 or 3 ? from : to;
                var up = i < 2 ? 0f : 1f;
                var ground = sprite.AtomBase + (alongX ? new Vector2(along, 0.5f) : new Vector2(0.5f, along));

                SetStandingCorner(i, new Vector3(ground, up * height), sprite.AtomBase + new Vector2(along, up));
            }

            QueueQuad3D(handle, source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        }
    }

    /// <summary>
    /// Queues a lighting sprite of a tile with a closed curtain: on the ground, and on the sides and top of the curtain
    /// </summary>
    private void QueueCurtainLight3D(DrawingHandleWorld handle, Texture source, Color color, RendererMetaData sprite,
        Vector2i renderTargetSize, ShaderInstance? shader) {
        const float halfThickness = View3DCurtainThickness / 2;
        var middle = sprite.AtomBase + new Vector2(0.5f);
        var reach = CurtainRunsNorthSouth3D(sprite.AtomTile) ? new Vector2(halfThickness, 0.5f) : new Vector2(0.5f, halfThickness);
        Vector2 near = middle - reach, far = middle + reach;

        QueueFlat(sprite.AtomBase, sprite.AtomBase + Vector2.One, 0);
        if (_camPos.Y > far.Y)
            QueueSide(far, new Vector2(near.X, far.Y));
        if (_camPos.Y < near.Y)
            QueueSide(near, new Vector2(far.X, near.Y));
        if (_camPos.X < near.X)
            QueueSide(new Vector2(near.X, far.Y), near);
        if (_camPos.X > far.X)
            QueueSide(new Vector2(far.X, near.Y), far);
        QueueFlat(near, far, View3DCurtainHeight);
        return;

        void QueueSide(Vector2 left, Vector2 right) {
            SetStandingCorner(0, new Vector3(left, 0), left);
            SetStandingCorner(1, new Vector3(right, 0), right);
            SetStandingCorner(2, new Vector3(right, View3DCurtainHeight), right);
            SetStandingCorner(3, new Vector3(left, View3DCurtainHeight), left);
            QueueQuad3D(handle, source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        }

        void QueueFlat(Vector2 bottomLeft, Vector2 topRight, float height) {
            SetStandingCorner(0, new Vector3(bottomLeft, height), bottomLeft);
            SetStandingCorner(1, new Vector3(topRight.X, bottomLeft.Y, height), new Vector2(topRight.X, bottomLeft.Y));
            SetStandingCorner(2, new Vector3(topRight, height), topRight);
            SetStandingCorner(3, new Vector3(bottomLeft.X, topRight.Y, height), new Vector2(bottomLeft.X, topRight.Y));
            QueueQuad3D(handle, source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        }
    }

    /// <summary>
    /// Sets a corner of a panel's or grating's quad
    /// </summary>
    /// <param name="corner">The corner, from 0 to 3</param>
    /// <param name="world">Where it is in the 3D world</param>
    /// <param name="drawn">The point of the sprite's 2D drawing it shows, in map coordinates</param>
    private void SetStandingCorner(int corner, Vector3 world, Vector2 drawn) {
        Vector2 across = _quadMap[1] - _quadMap[0], upward = _quadMap[3] - _quadMap[0], offset = drawn - _quadMap[0];
        var area = across.X * upward.Y - across.Y * upward.X;
        var x = area == 0 ? 0 : (offset.X * upward.Y - offset.Y * upward.X) / area;
        var y = area == 0 ? 0 : (across.X * offset.Y - across.Y * offset.X) / area;

        _quadWorld[corner] = world;
        _quadFaceUV[corner] = _quadUV[0] + (_quadUV[1] - _quadUV[0]) * x + (_quadUV[3] - _quadUV[0]) * y;
    }

    /// <summary>
    /// Queues a table: the rows of its sprite above its front edge on its top, and the front edge on each side the
    /// camera sees that isn't up against a wall or another table. Each side shows the front of a table joined to the ones
    /// beside it.
    /// </summary>
    private void QueueTable3D(DrawingHandleWorld handle, Texture source, Box2 uv, Vector2 size, Color color,
        RendererMetaData sprite, Vector2i renderTargetSize, ShaderInstance? shader) {
        var tile = sprite.AtomTile;
        var footprint = sprite.ModelFootprint;
        var height = _view3DTableHeight;
        float tileX = sprite.AtomBase.X, tileY = sprite.AtomBase.Y;
        float x0 = tileX + footprint.Left, x1 = tileX + footprint.Right;
        float y0 = tileY + footprint.Bottom, y1 = tileY + footprint.Top;
        float u0 = uv.Left + uv.Width * footprint.Left, u1 = uv.Left + uv.Width * footprint.Right;
        var edge = uv.Bottom + uv.Height * Math.Clamp(_view3DTableFront / size.Y, 0f, 1f);

        // Without sprites for its sides, they show the front of the table they're part of, which may be another one's sprite
        var sideSource = source;
        float sideBottom = uv.Bottom, sideTop = edge;
        var tableDMI = sprite == sprite.Atom3D ? sprite.MainIcon?.DMI : null;
        var iconState = sprite.MainIcon?.IconState;
        var hasSides = tableDMI?.GetTableSide(iconState, true, true) != null;
        if (!hasSides && sprite == sprite.Atom3D && TableWithFront3D(sprite) is { MainIcon: { DMI: { } frontDMI } frontIcon } front &&
            front != sprite && frontDMI.GetState(frontIcon.IconState)?.GetFrames(frontIcon.Direction) is { Length: > 0 } frames) {
            sideSource = GetSourceTexture(frames[0], out var sideUV);
            sideBottom = sideUV.Bottom;
            sideTop = sideUV.Bottom + sideUV.Height * Math.Clamp(_view3DTableFront / (float)frontDMI.IconSize.Y, 0f, 1f);
            u0 = sideUV.Left + sideUV.Width * front.ModelFootprint.Left;
            u1 = sideUV.Left + sideUV.Width * front.ModelFootprint.Right;
        }

        // The end of the front at a front corner goes on both sides that meet there, so its legs do
        if (_camPos.X < x0 && !IsCovered(footprint.Left <= 0, new Vector2i(-1, 0)) && !QueueJoined(x0, y1, x0, y0, new Vector2i(0, -1))) // West
            QueueSide(x0, y1, u1, x0, y0, u0);
        if (_camPos.X > x1 && !IsCovered(footprint.Right >= 1, new Vector2i(1, 0)) && !QueueJoined(x1, y0, x1, y1, new Vector2i(0, 1))) // East
            QueueSide(x1, y0, u1, x1, y1, u0);
        if (_camPos.Y < y0 && !IsCovered(footprint.Bottom <= 0, new Vector2i(0, -1)) && !QueueJoined(x0, y0, x1, y0, new Vector2i(1, 0))) // South
            QueueSide(x0, y0, u0, x1, y0, u1);
        if (_camPos.Y > y1 && !IsCovered(footprint.Top >= 1, new Vector2i(0, 1)) && !QueueJoined(x1, y1, x0, y1, new Vector2i(-1, 0))) // North
            QueueSide(x1, y1, u1, x0, y1, u0);

        if (_camPos.Z > height) {
            _quadWorld[0] = new Vector3(tileX, tileY, height);
            _quadWorld[1] = new Vector3(tileX + 1, tileY, height);
            _quadWorld[2] = new Vector3(tileX + 1, tileY + 1, height);
            _quadWorld[3] = new Vector3(tileX, tileY + 1, height);
            _quadFaceUV[0] = new Vector2(uv.Left, edge);
            _quadFaceUV[1] = new Vector2(uv.Right, edge);
            _quadFaceUV[2] = uv.TopRight;
            _quadFaceUV[3] = uv.TopLeft;
            QueueQuad3D(handle, source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        }

        return;

        bool IsCovered(bool reachesEdge, Vector2i step) => reachesEdge && (IsSolidTile3D(tile + step) || IsTable3D(tile + step));

        // The front of a table joined to the ones beside this side, from left to right to someone facing it
        bool QueueJoined(float fromX, float fromY, float toX, float toY, Vector2i toRight) {
            if (!hasSides || tableDMI!.GetTableSide(iconState, IsTable3D(tile - toRight), IsTable3D(tile + toRight)) is not { } side ||
                tableDMI.GetState(side.IconState)?.GetFrames(side.Direction) is not { Length: > 0 } sideFrames)
                return false;

            var iconSize = tableDMI.IconSize;
            var rows = Math.Clamp(iconSize.Y - _view3DTableFront, 1, iconSize.Y);
            if (tableDMI.GetFilledPixels(side.IconState, side.Direction, new UIBox2i(0, 0, iconSize.X, rows)) is not { } top)
                return false;

            sideSource = GetSourceTexture(sideFrames[0], out var sideUV);
            sideBottom = sideUV.Bottom;
            sideTop = sideUV.Top - sideUV.Height * rows / iconSize.Y;
            QueueSide(fromX, fromY, sideUV.Left + sideUV.Width * top.Left / iconSize.X, toX, toY,
                sideUV.Left + sideUV.Width * top.Right / iconSize.X);
            return true;
        }

        void QueueSide(float fromX, float fromY, float fromU, float toX, float toY, float toU) {
            _quadWorld[0] = new Vector3(fromX, fromY, 0);
            _quadWorld[1] = new Vector3(toX, toY, 0);
            _quadWorld[2] = new Vector3(toX, toY, height);
            _quadWorld[3] = new Vector3(fromX, fromY, height);
            _quadFaceUV[0] = new Vector2(fromU, sideBottom);
            _quadFaceUV[1] = new Vector2(toU, sideBottom);
            _quadFaceUV[2] = new Vector2(toU, sideTop);
            _quadFaceUV[3] = new Vector2(fromU, sideTop);
            QueueQuad3D(handle, sideSource, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        }
    }

    /// <summary>
    /// Queues a wall cut in half along a diagonal, or the light on one. Each side at the right angle shows the sprite's
    /// row or column along it, carried down, and the cut shows the sprite from the diagonal in, which matches how walls'
    /// sprites look. Light on the open half is on the ground.
    /// </summary>
    /// <param name="handle">Draws onto the current render target</param>
    /// <param name="source">The texture the sprite is in, such as an atlas</param>
    /// <param name="color">Multiplies the sprite's colors</param>
    /// <param name="sprite">The wall's sprite, or one lighting it</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    /// <param name="shader">Draws the faces, or null for the default</param>
    /// <param name="light">The sprite is light</param>
    private void QueueHalfWall3D(DrawingHandleWorld handle, Texture source, Color color, RendererMetaData sprite,
        Vector2i renderTargetSize, ShaderInstance? shader, bool light) {
        var tile = sprite.AtomTile;
        var origin = sprite.AtomBase;
        var height = _view3DWallHeight;
        var pixel = 1f / IconSize;
        var toCorner = new Vector2((sprite.HalfCorner3D & AtomDirection.East) != 0 ? 1 : -1,
            (sprite.HalfCorner3D & AtomDirection.North) != 0 ? 1 : -1);
        var center = origin + new Vector2(0.5f);
        var corner = center + toCorner / 2;
        var opposite = center - toCorner / 2;
        var alongX = new Vector2(opposite.X, corner.Y); // The corners between them, next to the cut
        var alongY = new Vector2(corner.X, opposite.Y);
        var halfPixel = toCorner * (pixel / 2);

        // The sides at the right angle
        var beside = tile + new Vector2i((int)toCorner.X, 0);
        if ((corner.X - _camPos.X) * toCorner.X < 0 && !IsSideHidden3D(tile, beside)) {
            var x = light && FacesSpace3D(beside) ? center.X : corner.X - halfPixel.X;

            QueueSide(alongY, corner, UVAt(alongY with { X = x }), UVAt(corner with { X = x }), null, null);
        }

        beside = tile + new Vector2i(0, (int)toCorner.Y);
        if ((corner.Y - _camPos.Y) * toCorner.Y < 0 && !IsSideHidden3D(tile, beside)) {
            var y = light && FacesSpace3D(beside) ? center.Y : corner.Y - halfPixel.Y;

            QueueSide(alongX, corner, UVAt(alongX with { Y = y }), UVAt(corner with { Y = y }), null, null);
        }

        var seesCut = Vector2.Dot(new Vector2(_camPos.X, _camPos.Y) - center, toCorner) < 0;
        if (seesCut) {
            if (light) {
                // The pixels one in from the diagonal, through their middles
                QueueSide(alongX, alongY, UVAt(alongX + new Vector2(3 * halfPixel.X, -halfPixel.Y)),
                    UVAt(alongY + new Vector2(-halfPixel.X, 3 * halfPixel.Y)), null, null);
            } else {
                // From the pixels along the diagonal at the top, into the wall
                var topX = alongX + halfPixel with { Y = -halfPixel.Y };
                var topY = alongY + halfPixel with { X = -halfPixel.X };
                var into = View3DCutDepth * pixel;

                QueueSide(alongX, alongY, UVAt(topX with { X = topX.X + toCorner.X * into }),
                    UVAt(topY with { Y = topY.Y + toCorner.Y * into }), UVAt(topX), UVAt(topY));
            }
        }

        if (!light) {
            for (var i = 0; i < 4; i++)
                _quadWorld[i] = new Vector3(_quadMap[i], height);

            QueueQuad3D(handle, source, shader, color, _quadWorld, _quadUV, renderTargetSize);
            return;
        }

        QueueTriangle(alongX, corner, alongY, height);
        if (seesCut) // Otherwise the wall hides it
            QueueTriangle(alongX, alongY, opposite, 0);

        return;

        void QueueSide(Vector2 from, Vector2 to, Vector2 fromBottom, Vector2 toBottom, Vector2? fromTop, Vector2? toTop) {
            _quadWorld[0] = new Vector3(from, 0);
            _quadWorld[1] = new Vector3(to, 0);
            _quadWorld[2] = new Vector3(to, height);
            _quadWorld[3] = new Vector3(from, height);
            _quadFaceUV[0] = fromBottom;
            _quadFaceUV[1] = toBottom;
            _quadFaceUV[2] = toTop ?? toBottom;
            _quadFaceUV[3] = fromTop ?? fromBottom;
            QueueQuad3D(handle, source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        }

        void QueueTriangle(Vector2 a, Vector2 b, Vector2 c, float z) {
            _quadWorld[0] = new Vector3(a, z);
            _quadWorld[1] = new Vector3(b, z);
            _quadWorld[2] = new Vector3(c, z);
            _quadWorld[3] = _quadWorld[2];
            _quadFaceUV[0] = UVAt(a);
            _quadFaceUV[1] = UVAt(b);
            _quadFaceUV[2] = UVAt(c);
            _quadFaceUV[3] = _quadFaceUV[2];
            QueueQuad3D(handle, source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        }

        // Where a point of the map is in the sprite, drawn flat in 2D
        Vector2 UVAt(Vector2 map) {
            var across = (map - _quadMap[0]) / (_quadMap[2] - _quadMap[0]);

            return _quadUV[0] + (_quadUV[2] - _quadUV[0]) * across;
        }
    }

    /// <summary>
    /// Queues one of a model's sprites: the boxes its 3D textures make, or without any, its 2D sprite on the fronts of its
    /// atom's boxes
    /// </summary>
    /// <param name="handle">Draws onto the current render target</param>
    /// <param name="source">The texture the 2D sprite is in, such as an atlas</param>
    /// <param name="uv">Where the 2D sprite is in <paramref name="source"/></param>
    /// <param name="size">The 2D sprite's size, in icon pixels</param>
    /// <param name="color">Multiplies the textures' colors</param>
    /// <param name="sprite">The model's sprite</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    /// <param name="shader">Draws the faces, or null for the default</param>
    private void QueueModel3D(DrawingHandleWorld handle, Texture source, Box2 uv, Vector2 size, Color color,
        RendererMetaData sprite, Vector2i renderTargetSize, ShaderInstance? shader) {
        for (var i = 0; i < 4; i++)
            _quadMap[i].Y -= sprite.ModelRise;

        if (sprite.Atom3D is { ModelHolds: true }) {
            QueueHeld3D(source, uv, size, color, sprite, renderTargetSize, shader);
            return;
        }

        var boxes = sprite.ModelParts!;
        var camera = CameraInModel(sprite);

        if (sprite.SpriteParts3D is not { } parts) {
            foreach (var box in boxes) {
                if (camera.Y < box.Footprint.Bottom)
                    QueueOnModelFront(handle, source, color, sprite, box, boxes.Count == 1, renderTargetSize, shader);
            }

            return;
        }

        _modelQueue.Clear();
        foreach (var faces in parts) {
            if (!sprite.ModelRails || IsRail3D(faces, sprite.ModelRest!.Value, camera))
                _modelQueue.Add((sprite.ModelBase ? faces : FindPart(boxes, faces.Number) ?? faces, faces));
        }

        // Each once it can't cover any that's left
        while (_modelQueue.Count > 0) {
            var next = 0;
            for (var i = 0; i < _modelQueue.Count; i++) {
                if (CoversOthers(i, camera))
                    continue;

                next = i;
                break;
            }

            var (box, faces) = _modelQueue[next];

            _modelQueue.RemoveAt(next);
            QueueModelPart(handle, source, uv, size, color, sprite, box, faces, camera, renderTargetSize, shader);
        }
    }

    private static Icon3DResource.Part? FindPart(List<Icon3DResource.Part> parts, int number) {
        foreach (var part in parts) {
            if (part.Number == number)
                return part;
        }

        return null;
    }

    /// <summary>
    /// The camera's position in a model's own coordinates: pixels right, back and up from its front-left corner, as seen
    /// from in front of it
    /// </summary>
    private Vector3 CameraInModel(RendererMetaData sprite) {
        var ground = new Vector2(_camPos.X, _camPos.Y) - sprite.ModelOrigin - sprite.ModelPivot;
        var point = TurnClockwise(ground, 4 - sprite.ModelFacing) + sprite.ModelPivot;

        return new Vector3(point, _camPos.Z - sprite.Lift3D) * IconSize;
    }

    /// <summary>
    /// Whether a box in <see cref="_modelQueue"/> could cover some of another one there
    /// </summary>
    private bool CoversOthers(int index, Vector3 camera) {
        var box = _modelQueue[index].Box;

        foreach (var (other, _) in _modelQueue) {
            if (other != box && box.CanCover(other, camera))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Paints a 2D sprite on the front of one of a model's boxes, where it would be drawn in 2D
    /// </summary>
    /// <param name="handle">Draws onto the current render target</param>
    /// <param name="source">The texture the sprite is in, such as an atlas</param>
    /// <param name="color">Multiplies the sprite's colors</param>
    /// <param name="sprite">The sprite</param>
    /// <param name="box">The box</param>
    /// <param name="whole">Paint all of it, even past the edges of the front</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    /// <param name="shader">Draws the sprite, or null for the default</param>
    private void QueueOnModelFront(DrawingHandleWorld handle, Texture source, Color color, RendererMetaData sprite,
        Icon3DResource.Part box, bool whole, Vector2i renderTargetSize, ShaderInstance? shader) {
        var front = box.Footprint.Bottom / IconSize;
        var corner = _quadMap[0] - sprite.ModelOrigin;
        var across = _quadMap[1] - _quadMap[0];
        var up = _quadMap[3] - _quadMap[0];

        if (whole || (across.X != 0 && across.Y != 0)) { // Turned sprites aren't cut, they go on the first box
            if (!whole && box != sprite.ModelParts![0])
                return;

            for (var i = 0; i < 4; i++) {
                var offset = _quadMap[i] - sprite.ModelOrigin;

                _quadWorld[i] = new Vector3(ModelToGround(sprite, offset with { Y = front }), offset.Y + sprite.Lift3D);
            }

            QueueQuad3D(handle, source, shader, color, _quadWorld, _quadUV, renderTargetSize);
            return;
        }

        if (across == Vector2.Zero || up == Vector2.Zero)
            return;

        var opposite = corner + across + up;
        var low = Vector2.Min(corner, opposite);
        var high = Vector2.Max(corner, opposite);
        foreach (var seen in box.FrontSeen) {
            var left = Math.Max(low.X, seen.Left / IconSize);
            var right = Math.Min(high.X, seen.Right / IconSize);
            var bottom = Math.Max(low.Y, seen.Bottom / IconSize);
            var top = Math.Min(high.Y, seen.Top / IconSize);
            if (left >= right || bottom >= top)
                continue;

            for (var i = 0; i < 4; i++) {
                var point = new Vector2(i is 0 or 3 ? left : right, i is 0 or 1 ? bottom : top);
                var into = point - corner;

                _quadWorld[i] = new Vector3(ModelToGround(sprite, point with { Y = front }), point.Y + sprite.Lift3D);
                _quadFaceUV[i] = _quadUV[0] +
                                 (_quadUV[1] - _quadUV[0]) * (Vector2.Dot(into, across) / across.LengthSquared()) +
                                 (_quadUV[3] - _quadUV[0]) * (Vector2.Dot(into, up) / up.LengthSquared());
            }

            QueueQuad3D(handle, source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        }
    }

    /// <summary>
    /// Queues the sides of one of a model's boxes that the camera sees
    /// </summary>
    /// <param name="handle">Draws onto the current render target</param>
    /// <param name="source">The texture the 2D sprite is in, such as an atlas</param>
    /// <param name="uv">Where the 2D sprite is in <paramref name="source"/></param>
    /// <param name="size">The 2D sprite's size, in icon pixels</param>
    /// <param name="color">Multiplies the textures' colors</param>
    /// <param name="sprite">The model's sprite</param>
    /// <param name="box">The box</param>
    /// <param name="faces">What to put on it: the box itself, or an overlay's 3D textures</param>
    /// <param name="camera">The camera's position in the model's own coordinates</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    /// <param name="shader">Draws the faces, or null for the default</param>
    /// <remarks>
    /// Each texture is as seen from straight in front of its face, upright, at one pixel per pixel of the map's icons.
    /// </remarks>
    private void QueueModelPart(DrawingHandleWorld handle, Texture source, Box2 uv, Vector2 size, Color color,
        RendererMetaData sprite, Icon3DResource.Part box, Icon3DResource.Part faces, Vector3 camera,
        Vector2i renderTargetSize, ShaderInstance? shader) {
        float x0 = box.Footprint.Left, x1 = box.Footprint.Right, y0 = box.Footprint.Bottom, y1 = box.Footprint.Top;
        float z0 = box.Bottom, z1 = box.Top;
        var flick = sprite.ModelBase ? sprite.Flick : null;
        var time = _gameTiming.CurTime - (flick?.StartTime ?? TimeSpan.Zero);
        var loop = flick == null;
        var front = faces[Icon3DFace.Front];
        FaceImage? frontImage = front != null ? new FaceImage(front.GetFrame(time, loop)) : null;

        // What fills the sides without a texture. Those of a box an overlay is painted on show the box.
        var isOwn = box == faces;
        FaceImage? fill = isOwn ? frontImage ?? (faces.Number == 1 ? new FaceImage(source, uv, size) : null) : null;

        void QueueFace(Icon3DResource.Face face, FaceImage image) {
            if (!isOwn && IsOverlayFaceHidden3D(sprite, box, face, camera))
                return;

            QueueModelFace(handle, sprite, image, color, shader, renderTargetSize);
        }

        if (camera.Y < y0) { // Front
            if (frontImage is { } image) {
                float bottom = image.Size.Y - z0, top = image.Size.Y - z1;

                SetModelCorner(0, x0, y0, z0, x0, bottom);
                SetModelCorner(1, x1, y0, z0, x1, bottom);
                SetModelCorner(2, x1, y0, z1, x1, top);
                SetModelCorner(3, x0, y0, z1, x0, top);
                QueueFace(front!, image);
            } else if (sprite.ModelBase && faces.Number == 1) {
                QueueOnModelFront(handle, source, color, sprite, box, true, renderTargetSize, shader);
            }
        }

        if (camera.X > x1) { // Right
            if ((faces[Icon3DFace.Right] ?? faces[Icon3DFace.Side]) is { } right) {
                var image = new FaceImage(right.GetFrame(time, loop));
                float bottom = image.Size.Y - z0, top = image.Size.Y - z1;

                SetModelCorner(0, x1, y0, z0, y0, bottom);
                SetModelCorner(1, x1, y1, z0, y1, bottom);
                SetModelCorner(2, x1, y1, z1, y1, top);
                SetModelCorner(3, x1, y0, z1, y0, top);
                QueueFace(right, image);
            } else if (fill is { } image) {
                QueueModelFill(handle, sprite, box, image, x1, y0, x1, y1, x1 - 0.5f, color, shader, renderTargetSize);
            }
        }

        if (camera.X < x0) { // Left
            if (faces[Icon3DFace.Left] is { } left) {
                var image = new FaceImage(left.GetFrame(time, loop));
                float bottom = image.Size.Y - z0, top = image.Size.Y - z1, width = image.Size.X;

                SetModelCorner(0, x0, y1, z0, width - y1, bottom);
                SetModelCorner(1, x0, y0, z0, width - y0, bottom);
                SetModelCorner(2, x0, y0, z1, width - y0, top);
                SetModelCorner(3, x0, y1, z1, width - y1, top);
                QueueFace(left, image);
            } else if (faces[Icon3DFace.Side] is { } side) { // The right side, mirrored
                var image = new FaceImage(side.GetFrame(time, loop));
                float bottom = image.Size.Y - z0, top = image.Size.Y - z1;

                SetModelCorner(0, x0, y1, z0, y1, bottom);
                SetModelCorner(1, x0, y0, z0, y0, bottom);
                SetModelCorner(2, x0, y0, z1, y0, top);
                SetModelCorner(3, x0, y1, z1, y1, top);
                QueueFace(side, image);
            } else if (fill is { } image) {
                QueueModelFill(handle, sprite, box, image, x0, y1, x0, y0, x0 + 0.5f, color, shader, renderTargetSize);
            }
        }

        if (camera.Y > y1) { // Back
            if (faces[Icon3DFace.Back] is { } back) {
                var image = new FaceImage(back.GetFrame(time, loop));
                float bottom = image.Size.Y - z0, top = image.Size.Y - z1, width = image.Size.X;

                SetModelCorner(0, x1, y1, z0, width - x1, bottom);
                SetModelCorner(1, x0, y1, z0, width - x0, bottom);
                SetModelCorner(2, x0, y1, z1, width - x0, top);
                SetModelCorner(3, x1, y1, z1, width - x1, top);
                QueueFace(back, image);
            } else if (isOwn && faces[Icon3DFace.Side] is { } side) { // The right side, as wide as the back
                var image = new FaceImage(side.GetFrame(time, loop));
                float bottom = image.Size.Y - z0, top = image.Size.Y - z1;

                SetModelCorner(0, x1, y1, z0, y0, bottom);
                SetModelCorner(1, x0, y1, z0, y1, bottom);
                SetModelCorner(2, x0, y1, z1, y1, top);
                SetModelCorner(3, x1, y1, z1, y0, top);
                QueueFace(side, image);
            } else if (fill is { } image) {
                QueueModelFill(handle, sprite, box, image, x1, y1, x0, y1, x0 + 0.5f, color, shader, renderTargetSize);
            }
        }

        if (camera.Z > z1) { // Top
            if (faces[Icon3DFace.Top] is { } topFace) {
                var image = new FaceImage(topFace.GetFrame(time, loop));
                var bottom = image.Size.Y;

                SetModelCorner(0, x0, y0, z1, x0, bottom - y0);
                SetModelCorner(1, x1, y0, z1, x1, bottom - y0);
                SetModelCorner(2, x1, y1, z1, x1, bottom - y1);
                SetModelCorner(3, x0, y1, z1, x0, bottom - y1);
                QueueFace(topFace, image);
            } else if (fill is { } image) {
                // The front's top row, carried back over the top
                var row = Math.Clamp(image.Size.Y - z1 + 0.5f, 0.5f, image.Size.Y - 0.5f);

                SetModelCorner(0, x0, y0, z1, x0, row);
                SetModelCorner(1, x1, y0, z1, x1, row);
                SetModelCorner(2, x1, y1, z1, x1, row);
                SetModelCorner(3, x0, y1, z1, x0, row);
                QueueModelFace(handle, sprite, image, color, shader, renderTargetSize);
            }
        }
    }

    /// <summary>
    /// Fills a side of a model's box with one column of its front, carried across it
    /// </summary>
    /// <param name="handle">Draws onto the current render target</param>
    /// <param name="sprite">The model's sprite</param>
    /// <param name="box">The box</param>
    /// <param name="image">The box's front</param>
    /// <param name="leftX">The side's left edge, as seen from outside the box: its X in the box's own coordinates</param>
    /// <param name="leftY">The side's left edge: its Y in the box's own coordinates</param>
    /// <param name="rightX">The side's right edge: its X in the box's own coordinates</param>
    /// <param name="rightY">The side's right edge: its Y in the box's own coordinates</param>
    /// <param name="column">The column of the front, in pixels from its left</param>
    /// <param name="color">Multiplies the front's colors</param>
    /// <param name="shader">Draws the side, or null for the default</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    private void QueueModelFill(DrawingHandleWorld handle, RendererMetaData sprite, Icon3DResource.Part box, FaceImage image,
        float leftX, float leftY, float rightX, float rightY, float column, Color color, ShaderInstance? shader,
        Vector2i renderTargetSize) {
        float bottom = image.Size.Y - box.Bottom, top = image.Size.Y - box.Top;

        SetModelCorner(0, leftX, leftY, box.Bottom, column, bottom);
        SetModelCorner(1, rightX, rightY, box.Bottom, column, bottom);
        SetModelCorner(2, rightX, rightY, box.Top, column, top);
        SetModelCorner(3, leftX, leftY, box.Top, column, top);
        QueueModelFace(handle, sprite, image, color, shader, renderTargetSize);
    }

    private void SetModelCorner(int corner, float x, float y, float z, float pixelX, float pixelY) {
        _modelCorners[corner] = new Vector3(x, y, z);
        _modelPixels[corner] = new Vector2(pixelX, pixelY);
    }

    /// <summary>
    /// Whether the model face set up with <see cref="SetModelCorner"/>, painted on one of its atom's boxes by an overlay, is
    /// mostly behind the others. Overlays are drawn after all of the boxes, or on another plane like the glow of screens.
    /// </summary>
    private bool IsOverlayFaceHidden3D(RendererMetaData sprite, Icon3DResource.Part box, Icon3DResource.Face face, Vector3 camera) {
        if (sprite.ModelParts!.Count == 1 || face.Opaque is not { } opaque)
            return false;

        var hidden = 0;
        for (var i = 0; i < 5; i++) { // Its middle, and halfway from there to each corner
            var pixel = new Vector2(
                MathHelper.Lerp(opaque.Left, opaque.Right, i == 0 ? 0.5f : i % 2 == 0 ? 0.25f : 0.75f),
                MathHelper.Lerp(opaque.Top, opaque.Bottom, i == 0 ? 0.5f : i < 3 ? 0.25f : 0.75f));
            var across = (pixel.X - _modelPixels[0].X) / (_modelPixels[1].X - _modelPixels[0].X);
            var up = (pixel.Y - _modelPixels[0].Y) / (_modelPixels[3].Y - _modelPixels[0].Y);
            var point = _modelCorners[0] + (_modelCorners[1] - _modelCorners[0]) * across + (_modelCorners[3] - _modelCorners[0]) * up;

            foreach (var other in sprite.ModelParts) {
                if (other != box && other.IsBetween(camera, point)) {
                    hidden++;
                    break;
                }
            }
        }

        return hidden >= 3;
    }

    /// <summary>
    /// Queues the model face set up with <see cref="SetModelCorner"/>
    /// </summary>
    private void QueueModelFace(DrawingHandleWorld handle, RendererMetaData sprite, FaceImage image, Color color,
        ShaderInstance? shader, Vector2i renderTargetSize) {
        for (var i = 0; i < 4; i++) {
            var corner = _modelCorners[i];

            _quadWorld[i] = new Vector3(ModelToGround(sprite, new Vector2(corner.X, corner.Y) / IconSize),
                corner.Z / IconSize + sprite.Lift3D);
            _quadFaceUV[i] = image.UVAt(_modelPixels[i]);
        }

        QueueQuad3D(handle, image.Source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
    }

    /// <summary>
    /// Whether the side of a box facing a tile faces space, which has no lighting, so the box's own lighting is dark along
    /// that edge. A tile that's only too dark to see has no lighting this frame either, but its side of a wall is dark.
    /// </summary>
    private bool FacesSpace3D(Vector2i tile) {
        return !_view3DLitTiles.ContainsKey(tile) && IsOpenTurf(tile);
    }

    /// <summary>
    /// Lights one side of a box with the edge of its tile's lighting sprite nearest that side, the same from the
    /// ground to the top
    /// </summary>
    /// <param name="handle">Draws onto the current render target</param>
    /// <param name="source">The texture the lighting sprite is in, such as an atlas</param>
    /// <param name="shader">Draws the side, or null for the default</param>
    /// <param name="color">Multiplies the lighting sprite's colors</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    /// <param name="uv">Where the lighting sprite is in <paramref name="source"/></param>
    /// <param name="height">The box's height, in tiles</param>
    /// <param name="edgeAxis">0 for an east or west side, 1 for a north or south side</param>
    /// <param name="takeMax">The side is on the east or north, rather than the west or south</param>
    /// <param name="ownLight">Light the side with the middle of the box's tile instead, see <see cref="FacesSpace3D"/></param>
    /// <param name="onGround">Where a corner of the sprite's quad meets the side, on the ground</param>
    private void QueueLightFace(DrawingHandleWorld handle, Texture source, ShaderInstance? shader, Color color,
        Vector2i renderTargetSize, Box2 uv, float height, int edgeAxis, bool takeMax, bool ownLight,
        Func<Vector2, Vector3> onGround) {
        // The two corners on that edge
        int first = -1, second = -1;
        for (var i = 0; i < 4; i++) {
            if (first == -1 || IsFurther(_quadMap[i], _quadMap[first])) {
                second = first;
                first = i;
            } else if (second == -1 || IsFurther(_quadMap[i], _quadMap[second])) {
                second = i;
            }
        }

        var firstCorner = _quadUV[first];
        var secondCorner = _quadUV[second];
        if (ownLight) { // Halfway to the opposite edge. Its corners are next to these ones, going round the quad.
            firstCorner = Vector2.Lerp(firstCorner, _quadUV[(second + 2) % 4], 0.5f);
            secondCorner = Vector2.Lerp(secondCorner, _quadUV[(first + 2) % 4], 0.5f);
        }

        // Half a texel in from the edge, so it doesn't pick up the next icon in the atlas
        var uvCenter = uv.Center;
        var inset = 1f / Math.Max(1f, MathF.Max(uv.Width * source.Width, uv.Height * source.Height));
        var firstUV = Vector2.Lerp(firstCorner, uvCenter, inset);
        var secondUV = Vector2.Lerp(secondCorner, uvCenter, inset);
        var firstGround = onGround(_quadMap[first]);
        var secondGround = onGround(_quadMap[second]);
        var up = new Vector3(0, 0, height);

        _quadWorld[0] = firstGround;
        _quadWorld[1] = secondGround;
        _quadWorld[2] = secondGround + up;
        _quadWorld[3] = firstGround + up;
        _quadFaceUV[0] = firstUV;
        _quadFaceUV[1] = secondUV;
        _quadFaceUV[2] = secondUV;
        _quadFaceUV[3] = firstUV;
        QueueQuad3D(handle, source, shader, color, _quadWorld, _quadFaceUV, renderTargetSize);
        return;

        bool IsFurther(Vector2 a, Vector2 b) {
            var valueA = edgeAxis == 0 ? a.X : a.Y;
            var valueB = edgeAxis == 0 ? b.X : b.Y;
            return takeMax ? valueA > valueB : valueA < valueB;
        }
    }

    /// <summary>
    /// Queues the sprite with its corners in <see cref="_quadWorld"/> and <see cref="_quadUV"/>, in pieces about the size of
    /// a tile. Textures are drawn onto a quad without regard to distance, so on a larger one they'd be well out of place.
    /// </summary>
    private void QueueInPieces3D(DrawingHandleWorld handle, Texture source, ShaderInstance? shader, Color color,
        Vector2i renderTargetSize) {
        const int maxPieces = 16; // Each way

        var columns = Math.Clamp((int)MathF.Round((_quadWorld[1] - _quadWorld[0]).Length()), 1, maxPieces);
        var rows = Math.Clamp((int)MathF.Round((_quadWorld[3] - _quadWorld[0]).Length()), 1, maxPieces);
        if (columns == 1 && rows == 1) {
            QueueQuad3D(handle, source, shader, color, _quadWorld, _quadUV, renderTargetSize);
            return;
        }

        for (var row = 0; row < rows; row++) {
            for (var column = 0; column < columns; column++) {
                SetCorner(0, column, row);
                SetCorner(1, column + 1, row);
                SetCorner(2, column + 1, row + 1);
                SetCorner(3, column, row + 1);
                QueueQuad3D(handle, source, shader, color, _quadPiece, _quadFaceUV, renderTargetSize);
            }
        }

        return;

        void SetCorner(int corner, int column, int row) {
            var across = (float)column / columns;
            var up = (float)row / rows;

            _quadPiece[corner] = _quadWorld[0] + (_quadWorld[1] - _quadWorld[0]) * across + (_quadWorld[3] - _quadWorld[0]) * up;
            _quadFaceUV[corner] = _quadUV[0] + (_quadUV[1] - _quadUV[0]) * across + (_quadUV[3] - _quadUV[0]) * up;
        }
    }

    /// <summary>
    /// Queues a quad with corners in the 3D world, to be drawn with the others that share its texture and shader
    /// </summary>
    private void QueueQuad3D(DrawingHandleWorld handle, Texture source, ShaderInstance? shader, Color color,
        Vector3[] corners, Vector2[] uvs, Vector2i renderTargetSize) {
        Array.Fill(_quadColors, color);
        QueueQuad3D(handle, source, shader, _quadColors, corners, uvs, renderTargetSize);
    }

    private void QueueQuad3D(DrawingHandleWorld handle, Texture source, ShaderInstance? shader, Color[] colors,
        Vector3[] corners, Vector2[] uvs, Vector2i renderTargetSize) {
        var projected = _quadProjected;
        for (var i = 0; i < 4; i++) {
            if (!Project3D(corners[i], out var point, out _))
                return;

            projected[i] = MapToRenderTarget(point, renderTargetSize) * _drawScale;
        }

        if (_view3DVertices.Count > 0 &&
            (_view3DBatchTexture != source || _view3DBatchShader != shader || _view3DVertices.Count >= View3DMaxBatchVertices))
            FlushView3D(handle);

        _view3DBatchTexture = source;
        _view3DBatchShader = shader;
        _view3DVertices.Add(new(projected[0], uvs[0], colors[0]));
        _view3DVertices.Add(new(projected[1], uvs[1], colors[1]));
        _view3DVertices.Add(new(projected[2], uvs[2], colors[2]));
        _view3DVertices.Add(new(projected[0], uvs[0], colors[0]));
        _view3DVertices.Add(new(projected[2], uvs[2], colors[2]));
        _view3DVertices.Add(new(projected[3], uvs[3], colors[3]));
    }

    /// <summary>
    /// Draws the queued 3D quads. Anything else drawn onto the same render target must come after this.
    /// </summary>
    public void FlushView3D(DrawingHandleWorld handle) {
        FlushRelief3D(handle);
        FlushHeld3D(handle);
        if (_view3DVertices.Count == 0)
            return;

        handle.UseShader(_view3DBatchShader);
        handle.SetTransform(Matrix3x2.Identity);
        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _view3DBatchTexture!,
            CollectionsMarshal.AsSpan(_view3DVertices));
        _view3DVertices.Clear();
        _view3DBatchTexture = null;
        _view3DBatchShader = null;
    }

    /// <summary>
    /// The texture DrawPrimitives() can draw, and the texture coordinates of this texture within it
    /// </summary>
    private static Texture GetSourceTexture(Texture texture, out Box2 uv) {
        if (texture is AtlasTexture atlas) {
            var sourceSize = atlas.SourceTexture.Size;
            float width = sourceSize.X, height = sourceSize.Y;
            var region = atlas.SubRegion;

            // Just inside its edges, or rounding would show a pixel of the icon next to it here and there
            region = new UIBox2(region.Left + 0.02f, region.Top + 0.02f, region.Right - 0.02f, region.Bottom - 0.02f);
            uv = new Box2(region.Left / width, (height - region.Bottom) / height, region.Right / width,
                (height - region.Top) / height);
            return atlas.SourceTexture;
        }

        uv = new Box2(0, 0, 1, 1);
        return texture;
    }
}

/// <summary>
/// Turns directions and smoothing junctions a quarter turn at a time, for the 3D view
/// </summary>
public static class View3DTurn {
    /// <summary>
    /// Turns a direction clockwise as seen from above (north to east), or counterclockwise for negative turns.
    /// Up and down stay.
    /// </summary>
    public static AtomDirection TurnDirection(AtomDirection direction, int quarterTurns) {
        return (AtomDirection)TurnMask((int)direction, quarterTurns);
    }

    /// <summary>
    /// The direction of a step from one tile to another next to it
    /// </summary>
    public static AtomDirection DirectionOf(Vector2i step) {
        return (step.X > 0 ? AtomDirection.East : step.X < 0 ? AtomDirection.West : AtomDirection.None) |
               (step.Y > 0 ? AtomDirection.North : step.Y < 0 ? AtomDirection.South : AtomDirection.None);
    }

    /// <summary>
    /// Turns a bitmask of directions (north 1, south 2, east 4, west 8), as <see cref="TurnDirection"/>
    /// </summary>
    public static int TurnMask(int mask, int quarterTurns) {
        quarterTurns = (quarterTurns % 4 + 4) % 4;

        var cardinals = mask & 0xF;
        for (var i = 0; i < quarterTurns; i++) {
            cardinals = ((cardinals & 1) != 0 ? 4 : 0) // North to east
                        | ((cardinals & 4) != 0 ? 2 : 0) // East to south
                        | ((cardinals & 2) != 0 ? 8 : 0) // South to west
                        | ((cardinals & 8) != 0 ? 1 : 0); // West to north
        }

        return (mask & ~0xF) | cardinals;
    }

    /// <summary>
    /// Turns a smoothing junction icon state, see <see cref="SpriteJoins.TrySplitJunction"/>
    /// </summary>
    /// <returns>The turned junction's icon state if the icon has it, else the same icon state</returns>
    public static string? TurnJunction(DMIResource dmi, string? iconState, int quarterTurns) {
        if (quarterTurns % 4 == 0 || !SpriteJoins.TrySplitJunction(iconState, dmi.HasState, out var prefix, out var junction))
            return iconState;

        var turned = prefix + TurnMask(junction, quarterTurns).ToString(CultureInfo.InvariantCulture);
        return dmi.HasState(turned) ? turned : iconState;
    }
}

/// <summary>
/// Turns the 3D view on and off and turns its camera, for the "view3d" console command, the ".view3d" client command
/// and the [ and ] keys
/// </summary>
public static class View3DControls {
    public const string Usage = "view3d [on|off|cw|ccw|follow [on|off]|reload]";

    /// <summary>
    /// Runs the command's arguments
    /// </summary>
    /// <returns>What it did, or why it didn't</returns>
    public static string Run(IConfigurationManager config, IReadOnlyList<string> args) {
        var argument = args.Count > 0 ? args[0].ToLowerInvariant() : null;

        switch (argument) {
            case null:
                return SetEnabled(config, !config.GetCVar(OpenDreamCVars.View3D));
            case "on" or "1" or "true":
                return SetEnabled(config, true);
            case "off" or "0" or "false":
                return SetEnabled(config, false);
            case "cw" or "clockwise" or "right":
                return Turn(config, 1);
            case "ccw" or "counterclockwise" or "anticlockwise" or "left":
                return Turn(config, -1);
            case "follow":
                var follow = args.Count < 2
                    ? !config.GetCVar(OpenDreamCVars.View3DFollow)
                    : args[1].ToLowerInvariant() is "on" or "1" or "true";
                config.SetCVar(OpenDreamCVars.View3DFollow, follow);
                return $"3D camera {(follow ? "follows the way you face" : "stays put")}";
            case "reload":
                IoCManager.Resolve<IDreamResourceManager>().ReloadIcon3Ds();
                return "Asking the server for the 3D textures again";
            default:
                return $"Usage: {Usage}";
        }
    }

    /// <summary>
    /// Turns the camera a quarter turn at a time, clockwise as seen from above, and stops it following the player
    /// </summary>
    public static string Turn(IConfigurationManager config, int quarterTurns) {
        config.SetCVar(OpenDreamCVars.View3DFollow, false);

        var heading = ((config.GetCVar(OpenDreamCVars.View3DHeading) + quarterTurns) % 4 + 4) % 4;
        config.SetCVar(OpenDreamCVars.View3DHeading, heading);
        return $"3D camera looks {heading switch { 0 => "north", 1 => "east", 2 => "south", _ => "west" }}";
    }

    private static string SetEnabled(IConfigurationManager config, bool enabled) {
        config.SetCVar(OpenDreamCVars.View3D, enabled);
        return $"3D view {(enabled ? "on" : "off")}";
    }
}

public sealed class View3DCommand : IConsoleCommand {
    // ReSharper disable once StringLiteralTypo
    public string Command => "view3d";
    public string Description => "Toggle drawing the map through a tilted 3D camera, or turn its camera";
    public string Help => View3DControls.Usage;

    public void Execute(IConsoleShell shell, string argStr, string[] args) {
        shell.WriteLine(View3DControls.Run(IoCManager.Resolve<IConfigurationManager>(), args));
    }
}
