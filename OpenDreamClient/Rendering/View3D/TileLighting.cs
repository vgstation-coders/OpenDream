using OpenDreamShared.Dream;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// About what light there is on the tiles, from their lighting sprites or the lightmap
/// </summary>
internal sealed class TileLighting(IView3DOverlay overlay, View3DTiles tiles, TurfMatcher openTurfs) {
    /// <summary>
    /// The light of floor that's too dark to see, and the least there is on anything that's seen
    /// </summary>
    public static readonly Color LeastLight = Gray(0.08f);

    public static Color Gray(float brightness) {
        return new Color(brightness, brightness, brightness);
    }

    /// <summary>
    /// Whether the side of a box facing a tile faces space, which has no lighting, so the box's own lighting is dark along
    /// that edge. A tile that's only too dark to see has no lighting this frame either, but its side of a wall is dark.
    /// </summary>
    public bool FacesSpace(Vector2i tile) {
        return !tiles.Lighting.ContainsKey(tile) && openTurfs.Contains(tile);
    }

    /// <summary>
    /// About what light is on a tile, from its lighting sprite if it has one. Games light tiles smoothly with a color
    /// matrix whose rows are the light at their corners.
    /// </summary>
    public Color? LightAt(Vector2i tile) {
        if (!tiles.Lighting.TryGetValue(tile, out var sprite))
            return null;

        Color light;
        if (sprite.ShowsLightmap) {
            light = overlay.LightmapAt(tile) * sprite.ColorToApply;
        } else {
            var matrix = sprite.ColorMatrixToApply;
            light = matrix.Equals(ColorMatrix.Identity)
                ? sprite.ColorToApply
                : new Color(
                    (matrix.c11 + matrix.c21 + matrix.c31 + matrix.c41) / 4,
                    (matrix.c12 + matrix.c22 + matrix.c32 + matrix.c42) / 4,
                    (matrix.c13 + matrix.c23 + matrix.c33 + matrix.c43) / 4);
        }

        light = AddClientColor(light, sprite);
        var least = tiles.LightingAdds ? Color.Black : LeastLight;
        return new Color(Math.Clamp(light.R, least.R, 1), Math.Clamp(light.G, least.G, 1), Math.Clamp(light.B, least.B, 1));
    }

    /// <summary>
    /// About what light is on the bottom-left corner of a tile, from the tiles around it with lighting
    /// </summary>
    public Color LightAtCorner(Vector2i tile) {
        float r = 0, g = 0, b = 0;
        var lit = 0;

        for (var i = 0; i < 4; i++) {
            if (LightAt(tile - new Vector2i(i & 1, i >> 1)) is not { } tileLight)
                continue;

            r += tileLight.R;
            g += tileLight.G;
            b += tileLight.B;
            lit++;
        }

        return lit == 0 ? Color.Black : new Color(r / lit, g / lit, b / lit);
    }

    /// <summary>
    /// The light where a map atom stands, if there's a lighting sprite there
    /// </summary>
    public Color? FindLightOn(RendererMetaData atom) {
        if (!tiles.Lighting.TryGetValue(atom.View3D.AtomTile, out var lighting))
            return null;

        // It may be moved onto the next tile
        var point = atom.View3D.Ground - lighting.View3D.AtomBase;
        var moved = new Vector2i((int)MathF.Floor(point.X), (int)MathF.Floor(point.Y));
        if (moved != Vector2i.Zero && !tiles.Boxes.Contains(atom.View3D.AtomTile + moved) &&
            tiles.Lighting.TryGetValue(atom.View3D.AtomTile + moved, out var next)) {
            lighting = next;
            point = atom.View3D.Ground - lighting.View3D.AtomBase;
        }

        if (lighting.ShowsLightmap)
            return AddClientColor(overlay.LightmapAt(atom.View3D.Ground) * lighting.ColorToApply, lighting);

        if (lighting.MainIcon is not { DMI: { } dmi } icon || dmi.IconSize != new Vector2i(overlay.IconSize, overlay.IconSize))
            return LightAt(atom.View3D.AtomTile);

        var column = Math.Clamp((int)(point.X * overlay.IconSize), 0, overlay.IconSize - 1);
        var row = Math.Clamp((int)((1 - point.Y) * overlay.IconSize), 0, overlay.IconSize - 1);
        if (dmi.GetPixel(icon.IconState, icon.Direction, new Vector2i(column, row)) is not { A: > 0 } pixel)
            return null;

        // As the shaders do it. Games that light tiles smoothly give each corner one of the pixels' channels.
        var matrix = lighting.ColorMatrixToApply;
        var color = lighting.ColorToApply;

        return AddClientColor(new Color(
            Math.Clamp((pixel.R * matrix.c11 + pixel.G * matrix.c21 + pixel.B * matrix.c31 + pixel.A * matrix.c41 + matrix.c51) * color.R, 0, 1),
            Math.Clamp((pixel.R * matrix.c12 + pixel.G * matrix.c22 + pixel.B * matrix.c32 + pixel.A * matrix.c42 + matrix.c52) * color.G, 0, 1),
            Math.Clamp((pixel.R * matrix.c13 + pixel.G * matrix.c23 + pixel.B * matrix.c33 + pixel.A * matrix.c43 + matrix.c53) * color.B, 0, 1)), lighting);
    }

    private static Color AddClientColor(Color light, RendererMetaData lighting) => lighting.ClientColor?.Apply(light) ?? light;
}
