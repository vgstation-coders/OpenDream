using OpenDreamClient.Resources;
using OpenDreamShared;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// opendream.view3d, which isn't BYOND behaviour: the map is drawn through a tilted perspective camera, which can turn
/// to look along any of the four directions.
/// </summary>
/// <remarks>
/// The map is still drawn sprite by sprite onto its planes by <see cref="DreamViewOverlay"/>, the same as in 2D, so plane
/// masters, blend modes, colours, filters and the lighting plane all keep working. Only where each sprite lands changes:
/// <list type="bullet">
/// <item>What lies flat (turfs, pipes, lighting) is laid on the ground, each corner put through the camera.</item>
/// <item>What stands up (objects, mobs) is a card standing where its sprite's bottom edge is, facing the camera. A card
/// is all the same distance from the camera, so it's the 2D sprite scaled and moved.</item>
/// <item>A card whose pixel offset puts it on a wall instead hangs flat against that wall's side.</item>
/// <item>Opaque atoms (walls, closed doors), and the see-through ones <see cref="View3DRules.Boxes"/> picks (windows, open
/// doors, girders), are boxes. Their sprite is drawn on the top and on each side the camera can see. A see-through one whose
/// sprite only fills a strip along an edge of its tile (side windows) is a thin panel on that edge.</item>
/// <item>Gratings (grilles) are a single sheet across their tile, to be seen through. So are curtains without 3D
/// textures.</item>
/// <item>An atom whose icon has 3D textures for its icon state is a box made from them
/// (<see cref="Resources.ResourceTypes.Icon3DResource"/>).</item>
/// <item>Pipes and cables with no floor over them stand out of the ground, rounded (<see cref="SpriteRelief"/>).</item>
/// <item>Bare plating is lower than a finished floor, with the pipes and cables on it (<see cref="UnderFloor"/>). What
/// stands there is as high up as on a floor.</item>
/// <item>What's on a table or a bed is lifted onto it. Whoever lies on a bed turns with it.</item>
/// </list>
/// Cards and what hangs on walls show the dir, and the smoothing junction, that faces the camera, so they stay put in
/// the world as the camera turns.
/// <para>
/// Each frame, the overlay goes through these steps:
/// <list type="number">
/// <item><see cref="BeginFrame"/> sets up the <see cref="View3DCamera"/>, which says which tiles to draw.</item>
/// <item><see cref="Classify"/> is called for each map atom as its sprites are collected: <see cref="AtomClassifier"/>
/// decides how it's drawn, and <see cref="ModelLayout"/> lays out those with 3D textures.</item>
/// <item><see cref="Arrange"/> comes once all of them are known: <see cref="Fog"/> covers what the player can't see, and
/// <see cref="SpritePlacer"/> hangs, lifts and sorts the rest by what's around them.</item>
/// <item><see cref="World"/> takes the sprites that stand up from the planes they're on in 2D.</item>
/// <item>As each plane is drawn, <see cref="GroundDrawer"/> adds what goes under and between its sprites, and
/// <see cref="TryDraw"/> hands each sprite to the drawer of its shape. Those put quads of the 3D world in the
/// <see cref="QuadBatch"/>. The click map is filled the same way.</item>
/// </list>
/// </para>
/// </remarks>
internal sealed class DreamView3D {
    /// <summary>The player has turned the 3D view on</summary>
    public bool IsEnabled => _settings.Enabled;

    /// <summary>
    /// The map is being drawn through the 3D view's camera this frame
    /// </summary>
    public bool IsActive { get; private set; }

    /// <summary>
    /// The planes are to be drawn at the map's on-screen resolution. Scaled up from one pixel per icon pixel, the
    /// perspective's resampling shows as big crawling pixels whenever anything moves.
    /// </summary>
    public bool WantsFullResolution => IsActive && _settings.FullResolution;

    /// <summary>The tiles the camera sees, centred on the eye</summary>
    public ViewRange TileRange => _tiles.Range;

    /// <inheritdoc cref="View3DTiles.LightingPlane"/>
    public int LightingPlane => _tiles.LightingPlane;

    public View3DSight Sight { get; }
    public WorldPlane World { get; }

