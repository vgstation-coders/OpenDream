using OpenDreamShared.Dream;
using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering;

/// <summary>
/// A client.color, for the sprites that can't have it multiplied with their own color. Like BYOND this adds it to what the
/// sprite is drawn with, after the sprite's own color and without clamping the colors in between.
/// </summary>
internal sealed class ClientColorMatrix(ColorMatrix matrix) {
    private const int MaxShaders = 256;

    public ColorMatrix Matrix => matrix;

    /// <summary>Whether an alpha only passes through, so it can be applied afterwards as it's usually done</summary>
    private readonly bool _keepsAlpha = matrix.KeepsVisibility() && matrix is { c41: 0, c42: 0, c43: 0, c44: 1 };

    /// <summary>
    /// The shaders for sprites of each color. Those with the same one are drawn all at once.
    /// </summary>
    private readonly Dictionary<(ShaderInstance Shader, Color Color), ShaderInstance> _shaders = new();

    /// <summary>
    /// What a color goes through: the sprite's matrix, its color and alpha, then this
    /// </summary>
    /// <param name="own">The sprite's matrix</param>
    /// <param name="color">The sprite's color and alpha. Gets what's left to draw it with.</param>
    public ColorMatrix AddTo(in ColorMatrix own, ref Color color) {
        var tinted = ColorMatrix.WithColor(own, _keepsAlpha ? color.WithAlpha(1f) : color);

        color = Color.White.WithAlpha(_keepsAlpha ? color.A : 1f);
        ColorMatrix.Multiply(in tinted, in matrix, out var result);
        (result.c51, result.c52, result.c53, result.c54) = Apply(tinted.c51, tinted.c52, tinted.c53, tinted.c54);
        return result;
    }

    /// <param name="shader">What the sprite would be drawn with. It needs the parameters of the blend mode shaders.</param>
    /// <param name="sprite">The sprite</param>
    /// <param name="color">The color to draw the sprite with. This changes it.</param>
    public ShaderInstance GetShader(ShaderInstance shader, RendererMetaData sprite, ref Color color) {
        // Its filters are applied after its matrix, so then its texture has both
        return GetShader(shader, sprite.MainIcon!.NeedsFullRender(sprite) ? ColorMatrix.Identity : sprite.ColorMatrixToApply,
            ref color, sprite.PlaneAlpha);
    }

    /// <param name="shader">What would be drawn with. It needs the parameters of the blend mode shaders.</param>
    /// <param name="own">The matrix of what's drawn, if it doesn't have it yet</param>
    /// <param name="color">The color to draw with. This changes it.</param>
    /// <param name="planeAlpha">The part of the color's alpha that comes after this, see <see cref="RendererMetaData.PlaneAlpha"/></param>
    public ShaderInstance GetShader(ShaderInstance shader, in ColorMatrix own, ref Color color, float planeAlpha = 1f) {
        if (planeAlpha > 0)
            color.A /= planeAlpha;

        var spriteColor = _keepsAlpha ? color.WithAlpha(1f) : color;
        var total = AddTo(own, ref color);
        color.A *= planeAlpha;
        return own.Equals(ColorMatrix.Identity) ? GetShader(shader, spriteColor) : WithMatrix(shader, total);
    }

    /// <param name="shader">What would be drawn with</param>
    /// <param name="spriteColor">What's applied before this</param>
    public ShaderInstance GetShader(ShaderInstance shader, Color spriteColor) {
        var key = (shader, spriteColor);
        if (!_shaders.TryGetValue(key, out var withMatrix)) {
            if (_shaders.Count == MaxShaders) // Something's own color is animated
                _shaders.Clear();

            withMatrix = WithMatrix(shader, AddTo(ColorMatrix.Identity, ref spriteColor));
            _shaders.Add(key, withMatrix);
        }

        return withMatrix;
    }

    /// <summary>
    /// Colors a light that's shown by a sprite
    /// </summary>
    public Color Apply(Color light) {
        var (r, g, b, _) = Apply(light.R, light.G, light.B, 1);

        return new(Math.Clamp(r, 0, 1), Math.Clamp(g, 0, 1), Math.Clamp(b, 0, 1));
    }

    private (float R, float G, float B, float A) Apply(float r, float g, float b, float a) {
        return (r * matrix.c11 + g * matrix.c21 + b * matrix.c31 + a * matrix.c41 + matrix.c51,
            r * matrix.c12 + g * matrix.c22 + b * matrix.c32 + a * matrix.c42 + matrix.c52,
            r * matrix.c13 + g * matrix.c23 + b * matrix.c33 + a * matrix.c43 + matrix.c53,
            r * matrix.c14 + g * matrix.c24 + b * matrix.c34 + a * matrix.c44 + matrix.c54);
    }

    private static ShaderInstance WithMatrix(ShaderInstance shader, in ColorMatrix matrix) {
        // RT's batching is a little broken and so we must duplicate the shader if we modify its parameters
        shader = shader.Duplicate();
        shader.SetParameter("colorMatrix", matrix.GetMatrix4());
        shader.SetParameter("offsetVector", matrix.GetOffsetVector());
        return shader;
    }
}
