using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// The 3D world plane: a plane of the 3D view's own, for everything that stands up. It's just below the lighting plane.
/// </summary>
/// <remarks>
/// There's no depth buffer to sort what stands up, so it's drawn far to near onto this one plane. What lies flat is on the
/// planes below it, so it never covers anything.
/// </remarks>
internal sealed class WorldPlane(IView3DOverlay overlay, View3DTiles tiles, IClyde clyde) {
    /// <summary>
    /// Far to near, and from the sides to the middle
    /// </summary>
    public static readonly Comparison<RendererMetaData> DrawOrder = (a, b) => {
        var val = b.View3D.Depth.CompareTo(a.View3D.Depth);
        if (val != 0)
            return val;

        val = b.View3D.Lateral.CompareTo(a.View3D.Lateral);
        return val != 0 ? val : a.CompareTo(b);
    };

    /// <summary>
    /// The plane itself, or null while the 3D view is off
    /// </summary>
    public DreamPlane? Plane { get; private set; }

    /// <summary>
    /// It's drawn just before the first plane that's this one or above
    /// </summary>
    public int InsertBefore { get; private set; } = int.MaxValue;

    /// <summary>
    /// Readies the plane for this frame, and works out where it goes among the planes
    /// </summary>
    /// <param name="size">The planes' render target size</param>
    public void Prepare(Vector2i size) {
        if (Plane == null) {
            Plane = new(CreateTarget(size));
        } else {
            if (Plane.RenderTarget.Size != size)
                Plane.SetMainRenderTarget(CreateTarget(size));

            Plane.Clear();
        }

        InsertBefore = tiles.LightingPlane;
        if (InsertBefore != int.MaxValue)
            return;

        // No lighting plane: just above the highest plane anything stands up on
        var highest = int.MinValue;
        foreach (var sprite in overlay.Sprites) {
            if (sprite.View3D.StandsUp)
                highest = Math.Max(highest, sprite.Plane);
        }

        if (highest != int.MinValue)
            InsertBefore = highest + 1;
    }

    /// <summary>
    /// Puts a sprite on this plane instead of its own, if that's where it goes
    /// </summary>
    /// <returns>Whether it was</returns>
    public bool TryAdd(RendererMetaData sprite) {
        if (sprite.Plane >= InsertBefore || sprite.View3D is { StandsUp: false, Seen: View3DSeen.Normally })
            return false;

        Plane!.Sprites.Add(sprite);
        return true;
    }

    /// <summary>
    /// Puts the sprites in order, once all of them and the plane masters are there. The master of the plane a sprite would be
    /// on in 2D can still hide it: vgstation13 hides ghosts that way.
    /// </summary>
    public void Finish() {
        foreach (var sprite in Plane!.Sprites) {
            if (overlay.Planes.TryGetValue(sprite.Plane, out var plane))
                plane.ApplyMasterTo(sprite);
        }

        Plane.Sprites.Sort(DrawOrder);
    }

    /// <summary>
    /// Lets go of the plane, when the 3D view is turned off
    /// </summary>
    public void Dispose() {
        Plane?.Dispose();
        Plane = null;
    }

    private IRenderTexture CreateTarget(Vector2i size) {
        return clyde.CreateRenderTarget(size, new(RenderTargetPool.ColorFormat), name: "3D World");
    }
}
