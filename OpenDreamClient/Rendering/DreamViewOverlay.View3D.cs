using System.Linq;
using OpenDreamClient.Rendering.View3D;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Map.Components;

namespace OpenDreamClient.Rendering;

// What ties the 3D view (opendream.view3d, see DreamView3D) to the overlay
internal sealed partial class DreamViewOverlay : IView3DOverlay {
    /// <summary>
    /// Draws the map through a tilted camera, while it's on
    /// </summary>
    public DreamView3D View3D { get; }

    private readonly DrawVertexUV2DColor[] _transformedVertices = new DrawVertexUV2DColor[4];

    /// <summary>
    /// How many render target pixels each icon pixel of the planes is drawn as: opendream.view3d_full_resolution has them drawn
    /// at the map's on-screen resolution
    /// </summary>
    public int ViewScale { get; private set; } = 1;

    /// <summary>
    /// What's being drawn is scaled up this much: <see cref="ViewScale"/> on a plane, and 1 on anything else
    /// </summary>
    private int _drawScale = 1;

    /// <summary>
    /// The shader that fills a sprite's shape with the light on it
    /// </summary>
    private readonly ShaderInstance _silhouetteInstance;

    private readonly List<RendererMetaData> _reflected = new();

    /// <summary>
    /// The tiles whose visibility is worked out and whose turfs are drawn: the view, or what the 3D camera sees
    /// </summary>
    private ViewRange _tileViewRange;

    ViewRange IView3DOverlay.View => _interfaceManager.View;
    Dictionary<int, DreamPlane> IView3DOverlay.Planes => Planes;
    ShaderInstance IView3DOverlay.BlockColorInstance => BlockColorInstance;
    ShaderInstance IView3DOverlay.IconInstance => IconInstance;
    int IView3DOverlay.DrawScale => _drawScale;
    bool IView3DOverlay.IsFillingClickMap => _fillingClickMap;

    /// <summary>
    /// Sets up the 3D view for this frame, or turns it off
    /// </summary>
    /// <param name="worldAABB">The part of the map the 2D view shows</param>
    /// <param name="eyeTile">The tile in its middle</param>
    /// <param name="eye">What the camera is on, whose dir it may follow</param>
    private void BeginView3D(Box2 worldAABB, Vector2i eyeTile, EntityUid eye) {
        if (!View3D.IsEnabled || _entityManager.System<ClientVerbSystem>().IsInLobby()) {
            View3D.Stop();
            _tileViewRange = _interfaceManager.View;
            return;
        }

        _spriteQuery.TryGetComponent(eye, out var eyeSprite);
        View3D.BeginFrame(worldAABB, eyeTile, eyeSprite?.Icon.Appearance?.Direction);
        _tileViewRange = View3D.TileRange;
    }

    /// <summary>
    /// Finds the lighting plane, so the map atoms on it can be laid on the ground. It's above the player's mob, or the
    /// mob wouldn't be lit: lower planes that multiply (vgstation13's space parallax) only darken what's under the map.
    /// Its plane master multiplies. If none does, it adds or subtracts: vgstation13's night vision goggles have the light
    /// added, and the inverted eyes of its mushroom people subtracted.
    /// </summary>
    /// <returns>The plane, or int.MaxValue if there's none, and how it's blended with what's below</returns>
    private (int Plane, BlendMode Blend) FindLightingPlane(EntityUid? mob) {
        int multiplied = int.MaxValue, other = int.MaxValue;
        var otherBlend = BlendMode.Multiply;
        var above = int.MinValue;
        if (_spriteQuery.TryGetComponent(mob, out var mobSprite) && mobSprite.Icon.Appearance is { } mobAppearance)
            above = ResolvePlane(mobAppearance.Plane);

        foreach (var uid in _screenOverlaySystem.ScreenObjects) {
            if (!_spriteQuery.TryGetComponent(uid, out var sprite) || sprite.ScreenLocation is not { MapControl: null })
                continue; // Other map controls, such as a camera's, have plane masters of their own

            var appearance = sprite.Icon.Appearance;
            if (appearance == null || (appearance.AppearanceFlags & AppearanceFlags.PlaneMaster) == 0)
                continue;

            var plane = ResolvePlane(appearance.Plane);
            if (plane <= above)
                continue;

            if (appearance.BlendMode == BlendMode.Multiply) {
                multiplied = Math.Min(multiplied, plane);
            } else if (appearance.BlendMode is BlendMode.Add or BlendMode.Subtract && plane < other) {
                other = plane;
                otherBlend = appearance.BlendMode;
            }
        }

        return multiplied != int.MaxValue ? (multiplied, BlendMode.Multiply) : (other, otherBlend);
    }

    /// <summary>
    /// A plane with FLOAT_PLANE taken off, as it is for anything without a parent
    /// </summary>
    public static int ResolvePlane(int plane) => plane < -10000 ? plane + 32767 : plane;

    /// <summary>
    /// Starts drawing a plane's sprites onto its render target, which may be bigger than one pixel per icon pixel
    /// </summary>
    /// <param name="handle">Draws onto the render target</param>
    /// <param name="renderTargetSize">The render target's size</param>
    /// <param name="plane">The plane</param>
    /// <returns>The size to draw the sprites as, in icon pixels</returns>
    public Vector2i BeginPlaneDraw(DrawingHandleWorld handle, Vector2i renderTargetSize, DreamPlane plane) {
        _drawScale = ViewScale;

        var size = renderTargetSize / ViewScale;
        if (View3D.IsActive)
            View3D.BeginPlane(handle, size, plane);
        return size;
    }

