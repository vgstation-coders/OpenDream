using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// What the sprite, icon state and placing of a map atom say about the shape it has in the 3D view
/// </summary>
internal static class AtomShapes {
    /// <summary>
    /// The most opaque a panel's glass gets. Some icons draw theirs nearly solid, as it's only seen from above in 2D.
    /// </summary>
    private const float GlassAlpha = 0.5f;

    /// <summary>
    /// Whether an icon is bigger than a tile both ways
    /// </summary>
    public static bool IsBig(RendererMetaData atom, int iconSize) {
        return atom.MainIcon?.DMI?.IconSize is { } size && size.X > iconSize && size.Y > iconSize;
    }

    /// <summary>
    /// Whether an atom is drawn over the tiles all around its own: smoke, an explosion. Its middle is right above the middle
    /// of its tile, instead of its bottom edge standing on the ground.
    /// </summary>
    public static bool IsCentred(RendererMetaData atom, Vector2 atomBase, int iconSize) {
        if (!IsBig(atom, iconSize))
            return false;

        var middle = atom.Position + (Vector2)atom.MainIcon!.DMI!.IconSize / (2f * iconSize) - atomBase - new Vector2(0.5f);
        return MathF.Abs(middle.X) < 0.25f && MathF.Abs(middle.Y) < 0.25f;
    }

    /// <summary>
    /// Whether a panel is an open door, going by its icon state. Only its track is left, which lies on the floor.
    /// </summary>
    public static bool IsOpen(RendererMetaData atom) {
        return atom.MainIcon?.IconState?.Contains("open", StringComparison.OrdinalIgnoreCase) ?? false;
    }

    /// <summary>
    /// Whether an atom is a door sliding open or closed, going by the name of the flick() it's playing. It may already be on
    /// the layer of an open one, which lies on the floor.
    /// </summary>
    public static bool IsMovingDoor(RendererMetaData atom) {
        return atom.Flick?.IconState is { } state && state.Contains("door", StringComparison.Ordinal) &&
               (state.Contains("opening", StringComparison.Ordinal) || state.Contains("closing", StringComparison.Ordinal));
    }

    /// <summary>
    /// Whether an atom's transform turns it nearer a quarter turn than upright or upside down. Games lay mobs down
    /// that way, so in 3D it lies on the ground instead of standing up sideways.
    /// </summary>
    public static bool IsOnItsSide(Matrix3x2 transform) {
        return MathF.Abs(transform.M12) > MathF.Abs(transform.M11);
    }

    /// <summary>
    /// Whether an atom's sprite leaves the top half of its icon empty
    /// </summary>
    public static bool IsLow(RendererMetaData atom) {
        if (atom.MainIcon is not { DMI: { } dmi } icon)
            return false;

        var topHalf = new UIBox2i(0, 0, dmi.IconSize.X, dmi.IconSize.Y / 2);
        return dmi.GetState(icon.IconState) != null && dmi.GetFilledPixels(icon.IconState, icon.Direction, topHalf) == null;
    }

    /// <summary>
    /// Whether a movable's pixel offset moves it off its own tile
    /// </summary>
    public static bool IsOffItsTile(RendererMetaData atom, Vector2 atomBase, int iconSize) {
        var offset = atom.Position - atomBase;
        offset.X += ((atom.MainIcon?.DMI?.IconSize.X ?? iconSize) - iconSize) / (2f * iconSize); // Wide icons are centred

        return MathF.Abs(offset.X) > 0.5f || MathF.Abs(offset.Y) > 0.5f;
    }

    /// <summary>
    /// Whether a screen object is as big as the view
    /// </summary>
    /// <param name="sprite">The screen object</param>
    /// <param name="view">The tiles the view shows</param>
    /// <param name="iconSize">Pixels per tile</param>
    public static bool CoversView(RendererMetaData sprite, ViewRange view, int iconSize) {
        return sprite.MainIcon?.DMI is { } dmi &&
               MathF.Abs(sprite.TransformToApply.M11) * dmi.IconSize.X >= view.Width * iconSize &&
               MathF.Abs(sprite.TransformToApply.M22) * dmi.IconSize.Y >= view.Height * iconSize;
    }