    private readonly IView3DOverlay _overlay;
    private readonly IConfigurationManager _configuration;
    private readonly IGameTiming _timing;

    private readonly View3DSettings _settings;
    private readonly ClientView3DRulesManager _rules;
    private readonly View3DCamera _camera = new();

    /// <summary>
    /// The camera, for drawing something that covers the ground
    /// </summary>
    public DreamViewOverlay.GroundCamera GroundCamera => _camera.Ground;
    private readonly View3DTiles _tiles = new();
    private readonly TurfMatcher _openTurfs;
    private readonly TurfMatcher _bareFloors;
    private readonly TurfMatcher _clearFloors;
    private readonly TurfMatcher _waterTurfs;
    private readonly TurfMatcher _deepWaterTurfs;

    private readonly ModelIcons _icons;
    private readonly ModelLayout _models;
    private readonly AtomClassifier _classifier;
    private readonly Fog _fog;
    private readonly SpritePlacer _placer;
    private readonly GroundDrawer _ground;
    private readonly ReliefShapes _reliefShapes;

    private readonly QuadBatch _batch;
    private readonly SpriteQuad _quad = new();
    private readonly SheetDrawer _sheetDrawer;
    private readonly ReliefDrawer _reliefDrawer;
    private readonly BoxSides _sides;
    private readonly ModelDrawer _modelDrawer;
    private readonly PanelDrawer _panelDrawer;
    private readonly FenceDrawer _fenceDrawer;
    private readonly GratingDrawer _gratingDrawer;
    private readonly WallDrawer _wallDrawer;
    private readonly HalfWallDrawer _halfWallDrawer;
    private readonly DoorDrawer _doorDrawer;
    private readonly TableDrawer _tableDrawer;
    private readonly FlapDrawer _flapDrawer;
    private readonly WaterTiles _waterTiles;
    private readonly WaterDrawer _water;

    /// <param name="overlay">Draws the map</param>
    /// <param name="rules">Has what the game says about itself</param>
    /// <param name="cvars">Keeps the settings up to date</param>
    /// <param name="configuration">Has the settings</param>
    /// <param name="resources">Loads 3D textures</param>
    /// <param name="timing">Moves the camera, and plays the textures' animations</param>
    /// <param name="clyde">Makes render targets and textures</param>
    /// <param name="textureMasks">Told which pixels of the textures made can be clicked</param>
    /// <param name="silhouette">A shader that fills a sprite's shape with a color</param>
    /// <param name="water">water.swsl</param>
    /// <param name="onViewChanged">The camera may see other tiles now</param>
    public DreamView3D(IView3DOverlay overlay, ClientView3DRulesManager rules, ConfigurationMultiSubscriptionBuilder cvars,
        IConfigurationManager configuration, IDreamResourceManager resources, IGameTiming timing, IClyde clyde,
        TextureMasks textureMasks, ShaderInstance silhouette, ShaderInstance water, Action onViewChanged) {
        _overlay = overlay;
        _rules = rules;
        _configuration = configuration;
        _timing = timing;
        _settings = new(cvars, onViewChanged);

        _batch = new(overlay, _camera);
        _openTurfs = new(overlay, _rules, list => list.OpenTurfs);
        _bareFloors = new(overlay, _rules, list => list.BareFloors);
        _clearFloors = new(overlay, _rules, list => list.ClearFloors);
        _waterTurfs = new(overlay, _rules, list => list.Water);
        _deepWaterTurfs = new(overlay, _rules, list => list.DeepWater);
        Sight = new(_tiles);
        World = new(overlay, _tiles, clyde);

        _icons = new(resources);
        _models = new(overlay, _rules, _tiles, _icons);
        var shadows = new CardShadows(_batch, _camera, _settings, _tiles, clyde);
        var underFloor = new UnderFloor(_camera, _rules, _settings, _tiles, _bareFloors, _clearFloors);
        _waterTiles = new(overlay, _rules, _settings, _tiles, _waterTurfs, _deepWaterTurfs, clyde);
        _water = new(overlay, _batch, _camera, _rules, _tiles, _waterTiles, clyde, timing, water);
        _classifier = new(overlay, _rules, _tiles, Sight, _icons, _models, shadows, underFloor, _waterTiles);

        var lighting = new TileLighting(overlay, _tiles, _openTurfs);
        _fog = new(overlay, _camera, _rules, _tiles, Sight, _openTurfs, lighting);
        _placer = new(overlay, _camera, _rules, _tiles, underFloor, _water);

        _sides = new(_camera, _tiles, _fog);
        var holes = new HoleDrawer(overlay, _batch, _camera, _rules, _tiles);
        _reliefShapes = new(overlay, _rules, _tiles, textureMasks, clyde);
        _sheetDrawer = new(overlay, _batch, _camera, _tiles, _fog, holes);
        _reliefDrawer = new(_batch, _camera, _reliefShapes, holes);
        _modelDrawer = new(_camera, new ModelFaces(_batch, _camera, timing));
        _panelDrawer = new(overlay, _batch, _camera, _rules, _tiles);
        _fenceDrawer = new(_batch, _camera, _tiles);
        _gratingDrawer = new(_batch, _camera, _rules, _tiles);
        _wallDrawer = new(_batch, _rules, _tiles, _sides, lighting);
        _halfWallDrawer = new(_batch, _camera, _rules, _tiles, _sides, lighting);
        _doorDrawer = new(_batch, _camera, _rules, _tiles, _sides);
        _tableDrawer = new(_batch, _camera, _rules, _tiles);
        _flapDrawer = new(_batch, _camera, _rules);

        var fogDrawer = new FogDrawer(overlay, _batch, _rules, _tiles, _fog, clyde, timing);
        var shade = new ShadeDrawer(overlay, _batch, _settings, _tiles, Sight, _openTurfs, lighting, _fog, fogDrawer);
        var standing = new StandingLight(overlay, _camera, _tiles, lighting, silhouette);
        _ground = new(overlay, _tiles, World, _fog, fogDrawer, shade, shadows, standing, _modelDrawer, _reliefDrawer, holes, _water);
    }

