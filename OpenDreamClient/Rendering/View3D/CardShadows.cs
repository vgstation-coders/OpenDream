using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Shadows on the ground under cards (opendream.view3d_shadows)
/// </summary>
internal sealed class CardShadows(QuadBatch batch, View3DCamera camera, View3DSettings settings, View3DTiles tiles, IClyde clyde) {
    /// <summary>
    /// How dark the middle of a shadow is
    /// </summary>
    private const float Alpha = 0.38f;

    /// <summary>
    /// A card drawn higher than this above its bottom, in tiles, isn't standing on the ground
    /// </summary>
    private const float MaxRise = 0.35f;

    /// <summary>
    /// A card drawn further than this to a side, in tiles, is on the edge of its tile: a light on a wall, an open firelock
    /// </summary>
    private const float MaxShift = 0.2f;

    private Texture? _texture;

    /// <summary>
    /// Works out the shadow of a card, from the direction of its icon state that faces the camera
    /// </summary>
    /// <param name="atom">The map atom's own sprite</param>
    /// <param name="hasOverlays">It's drawn with other sprites, so it may be empty itself, like a mob made of overlays</param>
    public void SetUp(RendererMetaData atom, bool hasOverlays) {
        if (!settings.Shadows)
            return;

        if (atom.MainIcon is not { DMI: { } dmi } icon ||
            dmi.GetFootPixels(icon.IconState, View3DTurn.TurnDirection(icon.Direction, -camera.Quarter)) is not { } foot) {
            atom.View3D.ShadowWidth = hasOverlays ? 0.8f : 0f;
            return;
        }

        // Something as wide as its tile joins up with the next one, such as a counter, and separate shadows would show
        // the joins
        var rise = (dmi.IconSize.Y - foot.Bottom) / (float)camera.IconSize;
        var shift = (foot.Left + foot.Right - dmi.IconSize.X) / 2f / camera.IconSize;
        if (rise > MaxRise || MathF.Abs(shift) > MaxShift || foot.Width >= dmi.IconSize.X - 1)
            return;

        // Wider than its feet, or it'd hide most of its shadow
        atom.View3D.ShadowWidth = Math.Clamp((foot.Width * 1.2f + camera.IconSize * 0.3f) / camera.IconSize, 0.4f, 2f);
        atom.View3D.ShadowFoot = new Vector2(shift, rise);
    }

    /// <summary>
    /// Draws the shadows of the cards among some sprites
    /// </summary>
    public void Draw(List<RendererMetaData> sprites) {
        if (!settings.Shadows)
            return;

        foreach (var sprite in sprites) {
            if (sprite.AlphaToApply * sprite.ColorToApply.A < 0.5f)
                continue;

            // What hangs on a box, or is on a box's tile or on a table, doesn't stand on the ground
            if (sprite.View3D is { ShadowWidth: > 0, Kind: View3DKind.Upright, Lift: 0 } && !tiles.Boxes.Contains(sprite.View3D.AtomTile))
                Draw(sprite.View3D);
        }
    }

    private void Draw(View3DSprite card) {
        _texture ??= GeneratedTextures.CreateShadow(clyde);

        // Under its feet as drawn, which show further away on the ground than the bottom of the card does
        var ground = card.Ground + camera.Right * card.ShadowFoot.X;
        var rise = card.ShadowFoot.Y;
        ground += (ground - camera.GroundPosition) * (rise / Math.Max(0.1f, camera.Position.Z - rise));

        var right = camera.Right * (card.ShadowWidth / 2);
        var ahead = camera.Forward * (card.ShadowWidth * 0.35f);
        batch.SetCorner(0, new Vector3(ground - right - ahead, 0), Vector2.Zero);
        batch.SetCorner(1, new Vector3(ground + right - ahead, 0), Vector2.UnitX);
        batch.SetCorner(2, new Vector3(ground + right + ahead, 0), Vector2.One);
        batch.SetCorner(3, new Vector3(ground - right + ahead, 0), Vector2.UnitY);
        batch.Queue(_texture, null, Color.White.WithAlpha(Alpha));
    }
}
