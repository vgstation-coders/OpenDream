using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering;

/// <summary>
/// DrawPrimitives() can't draw part of an atlas, so it's given the whole texture and where the part is
/// </summary>
internal static class SourceTexture {
    /// <summary>
    /// The texture DrawPrimitives() can draw, and the texture coordinates of this texture within it
    /// </summary>
    /// <param name="texture">The texture</param>
    /// <param name="uv">Where it is in the one that's returned</param>
    /// <param name="inset">How much of its edges to leave out, in pixels. Without that, rounding would show a pixel of the icon
    /// next to it here and there.</param>
    public static Texture Find(Texture texture, out Box2 uv, float inset = 0.02f) {
        if (texture is AtlasTexture atlas) {
            var sourceSize = atlas.SourceTexture.Size;
            float width = sourceSize.X, height = sourceSize.Y;
            var region = atlas.SubRegion;

            region = new UIBox2(region.Left + inset, region.Top + inset, region.Right - inset, region.Bottom - inset);
            uv = new Box2(region.Left / width, (height - region.Bottom) / height, region.Right / width,
                (height - region.Top) / height);
            return atlas.SourceTexture;
        }

        uv = new Box2(0, 0, 1, 1);
        return texture;
    }
}
