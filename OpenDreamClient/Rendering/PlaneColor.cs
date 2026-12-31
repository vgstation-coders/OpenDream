using OpenDreamShared.Dream;
using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering;

/// <summary>
/// The colors and alpha of a plane master, for those of its plane's sprites that are drawn somewhere else: what stands up in
/// the 3D view. They get them one by one, as the plane as a whole does in 2D.
/// </summary>
internal sealed class PlaneColor {
    private const int MaxShaders = 64;

    /// <summary>
    /// What it does to a sprite's colors, once <see cref="_alpha"/> is applied
    /// </summary>
    public ColorMatrix Matrix => _matrix;

    private readonly ColorMatrix _total;
    private readonly ColorMatrix _matrix;

    /// <summary>
    /// How much it fades the plane. It's applied like a sprite's own alpha, which also hides a sprite's shadow and light.
    /// </summary>
    private readonly float _alpha = 1;

    /// <summary>
    /// <see cref="_matrix"/>, if a color can do the same
    /// </summary>
    private readonly Color? _plain;

    /// <summary>
    /// The shaders with this added to them. Sprites with the same one are drawn all at once.
    /// </summary>
    private readonly Dictionary<ShaderInstance, ShaderInstance> _shaders = new();

    public PlaneColor(RendererMetaData master) {
        _total = FindTotal(master);
        _matrix = _total;

        if (_total.c14 == 0 && _total.c24 == 0 && _total.c34 == 0 && _total.c54 == 0 && _total.c44 is >= 0 and <= 1) {
            _alpha = _total.c44;

            // The matrix is applied after it, so it gets less alpha to turn into color
            if (_alpha > 0)
                _matrix.SetRow(3, _total.c41 / _alpha, _total.c42 / _alpha, _total.c43 / _alpha, 1);
            else
                _matrix.SetRow(3, 0, 0, 0, 1);
        }

        if (_matrix.IsPlainColor())
            _plain = new Color(_matrix.c11, _matrix.c22, _matrix.c33, _matrix.c44);
    }

    /// <summary>
    /// Whether this is still what a plane master looks like
    /// </summary>
    public bool IsOf(RendererMetaData master) {
        return _total.Equals(FindTotal(master));
    }

    /// <summary>
    /// Has a sprite drawn with this, after everything it has itself
    /// </summary>
    public void ApplyTo(RendererMetaData sprite) {
        sprite.AlphaToApply *= _alpha;
        sprite.PlaneAlpha = _alpha;

        // BLEND_MULTIPLY only scales what's behind it, which has this already
        if (_plain == Color.White || sprite.BlendMode == BlendMode.Multiply)
            return;

        if (_plain is { } plain && sprite.ClientColor == null && sprite.Particles == null)
            sprite.ColorToApply *= plain;
        else
            sprite.PlaneColor = this;
    }

    /// <param name="shader">What would be drawn with. It needs the parameters in plane_color.swsl.</param>
    public ShaderInstance GetShader(ShaderInstance shader) {
        if (!_shaders.TryGetValue(shader, out var withColor)) {
            if (_shaders.Count == MaxShaders)
                _shaders.Clear();

            withColor = shader.Duplicate();
            withColor.SetParameter("hasPlaneColor", true);
            withColor.SetParameter("planeColorMatrix", _matrix.GetMatrix4());
            withColor.SetParameter("planeColorOffset", _matrix.GetOffsetVector());
            _shaders.Add(shader, withColor);
        }

        return withColor;
    }

    private static ColorMatrix FindTotal(RendererMetaData master) {
        return ColorMatrix.WithColor(master.ColorMatrixToApply,
            master.ColorToApply.WithAlpha(master.ColorToApply.A * master.AlphaToApply));
    }
}
