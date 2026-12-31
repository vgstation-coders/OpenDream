using OpenDreamClient.Rendering.View3D;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering;

// SEE_BLACKNESS. Without it, tiles the player can't see show whatever is drawn below the map. With it BYOND draws black over
// them on plane 0, above everything on the map there and below the screen objects. A plane master has it like the rest of its
// plane: vgstation13 moves it above its lighting plane with a render_target.
internal sealed partial class DreamViewOverlay {
    /// <summary>
    /// The blackness covers everything on the map that's on its plane, up to TOPDOWN_LAYER
    /// </summary>
    private const float BlacknessLayer = 9999.99f;

    /// <summary>
    /// The 3D view cuts sprites into no more pieces than this, each to go through its camera
    /// </summary>
    private const int BlacknessMaxLength = 16;

    /// <summary>
    /// With all of these the player sees the whole map, and there's no blackness. With only some, even SEE_TURFS, there is.
    /// </summary>
    private const SightFlags SeeAllFlags = SightFlags.SeeTurfs | SightFlags.SeeObjs | SightFlags.SeeMobs;

    /// <summary>
    /// Adds the blackness over the tiles our mob can't see to the sprites
    /// </summary>
    private void CollectBlackness(ViewAlgorithm.Tile?[,] tiles, SightFlags sight) {
        if ((sight & SightFlags.SeeBlackness) == 0 || (sight & SeeAllFlags) == SeeAllFlags)
            return;

        var blind = (sight & SightFlags.Blind) != 0;
        var lightIsAdded = View3D.IsActive && Sprites.Exists(sprite =>
            sprite.IsPlaneMaster && sprite.Plane == View3D.LightingPlane && sprite.BlendMode == BlendMode.Add);
        // From the array's first tile, which is one outside of the view
        var corner = EyeTileCorner(_lastView!) - (Vector2)(_tileViewRange.Center + Vector2i.One);
        // As the eye moves left or down, a view that's an even number of tiles shows half a tile past the array's last
        var width = tiles.GetLength(0) + 1 - _tileViewRange.Width % 2;
        var height = tiles.GetLength(1) + 1 - _tileViewRange.Height % 2;

        for (var y = 0; y < height; y++) {
            var start = 0;
            for (var x = 1; x <= width; x++) {
                if (x < width && IsBlack(x, y) == IsBlack(start, y) && x - start < BlacknessMaxLength)
                    continue;

                AddBlackness(corner + new Vector2(start, y), x - start, IsBlack(start, y), lightIsAdded);
                start = x;
            }
        }

        return;

        // Tiles off the edge of the map are too
        bool IsBlack(int x, int y) => blind || x >= tiles.GetLength(0) || y >= tiles.GetLength(1) ||
                                      tiles[x, y] is not { } tile || !IsTileDrawn(tile);
    }

    /// <param name="position">The bottom-left corner of the first tile</param>
    /// <param name="length">How many tiles to the right it covers</param>
    /// <param name="isBlack">
    /// The tiles can't be seen. The others are only black where line-of-sight shadows (opendream.pixel_shadows) hide them.
    /// </param>
    /// <param name="lightIsAdded">The 3D view's lighting plane adds its light, as with vgstation13's night vision goggles</param>
    private void AddBlackness(Vector2 position, int length, bool isBlack, bool lightIsAdded) {
        if (!isBlack && !_shadowMaskActive)
            return;

        if (!View3D.IsActive) {
            Sprites.Add(RentBlackness(position, length, onlyInShadow: !isBlack));
            return;
        }

        // It's on the ground, under what stands on the tiles in front of it, and the fog goes over it. Plane 0 is no good for
        // that: its plane master may have it drawn above the lighting. Below that, added light would still show. And what
        // stands up is drawn just below the lighting, which some games have on a negative plane.
        AddTo3D(Math.Min(-1, View3D.LightingPlane - 1));
        if (lightIsAdded)
            AddTo3D(View3D.LightingPlane);

        return;

        void AddTo3D(int plane) {
            var onGround = RentBlackness(position, length, onlyInShadow: false);
            onGround.Plane = plane;
            onGround.View3D.Kind = View3DKind.Flat;
            Sprites.Add(onGround);
        }
    }

    private RendererMetaData RentBlackness(Vector2 position, int length, bool onlyInShadow) {
        var blackness = RentRendererMetaData();
        blackness.BlacknessSize = new Vector2i(length, 1) * IconSize;
        blackness.OnlyInShadow = onlyInShadow;
        blackness.Position = position;
        blackness.ColorToApply = Color.Black;
        blackness.Layer = BlacknessLayer;
        return blackness;
    }

    private void DrawBlackness(DrawingHandleWorld handle, Vector2i renderTargetSize, RendererMetaData blackness, Vector2i size,
        Vector2 positionOffset, bool project3D) {
        var pixelPosition = ToWholePixel((blackness.Position + positionOffset) * IconSize, renderTargetSize);
        var drawMatrix = CalculateDrawingMatrix(Matrix3x2.Identity, pixelPosition, size, renderTargetSize);
        var color = blackness.ColorToApply;
        var shader = GetSpriteShader(blackness, isRendered: false);
        if (GetClientColorMatrix(blackness) is { } clientColor)
            shader = clientColor.GetShader(shader, ColorMatrix.Identity, ref color);

        DrawSpriteQuad(handle, Texture.White, size, drawMatrix, color, blackness, renderTargetSize, shader, project3D);
    }
}