    /// <summary>
    /// Starts a frame that's drawn in 3D, and sets up the camera
    /// </summary>
    /// <param name="view">The part of the map the 2D view shows</param>
    /// <param name="eyeTile">The tile in its middle</param>
    /// <param name="eyeDirection">The way the player's mob faces, for the camera to follow</param>
    public void BeginFrame(Box2 view, Vector2i eyeTile, AtomDirection? eyeDirection) {
        IsActive = true;
        // Following changes the player's setting, so the camera stays put when they stop it
        if (_settings.Follow && eyeDirection is { } direction && View3DTurn.HeadingOf(direction) is { } heading &&
            heading != _settings.Heading)
            _configuration.SetCVar(OpenDreamCVars.View3DHeading, heading);

        _camera.TurnTowards(_settings.Heading, (float)_timing.RealFrameTime.TotalSeconds);
        _camera.SetUp(view, _overlay.IconSize, _settings.Tilt, _settings.Distance, _settings.Framing);
        _tiles.Begin(eyeTile, _camera.TileRange(_overlay.View));
        _icons.Begin();
        _models.Begin();
        _waterTiles.Begin();
        _fog.Clear();
        ForgetSprites();
    }

    /// <summary>
    /// Goes back to 2D, from this frame on
    /// </summary>
    public void Stop() {
        if (!IsActive)
            return;

        IsActive = false;
        _camera.ForgetHeading();
        _tiles.Clear();
        _models.Clear();
        _fog.Clear();
        ForgetSprites();
        _water.Dispose();
        Sight.Deactivate();
        World.Dispose();
    }

    /// <summary>
    /// Lets go of the last frame's sprites, which the overlay uses again for others. Quads are only still waiting if an
    /// exception cut that frame short.
    /// </summary>
    private void ForgetSprites() {
        _placer.Clear();
        _ground.Clear();
        _reliefShapes.Clear();
        _reliefDrawer.Clear();
        _modelDrawer.Clear();
        _water.Clear();
        _batch.Clear();
    }

