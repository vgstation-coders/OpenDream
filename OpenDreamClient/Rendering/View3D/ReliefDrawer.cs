using Robust.Client.Graphics;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Draws pipes and cables with no floor over them (<see cref="View3DKind.Relief"/>), which stand out of the ground with the
/// shapes from <see cref="ReliefShapes"/>
/// </summary>
internal sealed class ReliefDrawer(QuadBatch batch, View3DCamera camera, ReliefShapes shapes, HoleDrawer holes) {
    /// <summary>
    /// What can be clicked is being drawn or listed, instead of what's shown
    /// </summary>
    public bool IsMouseMap;

    /// <summary>The sprites waiting to be drawn with the others around them, and the shape of each</summary>
    private readonly List<(SpriteQuad.Saved Quad, ReliefShapes.Shape Shape)> _queue = new();

    /// <summary>
    /// Queues a sprite to be drawn in layers from the ground up, together with the sprites next to it
    /// </summary>
    /// <returns>False if it has to be drawn flat instead</returns>
    public bool Draw(SpriteQuad quad) {
        var sprite = quad.Sprite.View3D;

        // The mouse map is drawn last. What can be clicked anywhere on its icon is a white square there.
        if (IsMouseMap ? quad.Texture == Texture.White : sprite.Relief == null)
            sprite.Relief = IsMouseMap ? null : shapes.Find(quad.Texture, quad.Size, quad.Color, quad.Sprite);
        if (sprite.Relief is not { } shape)
            return false;

        _queue.Add((quad.Save(), shape));
        return true;
    }

    /// <summary>
    /// Forgets the queued sprites
    /// </summary>
    public void Clear() {
        _queue.Clear();
    }

    /// <summary>
    /// Draws the queued pipes, a layer at a time. A layer covers the ones below it, whichever sprite they belong to.
    /// </summary>
    public void Flush() {
        if (_queue.Count == 0)
            return;

        int lowest = 0, highest = 0;
        foreach (var (quad, shape) in _queue) {
            var ground = GroundOf(quad);
            lowest = Math.Min(lowest, ground);
            highest = Math.Max(highest, ground + shape.Bottom + shape.Layers.Length - 1);
        }

        for (var level = lowest; level <= highest; level++) {
            var z = level / (float)camera.IconSize;

            foreach (var (quad, shape) in _queue) {
                var height = level - GroundOf(quad);
                if (height < (IsMouseMap ? 1 : 0))
                    continue;

                var layer = height == 0 ? 0 : height - shape.Bottom;
                if (layer >= shape.Layers.Length || (layer <= 0 && height != 0))
                    continue;

                var (page, uv) = shape.Layers[layer];
                batch.SetCorner(0, new Vector3(quad.Corner0, z), uv.BottomLeft);
                batch.SetCorner(1, new Vector3(quad.Corner1, z), uv.BottomRight);
                batch.SetCorner(2, new Vector3(quad.Corner2, z), uv.TopRight);
                batch.SetCorner(3, new Vector3(quad.Corner3, z), uv.TopLeft);
                if (level < 0)
                    holes.Queue(quad.Sprite.View3D, page, quad.Shader, quad.Color, batch.World, batch.UV);
                else
                    batch.Queue(page, quad.Shader, quad.Color);
            }
        }

        Clear();
    }

    /// <summary>
    /// How high the ground under a sprite is, in pixels
    /// </summary>
    private int GroundOf(SpriteQuad.Saved quad) {
        return (int)MathF.Round(quad.Sprite.View3D.Lift * camera.IconSize);
    }
}
