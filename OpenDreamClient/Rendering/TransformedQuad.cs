using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering;

/// <summary>
/// The engine's shaders move each corner of what's drawn to a whole pixel (base-default.vert). That bends a sprite that's
/// turned or resized, and one that slowly turns or grows jumps whenever a corner gets to the next pixel. So the box of whole
/// pixels around such a sprite is drawn instead, with texture coordinates that put the sprite where it belongs in it. What's
/// in the box but not in the sprite is left out by sprite_edge.swsl.
/// </summary>
internal static class TransformedQuad {
    /// <summary>
    /// How far the sprite's edges are cut off, in its pixels, so rounding never shows the icon next to it in its atlas
    /// </summary>
    private const float Trim = 0.005f;

    /// <summary>
    /// How much further out than it is each corner looks in the texture, in its pixels. What's right between two pixels of the
    /// sprite then shows the outer one. Otherwise one that's resized to 0.7 or 0.9 loses its outermost pixels.
    /// </summary>
    private const float Nudge = 0.001f;

    /// <summary>
    /// Whether moving the corners to whole pixels does more than move the sprite
    /// </summary>
    /// <param name="size">The sprite's size without the transform</param>
    /// <param name="drawMatrix">Places it on the pixels drawn onto</param>
    public static bool IsNeeded(Vector2 size, in Matrix3x2 drawMatrix) {
        return !(IsWhole(size.X * drawMatrix.M11) && IsWhole(size.X * drawMatrix.M12) &&
                 IsWhole(size.Y * drawMatrix.M21) && IsWhole(size.Y * drawMatrix.M22));

        static bool IsWhole(float length) => MathF.Abs(length - MathF.Round(length)) < 0.001f;
    }

    /// <param name="size">The sprite's size without the transform</param>
    /// <param name="drawMatrix">Places it on the pixels drawn onto</param>
    /// <param name="uv">What it shows of its texture, right up to its edges</param>
    /// <param name="color">Multiplies the texture's colors</param>
    /// <param name="vertices">Gets the four corners of the box, in order around it</param>
    /// <returns>False if the transform leaves nothing to draw</returns>
    public static bool TryGetVertices(Vector2 size, in Matrix3x2 drawMatrix, Box2 uv, Color color, Span<DrawVertexUV2DColor> vertices) {
        if (!Matrix3x2.Invert(drawMatrix, out var toSprite))
            return false;

        Vector2 a = Vector2.Transform(Vector2.Zero, drawMatrix), b = Vector2.Transform(size with { Y = 0 }, drawMatrix),
            c = Vector2.Transform(size, drawMatrix), d = Vector2.Transform(size with { X = 0 }, drawMatrix);
        var min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
        var max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
        var left = MathF.Floor(min.X);
        var bottom = MathF.Floor(min.Y);
        var right = MathF.Ceiling(max.X);
        var top = MathF.Ceiling(max.Y);

        vertices[0] = GetVertex(new(left, bottom), toSprite);
        vertices[1] = GetVertex(new(right, bottom), toSprite);
        vertices[2] = GetVertex(new(right, top), toSprite);
        vertices[3] = GetVertex(new(left, top), toSprite);
        return true;

        DrawVertexUV2DColor GetVertex(Vector2 position, in Matrix3x2 toSprite) {
            var fromMiddle = Vector2.Transform(position, toSprite) - size / 2;
            var inTexture = fromMiddle / size * (size + new Vector2(2 * Nudge)) / size;
            var inSprite = fromMiddle / size * (size + new Vector2(2 * Trim)) / size;

            return new(position, uv.Center + inTexture * uv.Size, color) { UV2 = inSprite + new Vector2(0.5f) };
        }
    }
}
