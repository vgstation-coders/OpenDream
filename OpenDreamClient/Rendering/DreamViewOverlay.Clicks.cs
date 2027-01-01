using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared;

namespace OpenDreamClient.Rendering;

/// <summary>
/// Finds the sprite under the mouse. Only once it's asked for, what the last frame drew goes through the code that draws it
/// again, but each shape goes on a list (<see cref="ClickMap"/>) instead of the screen.
/// </summary>
/// <remarks>
/// The mouse map (togglemouseoverlay) is that same pass drawn instead, each sprite in the color that stands for it.
/// </remarks>
internal sealed partial class DreamViewOverlay {
    [Dependency] private TextureMasks _textureMasks = default!;

    private readonly ClickMap _clickMap = new();
    private readonly Vector2[] _clickCorners = new Vector2[4], _clickUVs = new Vector2[4];

    /// <summary>The view the last frame drew, if it was drawn to the end: its size in icon pixels and what it shows</summary>
    private (Vector2i Size, Box2 WorldAABB)? _clickableView;

    /// <summary>Whether <see cref="_clickMap"/> has what the last frame drew</summary>
    private bool _clickMapFilled;

    /// <summary>What can be clicked is going on <see cref="_clickMap"/>, so nothing is to be drawn</summary>
    private bool _fillingClickMap;

    /// <summary>
    /// Whether the screen objects that let the mouse through go on <see cref="_clickMap"/> too. They're only needed while a
    /// button is held, and there may be many.
    /// </summary>
    public bool FindsHiddenFromMouse { get; private set; }

    private Texture? _clickableWhite;

    /// <summary>
    /// What the render target being drawn onto is made of, if it's for one sprite or a KEEP_TOGETHER group
    /// </summary>
    private TextureLayers? _drawnLayers;

    /// <summary>Those <see cref="RentLayers"/> made, and how many of them this frame uses</summary>
    private readonly List<TextureLayers> _rentedLayers = new();
    private int _rentedLayersUsed;

    /// <summary>
    /// The layers of a render target drawn this frame, with none yet. They're used again in the next.
    /// </summary>
    private TextureLayers RentLayers() {
        if (_rentedLayersUsed == _rentedLayers.Count)
            _rentedLayers.Add(new TextureLayers());

        var layers = _rentedLayers[_rentedLayersUsed++];
        layers.Clear();
        return layers;
    }

    /// <summary>
    /// The sprite that clicks at a point of the view go to, as the last frame drew it
    /// </summary>
    /// <param name="viewPosition">In icon pixels, down from the view's top-left</param>
    public RendererMetaData? FindSpriteAt(Vector2 viewPosition) {
        if (_clickableView is not { } view)
            return null;

        if (!_clickMapFilled)
            FillClickMap(view.Size, view.WorldAABB, false);

        return _clickMap.Find((viewPosition * ViewScale).Floored(), PrepareClick(viewPosition, view.Size), _textureMasks);
    }

    /// <summary>
    /// The sprites at a point of the view that clicks go to or may go to by now, from front to back (<see cref="ClickMap.FindStack"/>)
    /// </summary>
    /// <param name="viewPosition">In icon pixels, down from the view's top-left</param>
    public List<(RendererMetaData Sprite, bool LetsMouseThrough)> FindSpriteStackAt(Vector2 viewPosition) {
        List<(RendererMetaData, bool)> stack = new();
        if (_clickableView is not { } view)
            return stack;

        if (!_clickMapFilled || !FindsHiddenFromMouse)
            FillClickMap(view.Size, view.WorldAABB, true);

        _clickMap.FindStack((viewPosition * ViewScale).Floored(), PrepareClick(viewPosition, view.Size), _textureMasks, stack);
        return stack;
    }

    /// <returns>Whether the point is in shadow</returns>
    private bool PrepareClick(Vector2 viewPosition, Vector2i viewSize) {
        // OpenGL ES can't read textures back
        _textureMasks.CanReadBack = !_configurationManager.GetCVar(CVars.DisplayCompat);
        return _shadowMaskActive && IsInShadow(viewPosition.Floored(), viewSize);
    }