    /// <summary>
    /// Whether an atom's sprite only fills a strip along one edge of its icon, no deeper than a third of it and at least
    /// half as long as that edge: a side window, a border firelock
    /// </summary>
    /// <param name="atom">The atom's own sprite</param>
    /// <param name="iconSize">Pixels per tile</param>
    /// <param name="onlyFull">Leave out the rows of the strip that don't go all the way along it: the struts of a
    /// barricade</param>
    /// <param name="footprint">The strip, in map coordinates</param>
    /// <param name="glass">If it's see-through, see <see cref="View3DSprite.PanelGlass"/></param>
    public static bool FindEdgePanel(RendererMetaData atom, int iconSize, bool onlyFull, out Box2 footprint,
        out (Vector2 Point, float Fade)? glass) {
        footprint = default;
        glass = null;
        if (atom.MainIcon is not { DMI: { } dmi } icon)
            return false;

        var frames = dmi.GetState(icon.IconState)?.GetFrames(icon.Direction);
        if (frames is not { Length: > 0 } || dmi.GetFrameShape(frames[0]) is not { } shape)
            return false;

        var size = dmi.IconSize;
        var bounds = shape.Bounds;
        var onEdge = bounds.Width * 2 >= size.X && (bounds.Top * 3 >= size.Y * 2 || bounds.Bottom * 3 <= size.Y) ||
                     bounds.Height * 2 >= size.Y && (bounds.Left * 3 >= size.X * 2 || bounds.Right * 3 <= size.X);
        if (!onEdge)
            return false;
        if (onlyFull)
            bounds = OnlyFullRows(bounds);

        footprint = new Box2(PixelToMap(bounds.Left, bounds.Bottom), PixelToMap(bounds.Right, bounds.Top));
        if (shape.Glass is { } pixel)
            glass = (PixelToMap(pixel.X + 0.5f, pixel.Y + 0.5f), MathF.Min(1, GlassAlpha / shape.GlassAlpha));

        return true;

        // Pixels count down from the icon's top, and map coordinates go up
        Vector2 PixelToMap(float x, float y) => atom.Position + new Vector2(x, size.Y - y) / iconSize;

        UIBox2i OnlyFullRows(UIBox2i strip) {
            if (strip.Width >= strip.Height) {
                while (strip is { Height: > 1, Top: > 0 } && !IsFull(strip with { Bottom = strip.Top + 1 }))
                    strip.Top++;
                while (strip.Height > 1 && strip.Bottom < size.Y && !IsFull(strip with { Top = strip.Bottom - 1 }))
                    strip.Bottom--;
            } else {
                while (strip is { Width: > 1, Left: > 0 } && !IsFull(strip with { Right = strip.Left + 1 }))
                    strip.Left++;
                while (strip.Width > 1 && strip.Right < size.X && !IsFull(strip with { Left = strip.Right - 1 }))
                    strip.Right--;
            }

            return strip;
        }

        bool IsFull(UIBox2i row) => dmi.GetFilledPixels(icon.IconState, icon.Direction, row) == row;
    }

    /// <summary>
    /// The part of its tile a table's top covers, in tiles. The rows of its sprite above its front edge show its top,
    /// squashed by the 2D view's angle, so they're stretched from the front of the tile to the back.
    /// </summary>
    /// <param name="table">Its own sprite</param>
    /// <param name="tableFront"><see cref="View3DRules.TableFront"/></param>
    public static Box2 TableFootprint(RendererMetaData table, int tableFront) {
        if (table.MainIcon is not { DMI: { } dmi } icon)
            return new Box2(0, 0, 1, 1);

        var size = dmi.IconSize;
        var rows = Math.Clamp(size.Y - tableFront, 1, size.Y);
        if (dmi.GetFilledPixels(icon.IconState, icon.Direction, new UIBox2i(0, 0, size.X, rows)) is not { } top)
            return new Box2(0, 0, 1, 1);

        return new Box2(top.Left / (float)size.X, 1 - top.Bottom / (float)rows, top.Right / (float)size.X,
            1 - top.Top / (float)rows);
    }

    /// <summary>
    /// The part of its tile a counter's flap covers, in tiles. Across a counter that goes east to west, its sprite is
    /// squashed as the counter's top is.
    /// </summary>
    /// <param name="flap">Its own sprite</param>
    /// <param name="tableFront"><see cref="View3DRules.TableFront"/></param>
    public static Box2 FlapFootprint(RendererMetaData flap, int tableFront) {
        if (flap.MainIcon is not { DMI: { } dmi } icon ||
            dmi.GetFilledPixels(icon.IconState, icon.Direction, new UIBox2i(Vector2i.Zero, dmi.IconSize)) is not { } filled)
            return new Box2(0, 0, 1, 1);

        var size = dmi.IconSize;
        var alongX = (icon.Direction & (AtomDirection.East | AtomDirection.West)) == 0;
        var rows = alongX ? Math.Clamp(size.Y - tableFront, 1, size.Y) : size.Y;

        return new Box2(filled.Left / (float)size.X, alongX ? 0 : 1 - filled.Bottom / (float)rows, filled.Right / (float)size.X,
            1 - filled.Top / (float)rows);
    }
}
