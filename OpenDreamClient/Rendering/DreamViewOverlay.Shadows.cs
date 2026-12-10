using System.Runtime.InteropServices;
using OpenDreamShared;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;

namespace OpenDreamClient.Rendering;

/// <summary>
/// opendream.pixel_shadows, which isn't BYOND behaviour: walls cast line-of-sight shadows pixel by pixel, so a tile
/// behind a corner can be partly seen, instead of every tile out of sight being hidden whole.
/// </summary>
/// <remarks>
/// Each frame a mask is drawn: white where the eye has line of sight, black in shadow. The map is drawn twice, once
/// whole and once without the map sprites shadows can hide, and the two are mixed through the mask on the way to the
/// viewport. The mask is drawn at twice the viewport's resolution, so shadow edges are straight, smooth lines on
/// screen rather than steps of the map's own pixels. Screen objects (the HUD, plane masters) are in both drawings,
/// so they're never shadowed.
///
/// Opaque tiles (walls, closed doors) still follow BYOND's view: shown whole or not at all. Darkness (luminosity and
/// see_in_dark) stays per tile too.
///
/// The 3D view does it another way, see DreamViewOverlay.View3D.Sight.cs.
/// </remarks>
internal sealed partial class DreamViewOverlay {
    /// <summary>
    /// The screen mask has this many pixels per viewport pixel along each side, for smooth edges
    /// </summary>
    private const int ShadowMaskSupersampling = 2;

    /// <summary>
    /// The screen mask is drawn at the viewport's own resolution if supersampling would make it bigger than this
    /// </summary>
    private const int ShadowMaskMaxSize = 8192;

    /// <summary>
    /// How far, in icon pixels, a shadow-casting edge reaches past each end of its tiles
    /// </summary>
    private const float ShadowEdgeOverhang = 0.02f;

    private bool _pixelShadowsEnabled;

    /// <summary>
    /// The mask was drawn this frame, so the map is drawn through it
    /// </summary>
    private bool _shadowMaskActive;

    /// <summary>
    /// The eye isn't a mob, so darkness doesn't hide anything from it
    /// </summary>
    private bool _shadowIgnoreLight;

    /// <summary>
    /// The map without what's in shadow, the size of the base render target
    /// </summary>
    private IRenderTexture? _shadowHiddenRenderTarget;

    /// <summary>
    /// The mask at the map's resolution, for the mouse map
    /// </summary>
    private IRenderTexture? _shadowMouseMaskRenderTarget;

    /// <summary>
    /// The mask at the viewport's resolution or above, for what's shown
    /// </summary>
    private IRenderTexture? _shadowScreenMaskRenderTarget;

    private ShaderInstance _shadowMaskedBlockColorInstance = default!;
    private ShaderInstance _shadowCompositeInstance = default!;
    private readonly List<DrawVertexUV2DColor> _shadowVertices = new();

    private void InitShadows() {
        // An instance only uploads the parameters set on it, and the masked instance shares its GL program with the
        // plain one. So the plain one must set useShadowMask too, or it'd keep the masked one's value.
        BlockColorInstance.SetParameter("useShadowMask", false);
        _shadowMaskedBlockColorInstance = BlockColorInstance.Duplicate();
        _shadowMaskedBlockColorInstance.SetParameter("useShadowMask", true);

        _shadowCompositeInstance = _protoManager.Index<ShaderPrototype>(OdShaderId.ShadowComposite).InstanceUnique();

        _configurationManager.OnValueChanged(OpenDreamCVars.PixelShadows, value => _pixelShadowsEnabled = value, true);
    }

    /// <summary>
    /// The shader to draw a sprite onto the mouse map with, so nothing in shadow can be clicked
    /// </summary>
    public ShaderInstance GetMouseMapShader(RendererMetaData sprite) {
        return (_shadowMaskActive && sprite.ShadowMasked) ? _shadowMaskedBlockColorInstance : BlockColorInstance;
    }

    /// <summary>
    /// Whether a tile's turf and contents are drawn. Without pixel shadows that's BYOND's view.
    /// With them it's also any clear tile that isn't dark, and the mask hides what's out of sight.
    /// </summary>
    private bool IsTileDrawn(ViewAlgorithm.Tile tile) {
        if (_sight3DActive && !tile.Opaque) // None of it is drawn if all of it would be covered
            return _sightLines[new(tile.DeltaX, tile.DeltaY)] != SightLines.Sight.Hidden && IsTileLit(tile);

        if (tile.IsVisible)
            return true;

        return _shadowMaskActive && !tile.Opaque && IsTileLit(tile);
    }

    /// <summary>
    /// The tile passes BYOND's darkness check (step 8 of the view algorithm)
    /// </summary>
    private bool IsTileLit(ViewAlgorithm.Tile tile) {
        return _shadowIgnoreLight || tile.Lamp > 0 || tile.Lit;
    }