    private void FillClickMap(Vector2i size, Box2 worldAABB, bool withHidden) {
        using var _ = _prof.Group("fill click map");

        FindsHiddenFromMouse = withHidden;
        _clickMapFilled = true;
        _clickMap.Clear();
        _clickableWhite = SourceTexture.Find(Texture.White, out var _);
        _fillingClickMap = true;
        _drawScale = ViewScale; // In the pixels that were drawn
        try {
            // Nothing uses the handle, as nothing is drawn
            DrawClickable(null!, size, worldAABB);
        } catch (Exception e) {
            _sawmill.Error($"Error occurred while finding what can be clicked. Error details:\n{e.Message}\n{e.StackTrace}");
        } finally {
            _fillingClickMap = false;
            _drawScale = 1;
        }
    }

    /// <summary>
    /// Draws what can be clicked on each plane onto the mouse map, or puts it on the click map
    /// </summary>
    private void DrawClickable(DrawingHandleWorld handle, Vector2i size, Box2 worldAABB) {
        foreach (var plane in PlanesInOrder())
            plane.DrawClickable(handle, this, size, worldAABB);
    }

    /// <summary>
    /// The color to draw a sprite in for it to be clicked
    /// </summary>
    public Color GetClickColor(RendererMetaData sprite, bool letsMouseThrough) {
        return _clickMap.AddSprite(sprite, letsMouseThrough);
    }

    /// <summary>
    /// Puts a quad on the click map that shows a whole texture
    /// </summary>
    /// <param name="drawMatrix">From the quad's pixels, up from its bottom-left, to the view's</param>
    /// <param name="isTransformed">It's drawn as a <see cref="TransformedQuad"/></param>
    private void AddClickable(Texture texture, Vector2 size, Matrix3x2 drawMatrix, Color color, ShaderInstance? shader, bool isTransformed) {
        var source = SourceTexture.Find(texture, out var uv);

        _clickCorners[0] = Vector2.Transform(Vector2.Zero, drawMatrix);
        _clickCorners[1] = Vector2.Transform(size with { Y = 0 }, drawMatrix);
        _clickCorners[2] = Vector2.Transform(size, drawMatrix);
        _clickCorners[3] = Vector2.Transform(size with { X = 0 }, drawMatrix);
        _clickUVs[0] = uv.BottomLeft;
        _clickUVs[1] = uv.BottomRight;
        _clickUVs[2] = uv.TopRight;
        _clickUVs[3] = uv.TopLeft;
        AddClickable(source, _clickCorners, _clickUVs, color, shader, isTransformed);
    }

    private void AddClickable(Texture source, Vector2[] corners, Vector2[] uvs, Color color, ShaderInstance? shader, bool isTransformed = false) {
        _clickMap.AddQuad(corners, uvs, source == _clickableWhite ? null : source, color, shader == _shadowMaskedBlockColorInstance, isTransformed);
    }

    /// <summary>
    /// Whether line-of-sight shadows hide an icon pixel of the 2D view (opendream.pixel_shadows)
    /// </summary>
    /// <param name="pixel">Down from the view's top-left</param>
    /// <param name="viewSize">The view's size, in icon pixels</param>
    private bool IsInShadow(Vector2i pixel, Vector2i viewSize) {
        var middle = pixel + new Vector2(0.5f);

        // Later triangles of the mask cover earlier ones
        for (var i = _shadowVertices.Count - 3; i >= 0; i -= 3) {
            if (ClickMap.TryFindWeights(middle, Corner(i), Corner(i + 1), Corner(i + 2), out _, out _))
                return _shadowVertices[i].Color.R < 0.5f;
        }

        return true;

        // The mask's positions go up from the view's bottom-left
        Vector2 Corner(int index) {
            var position = _shadowVertices[index].Position;

            return ClickMap.Snap(position with { Y = viewSize.Y - position.Y });
        }
    }

    /// <summary>
    /// Notes down a sprite drawn onto <see cref="_drawnLayers"/>
    /// </summary>
    private void AddDrawnLayer(RendererMetaData sprite, Texture texture, Matrix3x2 drawMatrix, float alpha) {
        if (!string.IsNullOrWhiteSpace(sprite.Maptext)) // Clicks go through text
            return;

        switch (sprite.BlendMode) {
            case BlendMode.Default or BlendMode.Overlay or BlendMode.Add:
                if (alpha > 0)
                    _drawnLayers!.Add(texture, sprite.DrawnLayers, drawMatrix);
                break;
            case BlendMode.InsertOverlay: // Only shows where something else does
                break;
            default:
                _drawnLayers!.SetUnknown();
                break;
        }
    }
}
