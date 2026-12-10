using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;

namespace OpenDreamClient.Rendering;

/// <summary>
/// opendream.pixel_shadows in the 3D view
/// </summary>
/// <remarks>
/// The 2D view mixes two drawings of the map through a mask, see DreamViewOverlay.Shadows.cs. Here, what stands up covers
/// the ground behind it on the screen, so a mask would cut off the heads of people with hidden floor behind them.
/// Instead, what's hidden of each tile is covered on the ground itself, between what lies flat and what stands up. It's
/// the color of the fog where that comes down to the ground, so the two join up.
///
/// The lighting there is left alone, as what stands in front is lit by it too.
///
/// What stands up is drawn whole or not at all, by whether there's line of sight to where it stands. As in 2D, opaque
/// tiles follow BYOND's view, and so does darkness.
/// </remarks>
internal sealed partial class DreamViewOverlay {
    /// <summary>
    /// Where on its tile a card has to be seen to be drawn, from the tile's bottom-left corner: any one of these
    /// </summary>
    private static readonly Vector2[] SeenPoints = [
        new(0.5f, 0.5f), new(0.2f, 0.2f), new(0.8f, 0.2f), new(0.2f, 0.8f), new(0.8f, 0.8f)
    ];

    private readonly SightLines _sightLines = new();

    /// <summary>
    /// What's out of sight is hidden by <see cref="_sightLines"/> this frame
    /// </summary>
    private bool _sight3DActive;

    /// <summary>
    /// The player sees turfs out of sight, so the ground isn't covered
    /// </summary>
    private bool _sight3DSeesTurfs;

    /// <summary>
    /// The bottom-left corner of the eye's tile, in map coordinates
    /// </summary>
    private Vector2 _sight3DOrigin;

    /// <summary>
    /// How light it is at the corners of the tile being shaded: bottom left, bottom right, top left and top right
    /// </summary>
    private readonly Color[] _shadeLight = new Color[4];

    /// <summary>
    /// Whether map atoms in the middle of these tiles are seen, for those asked about this frame
    /// </summary>
    private readonly Dictionary<Vector2i, bool> _sight3DSeen = new();

    /// <summary>
    /// Works out what's in sight this frame
    /// </summary>
    /// <param name="tiles">The tiles' visibility</param>
    /// <param name="eyeTileCorner">The bottom-left corner of the eye's turf, in map coordinates</param>
    /// <param name="eyePosition">The eye's centre, mid-glide included</param>
    private void UpdateSight3D(ViewAlgorithm.Tile?[,] tiles, Vector2 eyeTileCorner, Vector2 eyePosition) {
        using var _ = _prof.Group("3D sight");

        _sight3DOrigin = eyeTileCorner;
        _sight3DSeen.Clear();
        _sightLines.Update(tiles, _tileViewRange.Center + Vector2i.One, eyePosition - eyeTileCorner);
    }

    /// <summary>
    /// Whether a map atom isn't drawn if it's out of sight. What lies flat usually is, as the ground is covered there.
    /// </summary>
    private bool IsCutBySight3D(RendererMetaData atom, View3DKind kind) {
        if (!atom.ShadowMasked)
            return false;

        return kind switch {
            View3DKind.Flat => _sight3DSeesTurfs,
            View3DKind.Light => atom.Plane > _view3DLightingPlane, // Drawn after the ground is covered
            _ => true
        };
    }

    /// <summary>
    /// Whether a map atom is in sight
    /// </summary>
    /// <param name="atomBase">The bottom-left corner of the tile it's on, in map coordinates, mid-glide included</param>
    /// <param name="atomTile">The grid tile it's on</param>
    /// <param name="partOfRoom">Any sight of its tile will do, so that a row of windows or tables has no gaps</param>
    private bool IsInSight3D(Vector2 atomBase, Vector2i atomTile, bool partOfRoom) {
        if (partOfRoom)
            return _sightLines[atomTile - _view3DEyeTile] != SightLines.Sight.Hidden;

        var offset = atomBase - _sight3DOrigin;
        var tile = new Vector2i((int)MathF.Round(offset.X), (int)MathF.Round(offset.Y));
        var gliding = (offset - tile).LengthSquared() > 0.0001f;
        if (!gliding && _sight3DSeen.TryGetValue(tile, out var seen))
            return seen;

        seen = false;
        foreach (var point in SeenPoints) {
            if (!_sightLines.Sees(offset + point))
                continue;

            seen = true;
            break;
        }

        if (!gliding)
            _sight3DSeen.Add(tile, seen);
        return seen;
    }

