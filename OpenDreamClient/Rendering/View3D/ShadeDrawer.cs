using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Covers the ground that's out of the player's sight (<see cref="View3DSight"/>). It's the color of the fog where that comes
/// down to the ground, so the two join up.
/// </summary>
internal sealed class ShadeDrawer(IView3DOverlay overlay, QuadBatch batch, View3DSettings settings, View3DTiles tiles,
    View3DSight sight, TurfMatcher openTurfs, TileLighting lighting, Fog fog, FogDrawer fogDrawer) {
    /// <summary>
    /// How light it is at the corners of the tile being shaded: bottom left, bottom right, top left and top right
    /// </summary>
    private readonly Color[] _light = new Color[4];

    public void Draw() {
        if (!sight.IsActive || sight.SeesTurfs)
            return;

        foreach (var shade in sight.Lines.Shades) {
            if (!IsNeeded(shade))
                continue;

            var tile = tiles.EyeTile + shade.Tile;
            var isFog = settings.Fog && !openTurfs.Contains(tile);
            if (isFog)
                FindLight(tile, isDark: fog.CoverAt(shade.Tile) == TileCover.Dark);

            QueueOutline(shade, isFog);
        }
    }

    /// <summary>
    /// Takes the light off ground that's out of sight. For when light isn't multiplied, so it'd show on what covers the ground.
    /// </summary>
    public void DrawOnLight() {
        if (!sight.IsActive || sight.SeesTurfs)
            return;

        foreach (var shade in sight.Lines.Shades) {
            if (IsNeeded(shade))
                QueueOutline(shade, isFog: false);
        }
    }

    /// <summary>
    /// Stops clicks on ground that's out of sight
    /// </summary>
    public void BlockClicks() {
        if (!sight.IsActive || sight.SeesTurfs)
            return;

        var white = SourceTexture.Find(Texture.White, out var uv);
        foreach (var shade in sight.Lines.Shades) {
            if (shade.IsSoft || !IsNeeded(shade))
                continue;

            var outline = sight.Lines.Outline(shade);
            for (var i = 1; i + 1 < outline.Count; i += 2) {
                SetCorner(0, outline[0]);
                SetCorner(1, outline[i]);
                SetCorner(2, outline[i + 1]);
                SetCorner(3, outline[Math.Min(i + 2, outline.Count - 1)]);
                batch.Queue(white, overlay.BlockColorInstance, batch.Colors, batch.World, batch.UV);
            }
        }

        return;

        void SetCorner(int corner, SightLines.ShadePoint point) {
            batch.SetCorner(corner, new Vector3(sight.Origin + point.Position, 0), uv.Center);
            batch.Colors[corner] = Color.Black.WithAlpha(point.Alpha);
        }
    }

    /// <summary>
    /// Whether there's anything to cover. Nothing is drawn on dark tiles, unless they're filled in among the fog.
    /// </summary>
    private bool IsNeeded(SightLines.Shade shade) {
        return tiles.Find(tiles.EyeTile + shade.Tile) is { } tile &&
               (overlay.IsTileLit(tile) || fog.CoverAt(shade.Tile) == TileCover.Dark);
    }

    private void FindLight(Vector2i tile, bool isDark) {
        var isLit = lighting.LightAt(tile) != null; // Otherwise there's only what the player can see in the dark

        for (var i = 0; i < 4; i++)
            _light[i] = fogDrawer.LightOn(isDark ? TileLighting.LeastLight : isLit ? lighting.LightAtCorner(tile + new Vector2i(i & 1, i >> 1)) : Color.Black);
    }

    /// <param name="shade">The part of a tile to cover</param>
    /// <param name="isFog">Make up for the tile's lighting, <see cref="_light"/>, to look like the fog. Otherwise it's black.</param>
    private void QueueOutline(SightLines.Shade shade, bool isFog) {
        var outline = sight.Lines.Outline(shade);

        // A fan of quads: two triangles each, the last with no area if there's an odd one left
        for (var i = 1; i + 1 < outline.Count; i += 2) {
            SetCorner(0, outline[0]);
            SetCorner(1, outline[i]);
            SetCorner(2, outline[i + 1]);
            SetCorner(3, outline[Math.Min(i + 2, outline.Count - 1)]);
            batch.Queue(fogDrawer.Mist, null, batch.Colors, batch.World, batch.UV);
        }

        return;

        void SetCorner(int corner, SightLines.ShadePoint point) {
            var position = sight.Origin + point.Position;
            var color = isFog ? fogDrawer.Unlit(FogDrawer.EdgeColor, LightAtPoint(point.Position - shade.Tile)) : Color.Black;

            batch.SetCorner(corner, new Vector3(position, 0), fogDrawer.MistUVAt(position));
            batch.Colors[corner] = color.WithAlpha(point.Alpha);
        }

        Color LightAtPoint(Vector2 within) {
            return Color.InterpolateBetween(
                Color.InterpolateBetween(_light[0], _light[1], within.X),
                Color.InterpolateBetween(_light[2], _light[3], within.X), within.Y);
        }
    }
}