    /// <summary>
    /// Readies for map atoms to be collected
    /// </summary>
    /// <param name="map">The map they're on</param>
    /// <param name="visibility">What's known about the tiles in <see cref="TileRange"/></param>
    /// <param name="lighting">See <see cref="View3DTiles.LightingPlane"/> and <see cref="View3DTiles.LightingBlend"/></param>
    public void BeginCollecting(Entity<MapGridComponent> map, ViewAlgorithm.Tile?[,] visibility, (int Plane, BlendMode Blend) lighting) {
        _tiles.Visibility = visibility;
        _tiles.LightingPlane = lighting.Plane;
        _tiles.LightingBlend = lighting.Blend;
        _openTurfs.Begin(map);
        _bareFloors.Begin(map);
        _clearFloors.Begin(map);
        _waterTurfs.Begin(map);
        _deepWaterTurfs.Begin(map);
    }

    /// <inheritdoc cref="AtomClassifier.Classify"/>
    public void Classify(int firstSprite, Vector2 atomBase, Vector2i tile, bool isTurf, bool opaque, bool outOfSight = false) {
        _classifier.Classify(firstSprite, atomBase, tile, isTurf, opaque, outOfSight);
    }

    /// <summary>
    /// Puts everything in its place, once all the sprites are collected and before they're sorted
    /// </summary>
    /// <param name="eyeTileCorner">The bottom-left corner of the eye's tile, in map coordinates</param>
    /// <param name="seesAll">The player sees every turf, or none, so there's no fog</param>
    public void Arrange(Vector2 eyeTileCorner, bool seesAll) {
        if (_settings.Fog && !seesAll)
            _fog.Lay(eyeTileCorner);

        _placer.Place();
        _water.Prepare();
    }

    /// <summary>
    /// The sprites that are reflected in the water, far to near. None if there's no water in view.
    /// </summary>
    /// <param name="reflected">Gets them</param>
    /// <returns>Whether there's any water in view</returns>
    public bool FindReflected(List<RendererMetaData> reflected) {
        reflected.Clear();
        if (!IsActive || !_waterTiles.IsInView)
            return false;

        foreach (var sprite in World.Plane!.Sprites) {
            if (_water.IsReflected(sprite))
                reflected.Add(sprite);
        }

        return true;
    }

    /// <summary>
    /// Has sprites drawn as the water reflects them, until <see cref="EndReflections"/>
    /// </summary>
    public void BeginReflections() {
        _water.BeginReflections();
        _batch.IsMirrored = true;
    }

    public void EndReflections() {
        Flush();
        _batch.IsMirrored = false;
        _water.EndReflections();
    }

    /// <inheritdoc cref="WaterDrawer.SetPictures"/>
    public void SetWaterPictures(Texture scene, Texture reflections) {
        _water.SetPictures(scene, reflections);
    }

    /// <summary>
    /// Draws a card that stands in water, unless it's one that's drawn like any other
    /// </summary>
    /// <inheritdoc cref="WaterDrawer.TryDrawWading"/>
    public bool TryDrawWading(DrawingHandleWorld handle, Texture texture, Vector2 size, Matrix3x2 drawMatrix, Color color,
        RendererMetaData sprite, Vector2i renderTargetSize, bool isPicture) {
        return sprite.View3D.IsWading &&
               _water.TryDrawWading(handle, texture, size, drawMatrix, color, sprite, renderTargetSize, isPicture);
    }

    /// <summary>
    /// Draws what goes under a plane's sprites
    /// </summary>
    /// <param name="handle">Draws onto the plane's render target</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    /// <param name="plane">The plane</param>
    public void BeginPlane(DrawingHandleWorld handle, Vector2i renderTargetSize, DreamPlane plane) {
        _batch.SetTarget(handle, renderTargetSize);
        _reliefDrawer.IsMouseMap = false;
        _ground.Begin(plane);
    }

    /// <summary>
    /// Draws what goes under what can be clicked on a plane, or puts it on the click map
    /// </summary>
    /// <inheritdoc cref="BeginPlane"/>
    public void BeginMouseMap(DrawingHandleWorld handle, Vector2i renderTargetSize, DreamPlane plane) {
        _batch.SetTarget(handle, renderTargetSize);
        _reliefDrawer.IsMouseMap = true;
        _ground.BeginMouseMap(plane);
    }