    /// <summary>
    /// Leaves every sprite added to the sprite container since <paramref name="firstSprite"/> out of what's shown in
    /// shadow
    /// </summary>
    private void MarkShadowMasked(int firstSprite) {
        if (!_shadowMaskActive && !_sight3DActive)
            return;

        for (int i = firstSprite; i < _spriteContainer.Count; i++)
            _spriteContainer[i].ShadowMasked = true;
    }

    private void RefreshShadowRenderTargets(Vector2i viewportSize, Vector2i outputSize) {
        if (_shadowHiddenRenderTarget == null || _shadowHiddenRenderTarget.Size != viewportSize) {
            _shadowHiddenRenderTarget?.Dispose();
            _shadowMouseMaskRenderTarget?.Dispose();
            _shadowHiddenRenderTarget = _clyde.CreateRenderTarget(viewportSize, new(RenderTargetColorFormat.Rgba8Srgb), name: "Shadow Hidden");
            _shadowMouseMaskRenderTarget = _clyde.CreateRenderTarget(viewportSize, new(RenderTargetColorFormat.Rgba8), name: "Shadow Mouse Mask");
        }

        var screenMaskSize = outputSize * ShadowMaskSupersampling;
        if (Math.Max(screenMaskSize.X, screenMaskSize.Y) > ShadowMaskMaxSize)
            screenMaskSize = outputSize;

        if (_shadowScreenMaskRenderTarget == null || _shadowScreenMaskRenderTarget.Size != screenMaskSize) {
            _shadowScreenMaskRenderTarget?.Dispose();
            _shadowScreenMaskRenderTarget = _clyde.CreateRenderTarget(screenMaskSize, new(RenderTargetColorFormat.Rgba8),
                new TextureSampleParameters { Filter = true }, name: "Shadow Screen Mask");
        }

        // Set every frame, not just when the targets change: RT binds an instance's textures only when it's used after
        // another instance of its shader or a parameter has been set, so otherwise they'd be whatever another shader
        // last bound to those texture units.
        _shadowMaskedBlockColorInstance.SetParameter("shadowMask", _shadowMouseMaskRenderTarget!.Texture);
    }

    /// <summary>
    /// Draws the base render target to the viewport mixed with the map hidden in shadow, through the screen mask
    /// </summary>
    private void DrawShadowComposite(DrawingHandleWorld handle, Vector2 position) {
        // Set every frame, see RefreshShadowRenderTargets()
        _shadowCompositeInstance.SetParameter("hiddenTexture", _shadowHiddenRenderTarget!.Texture);
        _shadowCompositeInstance.SetParameter("shadowMask", _shadowScreenMaskRenderTarget!.Texture);

        handle.UseShader(_shadowCompositeInstance);
        handle.DrawTexture(_baseRenderTarget!.Texture, position);
        handle.UseShader(null);
    }

    /// <summary>
    /// Draws this frame's shadow mask, in this order:
    /// <list type="number">
    /// <item>every clear tile that isn't dark is lit,</item>
    /// <item>every opaque tile casts a shadow away from the eye, which covers the tile itself too,</item>
    /// <item>opaque tiles BYOND shows (walls and corners beside what's seen) are lit whole, as in BYOND.</item>
    /// </list>
    /// </summary>
    /// <param name="viewportSize">Size of the base render target: the map at one pixel per icon pixel</param>
    /// <param name="outputSize">Size of the viewport the base render target is drawn to</param>
    /// <param name="eyeTileCorner">World position of the bottom-left corner of the eye's turf, as turfs are drawn</param>
    /// <param name="eyePosition">World position of the eye's centre, mid-glide included</param>
    private void DrawShadowMask(DrawingHandleWorld handle, Vector2i viewportSize, Vector2i outputSize, ViewAlgorithm.Tile?[,] tiles,
        Vector2 eyeTileCorner, Vector2 eyePosition, Box2 worldAABB) {
        using var _ = _prof.Group("shadow mask");

        RefreshShadowRenderTargets(viewportSize, outputSize);

        // Everything below is in base render target pixels, Y up
        var origin = (eyeTileCorner - worldAABB.BottomLeft) * IconSize;
        var eye = (eyePosition - worldAABB.BottomLeft) * IconSize;
        var shadowLength = (viewportSize.X + viewportSize.Y) * 2f; // Far enough to leave the viewport
        var width = tiles.GetLength(0);
        var height = tiles.GetLength(1);

        _shadowVertices.Clear();

        // 1. Clear tiles that aren't dark
        foreach (var tile in tiles) {
            if (tile == null || tile.Opaque || !IsTileLit(tile))
                continue;

            AddQuad(TileCorner(tile), Color.White);
        }

        // 2. Shadows. Only an edge between an opaque tile and a clear one, facing the eye, casts one: an edge between
        // two opaque tiles is inside a bigger occluder, and what an edge facing away would shade is already behind one
        // that faces the eye. Edges in a line are joined, as one long edge shades what its pieces would, with far less
        // to fill at screen resolution.
        for (int x = 0; x < width; x++) {
            AddEdgeRuns(new(x, 0), new(0, 1), new(-1, 0)); // Left edges, up the column
            AddEdgeRuns(new(x, 0), new(0, 1), new(1, 0)); // Right edges
        }

        for (int y = 0; y < height; y++) {
            AddEdgeRuns(new(0, y), new(1, 0), new(0, -1)); // Bottom edges, along the row
            AddEdgeRuns(new(0, y), new(1, 0), new(0, 1)); // Top edges
        }

        // 3. Opaque tiles BYOND shows
        foreach (var tile in tiles) {
            if (tile is { Opaque: true, IsVisible: true })
                AddQuad(TileCorner(tile), Color.White);
        }

        // Triangles are drawn in order, so later ones cover earlier ones
        DrawMask(_shadowMouseMaskRenderTarget!);
        DrawMask(_shadowScreenMaskRenderTarget!);

        return;

        void DrawMask(IRenderTexture target) {
            var scale = (Vector2)target.Size / viewportSize;

            handle.RenderInRenderTarget(target, () => {
                handle.UseShader(null);
                handle.SetTransform(Matrix3x2.CreateScale(scale) * CreateRenderTargetFlipMatrix(target.Size, Vector2.Zero));
                handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, Texture.White, CollectionsMarshal.AsSpan(_shadowVertices));
            }, Color.Black);
        }

