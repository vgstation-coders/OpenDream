using OpenDreamShared.Dream;

namespace OpenDreamClient.Rendering;

// client.color. BYOND applies it to everything it draws on the map, once the sprite's own color, alpha and filters are: to
// each sprite, to a KEEP_TOGETHER group as a whole, and then again to plane masters. What has NO_CLIENT_COLOR, or is on
// something that has it, is left as it is. So is what nothing is drawn on, and other map controls.
internal sealed partial class DreamViewOverlay {
    private readonly ClientColorSystem _clientColorSystem;

    /// <summary>
    /// The color that <see cref="_clientColorMatrix"/> is of
    /// </summary>
    private ImmutableAppearance? _clientColor;
    private ClientColorMatrix? _clientColorMatrix;

    /// <summary>
    /// client.color does something this frame
    /// </summary>
    private bool _hasClientColor;

    /// <summary>
    /// Adds client.color to the sprites in view
    /// </summary>
    private void ApplyClientColor() {
        _hasClientColor = false;
        if (_clientColorSystem.Color is not { } clientColor)
            return;

        var color = clientColor.Color.WithAlpha(clientColor.Color.A * clientColor.Alpha / 255f);
        var isPlain = clientColor.ColorMatrix.Equals(ColorMatrix.Identity);
        if (isPlain && color == Color.White)
            return;

        if (clientColor != _clientColor) {
            _clientColor = clientColor;
            _clientColorMatrix = new(ColorMatrix.WithColor(clientColor.ColorMatrix, color));
        }

        _hasClientColor = true;
        foreach (var sprite in Sprites) {
            if ((sprite.AppearanceFlags & AppearanceFlags.NoClientColor) != 0)
                continue;

            var isOwnPlain = sprite.ColorMatrixToApply.Equals(ColorMatrix.Identity);
            if (sprite.IsPlaneMaster && !(isPlain && isOwnPlain)) {
                var ownColor = sprite.ColorToApply.WithAlpha(sprite.ColorToApply.A * sprite.AlphaToApply);

                sprite.ColorMatrixToApply = _clientColorMatrix!.AddTo(sprite.ColorMatrixToApply, ref ownColor);
                sprite.ColorToApply = ownColor;
                sprite.AlphaToApply = 1;
            } else if (isPlain && isOwnPlain && sprite.Particles == null) {
                sprite.ColorToApply *= color;
            } else {
                sprite.ClientColor = _clientColorMatrix;
            }
        }
    }

    /// <summary>
    /// The <see cref="RendererMetaData.ClientColor"/> to draw a sprite with now. A KEEP_TOGETHER group only gets it once it's
    /// finished, and what a plane's sprites cover or where they can be clicked has no colors.
    /// </summary>
    private ClientColorMatrix? GetClientColorMatrix(RendererMetaData sprite) {
        return sprite.WithoutFilters || IsDrawingCoverage || _fillingClickMap ? null : sprite.ClientColor;
    }
}
