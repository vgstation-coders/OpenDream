using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Timing;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Draws the water in view as one surface (water.swsl), over what lies on the ground and under what stands up. It shows what's
/// in it bent by the waves, and what stands beside it upside down. What stands in it is sunk into it.
/// </summary>
internal sealed class WaterDrawer {
    /// <summary>
    /// How far below the ground the surface is, in tiles
    /// </summary>
    public const float Level = 0.12f;

    /// <summary>
    /// How far away from what's reflected its reflection can be, in tiles for each tile it's tall
    /// </summary>
    private const float Reach = 1.4f;

    /// <summary>
    /// How much of something shows through the water, right below the surface
    /// </summary>
    private const float ShownBelow = 0.6f;

    /// <summary>
    /// How much less of it shows for each pixel further down
    /// </summary>
    private const float FadeBelow = 0.045f;

    /// <summary>
    /// What's below the surface is drawn with this many rows of pixels at a time, each moved by the waves
    /// </summary>
    private const int RowsAtOnce = 2;

    private static readonly Color ColorBelow = new(0.62f, 0.86f, 0.9f);

    /// <summary>
    /// What's drawn is upside down, for the reflections
    /// </summary>
    public bool IsMirroring { get; private set; }

    /// <summary>
    /// Has the color that the water's plane gets, and is sorted among what stands up, though nothing's drawn for it
    /// </summary>
    private RendererMetaData? _surface;

    private readonly IView3DOverlay _overlay;
    private readonly QuadBatch _batch;
    private readonly View3DCamera _camera;
    private readonly ClientView3DRulesManager _rules;
    private readonly View3DTiles _tiles;
    private readonly WaterTiles _water;
    private readonly IClyde _clyde;
    private readonly IGameTiming _timing;
    private readonly ShaderInstance _shader;

    private readonly WaterRipples _ripples = new();
    private readonly HashSet<Vector2i> _shown = new();
    private Texture? _waves;
    private Texture? _scene, _reflections;

    public WaterDrawer(IView3DOverlay overlay, QuadBatch batch, View3DCamera camera, ClientView3DRulesManager rules, View3DTiles tiles,
        WaterTiles water, IClyde clyde, IGameTiming timing, ShaderInstance shader) {
        _overlay = overlay;
        _batch = batch;
        _camera = camera;
        _rules = rules;
        _tiles = tiles;
        _water = water;
        _clyde = clyde;
        _timing = timing;
        _shader = shader;
    }

    /// <summary>
    /// Forgets the last frame's sprites and textures
    /// </summary>
    public void Clear() {
        _surface = null;
        _scene = null;
        _reflections = null;
        IsMirroring = false;
    }

    /// <summary>
    /// Lets go of everything, when the 3D view is turned off
    /// </summary>
    public void Dispose() {
        Clear();
        _ripples.Clear();
        _water.Dispose();
    }

    /// <summary>
    /// Gets ready to draw the water, once all of it and what's in it is known
    /// </summary>
    public void Prepare() {
        _water.Fill();
        if (!_water.IsInView)
            return;

        _ripples.Update(_timing.RealTime.TotalSeconds, _water.FieldCorner);
        _surface = _overlay.RentRendererMetaData();
        _surface.Plane = _water.Plane;
        _surface.View3D.Kind = View3DKind.Water;
        _surface.View3D.Depth = float.MaxValue;
        _overlay.Sprites.Add(_surface);
    }

    /// <summary>
    /// Sinks what stands in the water into it
    /// </summary>
    public void Sink(RendererMetaData sprite) {
        var placed = sprite.View3D;
        if (!_water.IsInView || placed.Kind != View3DKind.Upright || sprite.IsScreen || placed.Atom is not { } atom ||
            placed.Lift != 0 || atom.Plane > _rules.Current.WadePlane || _tiles.Boxes.Contains(placed.AtomTile))
            return;

        var depth = _water.WadeDepthAt(placed.Ground);
        if (depth <= 0)
            return;

        placed.Lift = -depth;
        placed.IsWading = true;
        if (sprite == atom && atom.TransformToApply.IsIdentity)
            _ripples.Note(atom.Uid, placed.Ground, _timing.RealTime.TotalSeconds);
    }