        Vector2 TileCorner(ViewAlgorithm.Tile tile) => origin + new Vector2(tile.DeltaX, tile.DeltaY) * IconSize;

        ViewAlgorithm.Tile? TileAt(Vector2i pos) {
            if (pos.X < 0 || pos.Y < 0 || pos.X >= width || pos.Y >= height)
                return null;

            return tiles[pos.X, pos.Y];
        }

        // The eye's own tile never hides anything, as in BYOND (step 5)
        static bool CastsShadow(ViewAlgorithm.Tile? tile) => tile is { Opaque: true } && (tile.DeltaX != 0 || tile.DeltaY != 0);

        // Casts the shadows of the edges on one side (normal) of a line of tiles, starting at start and going by step
        void AddEdgeRuns(Vector2i start, Vector2i step, Vector2i normal) {
            ViewAlgorithm.Tile? first = null, last = null;

            for (var pos = start; ; pos += step) {
                var inside = pos.X < width && pos.Y < height;
                var tile = inside ? TileAt(pos) : null;

                if (CastsShadow(tile) && !CastsShadow(TileAt(pos + normal))) {
                    first ??= tile;
                    last = tile;
                } else if (first != null) {
                    // The edge runs along the side of the tiles from first to last
                    var side = new Vector2(Math.Max(normal.X, 0), Math.Max(normal.Y, 0)) * IconSize;
                    // A hair longer than the tiles, so two shadows meeting along a line from the eye (corners lined up
                    // with it) overlap there, instead of leaving pixels on that line that neither covers
                    var overhang = (Vector2)step * ShadowEdgeOverhang;
                    var a = TileCorner(first) + side - overhang;
                    var b = TileCorner(last!) + side + (Vector2)step * IconSize + overhang;

                    if (Vector2.Dot(normal, eye - a) > 0.01f) // Faces the eye
                        AddShadow(a, b);

                    first = null;
                }

                if (!inside)
                    break;
            }
        }

        void AddQuad(Vector2 bottomLeft, Color color) {
            var topRight = bottomLeft + new Vector2(IconSize);

            AddTriangle(bottomLeft, new(topRight.X, bottomLeft.Y), topRight, color);
            AddTriangle(bottomLeft, topRight, new(bottomLeft.X, topRight.Y), color);
        }

        // Everything behind the edge from the eye's point of view
        void AddShadow(Vector2 a, Vector2 b) {
            var fromEyeA = a - eye;
            var fromEyeB = b - eye;
            if (fromEyeA.LengthSquared() < 0.01f || fromEyeB.LengthSquared() < 0.01f)
                return;

            var directionA = Vector2.Normalize(fromEyeA);
            var directionB = Vector2.Normalize(fromEyeB);
            var middle = directionA + directionB;
            if (middle.LengthSquared() < 1e-8f) // The eye is on the edge
                return;

            // A far point straight out from the eye as well, as an edge right beside the eye can span nearly half
            // the view, and a straight line between its two far corners would cut back across it
            var farA = a + directionA * shadowLength;
            var farB = b + directionB * shadowLength;
            var farMiddle = eye + Vector2.Normalize(middle) * shadowLength * 2f;

            AddTriangle(a, b, farB, Color.Black);
            AddTriangle(a, farB, farMiddle, Color.Black);
            AddTriangle(a, farMiddle, farA, Color.Black);
        }

        void AddTriangle(Vector2 a, Vector2 b, Vector2 c, Color color) {
            var uv = new Vector2(0.5f, 0.5f);

            _shadowVertices.Add(new(a, uv, color));
            _shadowVertices.Add(new(b, uv, color));
            _shadowVertices.Add(new(c, uv, color));
        }
    }
}