    /// <summary>
    /// Draws what goes between a sprite of a plane and the ones before it
    /// </summary>
    public void DrawBehind(DrawingHandleWorld handle, Vector2i renderTargetSize, RendererMetaData sprite) {
        _ground.DrawBehind(handle, renderTargetSize, sprite);
    }

    /// <summary>
    /// Draws what's left to draw on a plane or its mouse map, after its sprites
    /// </summary>
    public void EndPlane(DrawingHandleWorld handle, Vector2i renderTargetSize) {
        _ground.End(handle, renderTargetSize);
        Flush();
    }

    /// <summary>
    /// Draws a sprite in the 3D world, unless it only needs its 2D drawing moved: <see cref="MoveCard"/>
    /// </summary>
    /// <param name="handle">Draws onto the current render target</param>
    /// <param name="texture">The sprite's texture</param>
    /// <param name="size">The sprite's size, in icon pixels</param>
    /// <param name="drawMatrix">Places it in 2D, see <see cref="DreamViewOverlay.CalculateDrawingMatrix"/></param>
    /// <param name="color">Multiplies the texture's colors</param>
    /// <param name="sprite">The sprite</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    /// <param name="shader">Draws it, or null for the default</param>
    /// <returns>Whether it was drawn</returns>
    public bool TryDraw(DrawingHandleWorld handle, Texture texture, Vector2 size, Matrix3x2 drawMatrix, Color color,
        RendererMetaData sprite, Vector2i renderTargetSize, ShaderInstance? shader) {
        if (sprite.View3D.Kind is View3DKind.None or View3DKind.Upright or View3DKind.Text)
            return false;

        var quad = _quad;
        _batch.SetTarget(handle, renderTargetSize);
        quad.Set(sprite, texture, size, color, shader);
        quad.Corners[0] = _camera.TargetToMap(Vector2.Transform(Vector2.Zero, drawMatrix), renderTargetSize);
        quad.Corners[1] = _camera.TargetToMap(Vector2.Transform(size with { Y = 0 }, drawMatrix), renderTargetSize);
        quad.Corners[2] = _camera.TargetToMap(Vector2.Transform(size, drawMatrix), renderTargetSize);
        quad.Corners[3] = _camera.TargetToMap(Vector2.Transform(size with { X = 0 }, drawMatrix), renderTargetSize);

        _modelDrawer.Flush(sprite);
        if (sprite.View3D.Kind == View3DKind.Relief && _reliefDrawer.Draw(quad))
            return true;

        _reliefDrawer.Flush();
        switch (sprite.View3D.Kind) {
            case View3DKind.Flat or View3DKind.Relief:
                _sheetDrawer.DrawFlat(quad);
                break;
            case View3DKind.Lying:
                _sheetDrawer.DrawLying(quad);
                break;
            case View3DKind.Mounted:
                _sheetDrawer.DrawMounted(quad);
                break;
            case View3DKind.Model when sprite.Plane > _tiles.LightingPlane && sprite.View3D.Box == View3DBox.Doorway &&
                                       _sides.IsFrontHidden(sprite.View3D):
                break; // The glow on a door that's opening. It would show through the fog and walls in front, drawn before it.
            case View3DKind.Model:
                _modelDrawer.Draw(quad);
                break;
            case View3DKind.Panel:
                _panelDrawer.Draw(quad);
                break;
            case View3DKind.Fence:
                _fenceDrawer.Draw(quad);
                break;
            case View3DKind.Grating:
                _gratingDrawer.Draw(quad);
                break;
            default:
                DrawBox(quad);
                break;
        }

        return true;
    }

    private void DrawBox(SpriteQuad quad) {
        switch (quad.Sprite.View3D.Box) {
            case View3DBox.Table:
                _tableDrawer.Draw(quad);
                break;
            case View3DBox.Flap:
                _flapDrawer.Draw(quad);
                break;
            case View3DBox.Curtain:
                _gratingDrawer.DrawCurtainLight(quad);
                break;
            case View3DBox.Door:
                _doorDrawer.Draw(quad);
                break;
            case View3DBox.Half:
                _halfWallDrawer.Draw(quad);
                break;
            default:
                _wallDrawer.Draw(quad);
                break;
        }
    }

