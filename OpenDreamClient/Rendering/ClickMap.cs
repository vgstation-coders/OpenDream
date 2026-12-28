using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering;

/// <summary>
/// The shapes on the screen that can be clicked, from back to front. Positions are in pixels.
/// </summary>
internal sealed class ClickMap {
    /// <param name="Bounds">A box around it</param>
    /// <param name="Sprite">Its sprite's place in <see cref="_sprites"/>, or -1 if it only stops clicks on what's behind it</param>
    /// <param name="Texture">What it shows, or null if all of it can be clicked</param>
    /// <param name="IsShadowMasked">It can't be clicked in shadow</param>
    private readonly record struct Quad(Box2 Bounds, int Sprite, Texture? Texture, bool IsShadowMasked, Corner A, Corner B, Corner C, Corner D);

    private readonly record struct Corner(Vector2 Position, Vector2 UV);

    /// <summary>
    /// Numbers times the first, in 24 bits, are colors that can be told apart, and times the second the numbers again
    /// </summary>
    private const int ColorSpread = 0x9E3779, ColorUnspread = 0xB382C9;

    private readonly List<(RendererMetaData Sprite, bool LetsMouseThrough)> _sprites = new();
    private readonly List<Quad> _quads = new();

    public void Clear() {
        _sprites.Clear();
        _quads.Clear();
    }

    /// <summary>
    /// Adds a sprite, which has no shape yet
    /// </summary>
    /// <param name="letsMouseThrough">It can't be clicked. Only <see cref="FindStack"/> gives it.</param>
    /// <returns>The color that stands for it, as the same code draws what's shown and what can be clicked. Black is none.</returns>
    public Color AddSprite(RendererMetaData sprite, bool letsMouseThrough = false) {
        _sprites.Add((sprite, letsMouseThrough));

        var number = unchecked(_sprites.Count * ColorSpread);
        return new Color((byte)number, (byte)(number >> 8), (byte)(number >> 16));
    }

    /// <summary>
    /// The sprite a color stands for
    /// </summary>
    public RendererMetaData? SpriteOf(Color color) {
        var index = IndexOf(color);

        return index >= 0 && index < _sprites.Count ? _sprites[index].Sprite : null;
    }

    private static int IndexOf(Color color) {
        var number = color.RByte | color.GByte << 8 | color.BByte << 16;

        return (unchecked(number * ColorUnspread) & 0xFFFFFF) - 1;
    }