    /// <summary>
    /// Whether what stands somewhere could be reflected in water that's in view: there's some between it and the camera, as far
    /// as its reflection reaches
    /// </summary>
    public bool IsReflected(RendererMetaData sprite) {
        var placed = sprite.View3D;
        if (!placed.StandsUp || placed.Kind is View3DKind.BlockLight || placed.Seen != View3DSeen.Normally || sprite.IsScreen)
            return false;

        var size = (Vector2)(sprite.MainIcon?.DMI?.IconSize ?? new Vector2i(_camera.IconSize, _camera.IconSize)) / _camera.IconSize;
        var reach = (int)MathF.Ceiling(Math.Max(size.Y, _rules.Current.WallHeight) * Reach);
        var side = (int)MathF.Ceiling((size.X - 1) / 2);
        for (var back = 0; back <= reach; back++) {
            for (var across = -side; across <= side; across++) {
                var beside = placed.Ground + _camera.Right * across - _camera.Forward * back - placed.AtomBase;
                if (_water.Tiles.Contains(placed.AtomTile + beside.Floored()))
                    return true;
            }
        }

        return false;
    }

    /// <summary>Starts drawing reflections, instead of what's reflected</summary>
    public void BeginReflections() {
        IsMirroring = true;
    }

    public void EndReflections() {
        IsMirroring = false;
    }

    /// <summary>
    /// Sets what the water shows
    /// </summary>
    /// <param name="scene">What's below it, as big as what the water is drawn onto</param>
    /// <param name="reflections">What <see cref="IsReflected"/>, upside down</param>
    public void SetPictures(Texture scene, Texture reflections) {
        _scene = scene;
        _reflections = reflections;
    }

    /// <summary>
    /// Draws the surface
    /// </summary>
    public void Draw() {
        if (_surface is not { } surface || _scene is not { } scene || _water.Field is not { } field)
            return;

        _waves ??= GeneratedTextures.CreateWaves(_clyde);
        SetParameters(surface, field);

        _shown.Clear();
        foreach (var tile in _water.Tiles) {
            for (var y = -1; y <= 1; y++) {
                for (var x = -1; x <= 1; x++) { // Its edge goes a bit over the land beside it
                    var beside = tile + new Vector2i(x, y);
                    if ((x == 0 && y == 0) || !_water.IsWater(beside))
                        _shown.Add(beside);
                }
            }
        }

        foreach (var tile in _shown)
            QueueTile(_water.CornerOf(tile), scene);

        _batch.Flush();
    }

    /// <summary>
    /// The height that what's reflected is mirrored at, for a point that isn't mirrored
    /// </summary>
    public static float Mirror(float height) => -2 * Level - height;