    /// <summary>
    /// Draws the quads that are waiting. Anything else drawn onto the same render target must come after this.
    /// </summary>
    public void Flush() {
        if (!IsActive)
            return;

        _reliefDrawer.Flush();
        _modelDrawer.Flush();
        _batch.Flush();
    }

    /// <summary>
    /// Moves a sprite's 2D drawing to where it shows in 3D: text to over its atom, and anything else as if it stood up. Exact
    /// for cards, since one facing the camera is all the same distance from it.
    /// </summary>
    /// <param name="drawMatrix">Places it in 2D</param>
    /// <param name="sprite">The sprite</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    public Matrix3x2 MoveCard(Matrix3x2 drawMatrix, RendererMetaData sprite, Vector2i renderTargetSize) {
        var card = sprite.View3D;

        if (card.Kind == View3DKind.None)
            return drawMatrix;
        if (card.Kind == View3DKind.Text)
            return drawMatrix * Matrix3x2.CreateTranslation(card.TextShift.X * _camera.IconSize, -card.TextShift.Y * _camera.IconSize);
        if (!_camera.Project(card.Foot, out var foot, out var scale))
            return drawMatrix * Matrix3x2.CreateScale(0);

        var from = _camera.MapToTarget(card.Anchor2D, renderTargetSize);
        var to = _camera.MapToTarget(foot, renderTargetSize);
        drawMatrix *= new Matrix3x2(scale, 0, 0, scale, to.X - scale * from.X, to.Y - scale * from.Y);
        return _water.IsMirroring ? _water.MirrorCard(drawMatrix, sprite, renderTargetSize) : drawMatrix;
    }

    /// <summary>
    /// The point on the ground shown at a point of the view
    /// </summary>
    /// <param name="viewPosition">The point, in the 2D view's map coordinates</param>
    /// <returns>Null if the 3D view is off, or the point shows no ground</returns>
    public Vector2? ScreenToGround(Vector2 viewPosition) {
        return IsActive ? _camera.ScreenToGround(viewPosition) : null;
    }

    /// <summary>
    /// The point of a sprite's 2D drawing that shows at a point of the view
    /// </summary>
    /// <param name="sprite">The sprite, as this frame drew it</param>
    /// <param name="viewPosition">The point, in the 2D view's map coordinates</param>
    public Vector2 Unproject(RendererMetaData sprite, Vector2 viewPosition) {
        var drawn = sprite.View3D;
        if (!IsActive || drawn.Kind == View3DKind.None)
            return viewPosition;

        // A hung card is near enough to facing the camera for working out where on it was clicked
        if (drawn.Kind is View3DKind.Upright or View3DKind.Mounted) {
            return _camera.Project(drawn.Foot, out var foot, out var scale)
                ? drawn.Anchor2D + (viewPosition - foot) / scale
                : viewPosition;
        }

        if (_camera.ScreenToGround(viewPosition) is not { } ground)
            return viewPosition;

        if (drawn.Kind == View3DKind.Lying) // Up at the bed's top, turned back from how the bed faces
            return drawn.ModelOrigin + drawn.GroundToModel(_camera.RaiseTo(drawn.Lift, ground)) - drawn.LyingShift;

        if (drawn.Box == View3DBox.Table) {
            // Up at the table's top, which shows the rows of its sprite above its front edge
            var onTop = Vector2.Clamp(_camera.RaiseTo(_rules.Current.TableHeight, ground) - drawn.AtomBase, Vector2.Zero, new Vector2(0.99f));
            var front = _rules.Current.TableFront / (float)_camera.IconSize;

            return drawn.AtomBase + onTop with { Y = front + onTop.Y * (1 - front) };
        }

        // The whole tile of bare plating can be clicked at the height of the floor, but the pipes on it are further down
        return drawn is { Lift: < 0, IsTurf: false } ? _camera.RaiseTo(drawn.Lift, ground) : ground;
    }
}