    /// <param name="handle">Draws onto the plane's render target</param>
    /// <param name="size">What <see cref="BeginPlaneDraw"/> returned</param>
    public void EndPlaneDraw(DrawingHandleWorld handle, Vector2i size) {
        if (View3D.IsActive)
            View3D.EndPlane(handle, size);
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
    /// <param name="shader">Draws the quad, or null to draw it like an icon</param>
    /// <param name="project3D">Drawn onto a plane, rather than a render_target or KEEP_TOGETHER group</param>
    public void DrawSpriteQuad(DrawingHandleWorld handle, Texture texture, Vector2 size, Matrix3x2 drawMatrix, Color color,
        RendererMetaData sprite, Vector2i renderTargetSize, ShaderInstance? shader, bool project3D) {
        if (View3D.IsActive) {
            if (project3D && View3D.TryDraw(handle, texture, size, drawMatrix, color, sprite, renderTargetSize, shader))
                return;

            View3D.Flush();
            if (project3D)
                drawMatrix = View3D.MoveCard(drawMatrix, sprite, renderTargetSize);
        }

        if (project3D && View3D.IsActive && !_fillingClickMap && sprite.View3D.IsWading) {
            handle.UseShader(shader ?? IconInstance);
            if (View3D.TryDrawWading(handle, texture, size, drawMatrix, color, sprite, renderTargetSize, isPicture: shader != _silhouetteInstance))
                return;
        }

        if (_drawScale != 1)
            drawMatrix *= Matrix3x2.CreateScale(_drawScale);

        var isTransformed = !sprite.TransformToApply.IsIdentity && TransformedQuad.IsNeeded(size, drawMatrix);
        if (_fillingClickMap) {
            AddClickable(texture, size, drawMatrix, color, shader, isTransformed);
            return;
        }

        handle.UseShader(shader ?? IconInstance);
        if (isTransformed) {
            var source = SourceTexture.Find(texture, out var uv, inset: 0);
            if (TransformedQuad.TryGetVertices(size, drawMatrix, uv, color, _transformedVertices)) {
                handle.SetTransform(Matrix3x2.Identity);
                handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, source, _transformedVertices);
            }

            return;
        }

        handle.SetTransform(drawMatrix);
        handle.DrawTextureRect(texture, Box2.FromDimensions(Vector2.Zero, size), color);
    }

    /// <summary>
    /// Has the 3D view's water show what's below it, and what it reflects, which is drawn here. Comes before the plane the water
    /// is on.
    /// </summary>
    /// <param name="handle">Draws onto the planes below</param>
    /// <param name="worldAABB">The part of the map the 2D view shows</param>
    /// <param name="scene">The planes below</param>
    private void PrepareWater(DrawingHandleWorld handle, Box2 worldAABB, IRenderTexture scene) {
        if (!View3D.FindReflected(_reflected))
            return;

        var target = _renderTargetPool.Rent(scene.Size);
        _renderTargetPool.ReturnAtEndOfFrame(target);
        handle.RenderInRenderTarget(target, () => {
            _drawScale = ViewScale;
            View3D.BeginReflections();
            foreach (var sprite in _reflected) {
                if (!sprite.OnlyInShadow && !sprite.HasRenderSource)
                    DrawIcon(handle, target.Size / ViewScale, sprite, -worldAABB.BottomLeft, project3D: true);
            }

            View3D.EndReflections();
            _drawScale = 1;
        }, new Color());

        View3D.SetWaterPictures(scene.Texture, target.Texture);
    }

    /// <summary>
    /// The planes from the lowest up, with the 3D view's own plane (<see cref="WorldPlane"/>) in its place
    /// </summary>
    private IEnumerable<DreamPlane> PlanesInOrder() {
        var world = View3D.World.Plane;

        foreach (var planeIndex in Planes.Keys.Order()) {
            if (world != null && planeIndex >= View3D.World.InsertBefore) {
                yield return world;
                world = null;
            }

            yield return Planes[planeIndex];
        }

        if (world != null)
            yield return world;
    }

    RendererMetaData IView3DOverlay.RentRendererMetaData() => RentRendererMetaData();
    Color IView3DOverlay.LightmapAt(Vector2 position) => LightmapAt(position);
    bool IView3DOverlay.IsTileDrawn(ViewAlgorithm.Tile tile) => IsTileDrawn(tile);
    bool IView3DOverlay.IsTileLit(ViewAlgorithm.Tile tile) => IsTileLit(tile);

    void IView3DOverlay.AddClickable(Texture source, Vector2[] corners, Vector2[] uvs, Color color, ShaderInstance? shader) =>
        AddClickable(source, corners, uvs, color, shader);

    bool IView3DOverlay.IsMouseMapShader(ShaderInstance? shader) {
        return shader != null && (shader == BlockColorInstance || shader == _shadowMaskedBlockColorInstance);
    }

    DreamIcon? IView3DOverlay.FindIcon(EntityUid uid) {
        return _spriteQuery.TryGetComponent(uid, out var sprite) ? sprite.Icon : null;
    }

    int IView3DOverlay.FindTurfId(Entity<MapGridComponent> map, Vector2i tile) {
        return _mapSystem.GetTileRef(map, map.Comp, tile).Tile.TypeId;
    }

    ImmutableAppearance? IView3DOverlay.FindTurfAppearance(int id) {
        return _appearanceSystem.GetTurfIcon((uint)id).Appearance;
    }

    (Vector2i Box, Vector2i Lines) IView3DOverlay.MeasureMaptext(RendererMetaData maptext) {
        var box = MaptextBoxSize(maptext);

        return (box, _mapTextTextures.GetLineSize(maptext.Maptext!, box, _interfaceManager.DefaultMap?.MapTextDefaults ?? default));
    }
}