    /// <summary>
    /// Covers the ground that's out of sight, on the 3D world plane
    /// </summary>
    private void QueueShade3D(DrawingHandleWorld handle, Vector2i renderTargetSize) {
        if (!_sight3DActive || _sight3DSeesTurfs)
            return;

        _mistTexture ??= CreateMistTexture();
        foreach (var shade in _sightLines.Shades) {
            if (!IsShadeNeeded(shade))
                continue;

            var tile = _view3DEyeTile + shade.Tile;
            var isFog = _view3DFog && !IsOpenTurf(tile);
            if (isFog) {
                var isDark = CoverAt(shade.Tile) == View3DCover.Dark;
                var isLit = LightAt(tile) != null; // Otherwise there's only what the player can see in the dark
                for (var i = 0; i < 4; i++)
                    _shadeLight[i] = isDark ? Gray(DarkLight) : isLit ? LightAtCorner(tile + new Vector2i(i & 1, i >> 1)) : Color.Black;
            }

            QueueOutline(handle, _mistTexture, null, shade, isFog ? LitFog : Color.Black, renderTargetSize, isFog);
        }
    }

    /// <summary>
    /// About what light is on the bottom-left corner of a tile, from the tiles around it with lighting
    /// </summary>
    private Color LightAtCorner(Vector2i tile) {
        float r = 0, g = 0, b = 0;
        var tiles = 0;

        for (var i = 0; i < 4; i++) {
            if (LightAt(tile - new Vector2i(i & 1, i >> 1)) is not { } tileLight)
                continue;

            r += tileLight.R;
            g += tileLight.G;
            b += tileLight.B;
            tiles++;
        }

        return tiles == 0 ? Color.Black : new Color(r / tiles, g / tiles, b / tiles);
    }

    /// <summary>
    /// Stops clicks on ground that's out of sight
    /// </summary>
    private void BlockShadeClicks3D(DrawingHandleWorld handle, Vector2i renderTargetSize) {
        if (!_sight3DActive || _sight3DSeesTurfs)
            return;

        foreach (var shade in _sightLines.Shades) {
            if (!shade.IsSoft && IsShadeNeeded(shade))
                QueueOutline(handle, Texture.White, BlockColorInstance, shade, Color.Black, renderTargetSize);
        }
    }

    /// <summary>
    /// Whether there's anything to cover. Nothing is drawn on dark tiles, unless they're filled in among the fog.
    /// </summary>
    private bool IsShadeNeeded(SightLines.Shade shade) {
        var index = shade.Tile + _tileViewRange.Center + Vector2i.One;

        return _tileInfo?[index.X, index.Y] is { } tile && (IsTileLit(tile) || CoverAt(shade.Tile) == View3DCover.Dark);
    }

    /// <param name="handle">Draws onto the plane's render target</param>
    /// <param name="texture">What fills it</param>
    /// <param name="shader">The shader to draw it with, if any</param>
    /// <param name="shade">The part of a tile to cover</param>
    /// <param name="color">What color to draw it in</param>
    /// <param name="renderTargetSize">The render target's size, in icon pixels</param>
    /// <param name="unlit">Whether to make up for the tile's lighting, <see cref="_shadeLight"/>, to look that color</param>
    private void QueueOutline(DrawingHandleWorld handle, Texture texture, ShaderInstance? shader, SightLines.Shade shade,
        Color color, Vector2i renderTargetSize, bool unlit = false) {
        var outline = _sightLines.Outline(shade);
        var source = texture;
        Vector2? plain = null;
        if (texture != _mistTexture) {
            source = GetSourceTexture(texture, out var uv);
            plain = uv.Center;
        }

        // A fan of quads: two triangles each, the last with no area if there's an odd one left
        for (var i = 1; i + 1 < outline.Count; i += 2) {
            SetCorner(0, outline[0]);
            SetCorner(1, outline[i]);
            SetCorner(2, outline[i + 1]);
            SetCorner(3, outline[Math.Min(i + 2, outline.Count - 1)]);
            QueueQuad3D(handle, source, shader, _quadColors, _quadWorld, _quadFaceUV, renderTargetSize);
        }

        return;

        void SetCorner(int corner, SightLines.ShadePoint point) {
            var position = _sight3DOrigin + point.Position;

            _quadWorld[corner] = new Vector3(position, 0);
            _quadFaceUV[corner] = plain ?? MistUV(position);
            _quadColors[corner] = (unlit ? Unlit(color, LightAtPoint(point.Position - shade.Tile)) : color).WithAlpha(point.Alpha);
        }

        Color LightAtPoint(Vector2 within) {
            return Color.InterpolateBetween(
                Color.InterpolateBetween(_shadeLight[0], _shadeLight[1], within.X),
                Color.InterpolateBetween(_shadeLight[2], _shadeLight[3], within.X), within.Y);
        }
    }
}