    /// <summary>
    /// Mirrors a card that's drawn where it stands
    /// </summary>
    /// <param name="drawMatrix">Draws it onto a render target</param>
    /// <param name="sprite">The card</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    public Matrix3x2 MirrorCard(Matrix3x2 drawMatrix, RendererMetaData sprite, Vector2i renderTargetSize) {
        return drawMatrix * new Matrix3x2(1, 0, 0, -1, 0, 2 * FindWaterline(sprite, renderTargetSize));
    }

    /// <summary>
    /// Draws a card that stands in the water: what's above the surface as it is, and what's below it paler the further down it
    /// is, and moved from side to side
    /// </summary>
    /// <param name="handle">Draws onto the current render target, with the shader set</param>
    /// <param name="texture">The card's texture</param>
    /// <param name="size">Its size, in icon pixels</param>
    /// <param name="drawMatrix">Places it on the render target</param>
    /// <param name="color">Multiplies its colors</param>
    /// <param name="sprite">The card</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    /// <param name="isPicture">It's drawn in its colors, rather than as a shape for the light on it</param>
    /// <returns>Whether it was drawn. Cards that are turned aren't.</returns>
    public bool TryDrawWading(DrawingHandleWorld handle, Texture texture, Vector2 size, Matrix3x2 drawMatrix, Color color,
        RendererMetaData sprite, Vector2i renderTargetSize, bool isPicture) {
        if (drawMatrix.M12 != 0 || drawMatrix.M21 != 0 || drawMatrix.M22 == 0)
            return false;

        // Rows are counted up from the one at its feet, which is the top one of its texture if it's upside down
        var isUpsideDown = drawMatrix.M22 > 0 != IsMirroring;
        var (feet, rowHeight) = isUpsideDown ? (drawMatrix.M32 + size.Y * drawMatrix.M22, -drawMatrix.M22) : (drawMatrix.M32, drawMatrix.M22);
        var waterline = FindWaterline(sprite, renderTargetSize);
        var below = (int)Math.Clamp(MathF.Round((waterline - feet) / rowHeight), 0, size.Y);

        handle.SetTransform(drawMatrix * Matrix3x2.CreateScale(_overlay.DrawScale));
        if (below < size.Y)
            DrawRows(below, size.Y, 0, color);

        if (IsMirroring)
            return true;

        var time = (float)(_timing.RealTime.TotalSeconds % 1000);
        for (var row = below; row > 0; row -= RowsAtOnce) {
            var bottom = Math.Max(0, row - RowsAtOnce);
            var depth = below - row;
            var shown = ShownBelow - depth * FadeBelow;
            if (shown <= 0)
                break;

            var sway = MathF.Sin(time * 2.6f + depth * 0.7f + sprite.View3D.Ground.X * 3) * Math.Min(1.2f, 0.4f + depth * 0.12f);
            var tint = isPicture ? color * ColorBelow : color;
            DrawRows(bottom, row, sway, tint.WithAlpha(color.A * shown));
        }

        return true;

        void DrawRows(float from, float to, float shift, Color rowColor) {
            var (bottom, top) = isUpsideDown ? (size.Y - to, size.Y - from) : (from, to);

            handle.DrawTextureRectRegion(texture, new Box2(shift, bottom, size.X + shift, top), rowColor,
                new UIBox2(0, size.Y - top, size.X, size.Y - bottom));
        }
    }

    /// <summary>
    /// How far down a render target the surface is where a card stands, in icon pixels
    /// </summary>
    private float FindWaterline(RendererMetaData sprite, Vector2i renderTargetSize) {
        _camera.Project(new Vector3(sprite.View3D.Ground, -Level), out var projected, out _);
        return _camera.MapToTarget(projected, renderTargetSize).Y;
    }

    private void QueueTile(Vector2 corner, Texture scene) {
        for (var i = 0; i < 4; i++) {
            var point = new Vector3(corner + new Vector2(i is 1 or 2 ? 1 : 0, i is 2 or 3 ? 1 : 0), 0);
            if (!_camera.Project(point, out var projected, out _))
                return;

            // Goes evenly over the screen, unlike where on the ground this is
            _batch.SetCorner(i, point, projected - _camera.ScreenCenter);
        }

        _batch.Queue(scene, _shader, Color.White);
    }

    private void SetParameters(RendererMetaData surface, Texture field) {
        var lens = _camera.Lens;

        _shader.SetParameter("field", field);
        _shader.SetParameter("waves", _waves!);
        _shader.SetParameter("reflections", _reflections ?? Texture.Transparent);
        _shader.SetParameter("lens", new Vector4(lens.X, lens.Y, lens.Z, Level));
        _shader.SetParameter("cameraGround", _camera.GroundPosition - _water.FieldCorner);
        _shader.SetParameter("cameraForward", _camera.Forward);
        _shader.SetParameter("fieldTile", (Vector2)_water.FieldTile);
        _shader.SetParameter("iconSize", (float)_camera.IconSize);
        _shader.SetParameter("drawScale", (float)_overlay.DrawScale);

        // What client.color and the plane master do to it
        var matrix = surface.ColorMatrixToApply;
        var color = surface.ColorToApply.WithAlpha(1f);
        matrix = surface.ClientColor?.AddTo(matrix, ref color) ?? ColorMatrix.WithColor(matrix, color);
        _shader.SetParameter("colorMatrix", matrix.GetMatrix4());
        _shader.SetParameter("offsetVector", matrix.GetOffsetVector());
        var plane = surface.PlaneColor?.Matrix ?? ColorMatrix.Identity;
        _shader.SetParameter("hasPlaneColor", surface.PlaneColor != null);
        _shader.SetParameter("planeColorMatrix", plane.GetMatrix4());
        _shader.SetParameter("planeColorOffset", plane.GetOffsetVector());

        _shader.SetParameter("rippleCount", _ripples.Count);
        _shader.SetParameter("rippleMiddles", _ripples.Middles);
        _shader.SetParameter("rippleStates", _ripples.States);
    }
}
