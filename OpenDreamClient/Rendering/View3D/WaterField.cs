namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Turns which tiles have water into something smooth. water.swsl does the same as <see cref="Interpolate"/>.
/// </summary>
public static class WaterField {
    /// <summary>
    /// Finds how far each tile's middle is from land, in tiles: half a tile for water beside it, and 0 for land itself
    /// </summary>
    /// <param name="isWater">Which tiles have water, row by row</param>
    /// <param name="distances">Gets the distances</param>
    /// <param name="width">How many tiles a row has</param>
    /// <param name="most">Everything further than this is this far</param>
    public static void FindDistances(bool[] isWater, float[] distances, int width, float most) {
        var height = isWater.Length / width;
        for (var i = 0; i < isWater.Length; i++)
            distances[i] = isWater[i] ? most : 0;

        for (var y = 0; y < height; y++) {
            for (var x = 0; x < width; x++) {
                Near(x, y, -1, 0);
                Near(x, y, -1, -1);
                Near(x, y, 0, -1);
                Near(x, y, 1, -1);
            }
        }

        for (var y = height - 1; y >= 0; y--) {
            for (var x = width - 1; x >= 0; x--) {
                Near(x, y, 1, 0);
                Near(x, y, 1, 1);
                Near(x, y, 0, 1);
                Near(x, y, -1, 1);
            }
        }

        return;

        void Near(int x, int y, int stepX, int stepY) {
            int besideX = x + stepX, besideY = y + stepY;
            if (besideX < 0 || besideY < 0 || besideX >= width || besideY >= height)
                return;

            var step = stepX != 0 && stepY != 0 ? 1.41421356f : 1f;
            var beside = besideY * width + besideX;
            if (!isWater[beside])
                step -= 0.5f; // The shore is halfway

            distances[y * width + x] = Math.Min(distances[y * width + x], distances[beside] + step);
        }
    }

    /// <summary>
    /// Goes smoothly from the value at the middle of one tile to those of the ones around it
    /// </summary>
    /// <param name="point">The point, in tiles, where whole numbers are the corners of tiles</param>
    /// <param name="valueOf">The value of a tile</param>
    public static float Interpolate(Vector2 point, Func<Vector2i, float> valueOf) {
        var at = point - new Vector2(0.5f);
        var corner = new Vector2i((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y));
        var part = at - corner;
        part = part * part * (new Vector2(3) - 2 * part);

        var near = MathHelper.Lerp(valueOf(corner), valueOf(corner + new Vector2i(1, 0)), part.X);
        var far = MathHelper.Lerp(valueOf(corner + new Vector2i(0, 1)), valueOf(corner + new Vector2i(1, 1)), part.X);
        return MathHelper.Lerp(near, far, part.Y);
    }
}