    /// <summary>
    /// Adds a shape in front of the others
    /// </summary>
    /// <param name="corners">Its four corners, in order around it. It's made of two triangles that meet from the first to the third.</param>
    /// <param name="uvs">The texture coordinates at each corner</param>
    /// <param name="texture">What it shows, or null if all of it can be clicked</param>
    /// <param name="color">The color that stands for its sprite</param>
    /// <param name="isShadowMasked">It can't be clicked in shadow</param>
    /// <param name="isTransformed">It's drawn as a <see cref="TransformedQuad"/>, so its corners can be anywhere on a pixel</param>
    public void AddQuad(ReadOnlySpan<Vector2> corners, ReadOnlySpan<Vector2> uvs, Texture? texture, Color color, bool isShadowMasked = false,
        bool isTransformed = false) {
        Vector2 a = corners[0], b = corners[1], c = corners[2], d = corners[3];
        if (!isTransformed)
            (a, b, c, d) = (Snap(a), Snap(b), Snap(c), Snap(d));

        var bounds = new Box2(Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d)), Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d)));

        _quads.Add(new Quad(bounds, IndexOf(color), texture, isShadowMasked,
            new Corner(a, uvs[0]), new Corner(b, uvs[1]), new Corner(c, uvs[2]), new Corner(d, uvs[3])));
    }

    /// <summary>
    /// Where a corner is really drawn. The engine's shaders move each to a whole pixel (base-default.vert).
    /// </summary>
    public static Vector2 Snap(Vector2 position) {
        return new Vector2(MathF.Floor(position.X + 0.5f), MathF.Floor(position.Y + 0.5f));
    }

    /// <summary>
    /// The sprite shown on a pixel, or null if there's none or something stops clicks on it
    /// </summary>
    /// <param name="pixel">The pixel</param>
    /// <param name="inShadow">Whether it's in shadow</param>
    /// <param name="masks">Know what can be seen through</param>
    public RendererMetaData? Find(Vector2i pixel, bool inShadow, TextureMasks masks) {
        for (var i = _quads.Count; FindNext(pixel, inShadow, masks, ref i, out var sprite, out var letsMouseThrough);) {
            if (!letsMouseThrough)
                return sprite;
        }

        return null;
    }

    /// <summary>
    /// Finds the sprites on a pixel from front to back: the one that can be clicked, what's behind the atom it belongs to,
    /// and those that let the mouse through
    /// </summary>
    public void FindStack(Vector2i pixel, bool inShadow, TextureMasks masks, List<(RendererMetaData Sprite, bool LetsMouseThrough)> result) {
        EntityUid? front = null;

        for (var i = _quads.Count; FindNext(pixel, inShadow, masks, ref i, out var sprite, out var letsMouseThrough);) {
            if (sprite?.ClickTarget is not { } clicked)
                return;
            if (!letsMouseThrough && clicked.ClickUid == front) // Such as its overlay
                continue;

            result.Add((sprite, letsMouseThrough));
            if (letsMouseThrough)
                continue;
            if (front != null || clicked.ClickUid == EntityUid.Invalid) // Turfs stay, so nothing behind one matters
                return;
            front = clicked.ClickUid;
        }
    }

    /// <summary>
    /// Finds the next shape on a pixel behind the one at <paramref name="i"/>
    /// </summary>
    private bool FindNext(Vector2i pixel, bool inShadow, TextureMasks masks, ref int i, out RendererMetaData? sprite, out bool letsMouseThrough) {
        var point = pixel + new Vector2(0.5f); // What's at its middle shows

        while (--i >= 0) {
            var quad = _quads[i];
            var bounds = quad.Bounds;
            if (point.X < bounds.Left || point.X > bounds.Right || point.Y < bounds.Bottom || point.Y > bounds.Top)
                continue;
            if (quad.IsShadowMasked && inShadow)
                continue;
            if (!TryFindUV(point, quad.A, quad.B, quad.C, out var uv) && !TryFindUV(point, quad.A, quad.C, quad.D, out uv))
                continue;

            (sprite, letsMouseThrough) = quad.Sprite == -1 ? (null, false) : _sprites[quad.Sprite];
            if (quad.Texture != null) {
                var layers = sprite?.DrawnTexture == quad.Texture ? sprite.DrawnLayers : null;
                if (!masks.IsVisible(quad.Texture, layers, uv))
                    continue;
            }

            return true;
        }

        sprite = null;
        letsMouseThrough = false;
        return false;
    }

    /// <returns>False if the point isn't in the triangle</returns>
    private static bool TryFindUV(Vector2 point, Corner a, Corner b, Corner c, out Vector2 uv) {
        uv = default;
        if (!TryFindWeights(point, a.Position, b.Position, c.Position, out var weightB, out var weightC))
            return false;

        uv = a.UV + (b.UV - a.UV) * weightB + (c.UV - a.UV) * weightC;
        return true;
    }

    /// <summary>
    /// Whether a point is in a triangle, and how much of the second and third corner is in it
    /// </summary>
    public static bool TryFindWeights(Vector2 point, Vector2 a, Vector2 b, Vector2 c, out float weightB, out float weightC) {
        Vector2 toB = b - a, toC = c - a, toPoint = point - a;
        var area = toB.X * toC.Y - toB.Y * toC.X;

        weightB = weightC = 0;
        if (area == 0)
            return false;

        weightB = (toPoint.X * toC.Y - toPoint.Y * toC.X) / area;
        weightC = (toB.X * toPoint.Y - toB.Y * toPoint.X) / area;
        return weightB >= 0 && weightC >= 0 && weightB + weightC <= 1;
    }
}
