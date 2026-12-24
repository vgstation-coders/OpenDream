using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenDreamClient.Rendering;

/// <summary>
/// Gives a flat 2D sprite of a pipe or cable a shape with height, for the 3D view (<see cref="View3DRules.Pipes"/>)
/// </summary>
/// <remarks>
/// The sprite is seen from above, so each of its pixels is the top of a column. How high a column is comes from how wide the
/// sprite is there and how far in from its edge the pixel is: a pipe is as high as it's wide, and round. The columns are
/// drawn a layer at a time, one pixel high each, from the ground up. The camera is always above them, so each layer covers
/// what's under it.
/// What's drawn above something else in 2D lies on top of it: a cable goes over the pipe it crosses. It rises to it gradually,
/// and leaves a gap between it and the ground there.
/// </remarks>
public static class SpriteRelief {
    /// <summary>
    /// The highest a sprite gets, in pixels. Wider ones (disposal pipes) are half sunk into the ground.
    /// </summary>
    public const int MaxHeight = 8;

    /// <summary>
    /// How high what isn't round gets, in pixels: valves, pumps
    /// </summary>
    public const int BoxHeight = 7;

    /// <summary>
    /// The half-width of a sprite, in pixels, up to which it's a pipe rather than the body of a valve or pump
    /// </summary>
    private const float MaxPipeRadius = 3;

    /// <summary>
    /// How far from the edge of its tile a pipe starts going down under the floor next to it, in pixels
    /// </summary>
    private const float DiveLength = 7;

    /// <summary>
    /// How far before what it crosses a sprite starts rising, for each pixel it has to rise. It's less where the sprite ends
    /// before that.
    /// </summary>
    private const float ClimbLength = 2;

    /// <summary>
    /// How light the slope of a sprite that rises over another one is, next to its top
    /// </summary>
    private const float SlopeLight = 0.9f;

    /// <summary>
    /// The furthest from an edge that's looked for, in pixels. Further in, it's all the same height.
    /// </summary>
    private const int Reach = 10;

    private const byte FilledAlpha = 128;

    private static readonly (int X, int Y)[] Steps = [(1, 0), (-1, 0), (0, 1), (0, -1)];
    private static readonly (int X, int Y)[] DiagonalSteps = [(1, 1), (-1, 1), (1, -1), (-1, -1)];

    /// <summary>
    /// The layers of one sprite, and how high it leaves the tile
    /// </summary>
    /// <param name="Layers">Each layer's pixels, row by row from the top, from the lowest layer up</param>
    /// <param name="Bottom">How many pixels above the ground the lowest layer starts</param>
    /// <param name="Shade">Darkens the ground next to the sprite</param>
    /// <param name="Tops">How high each pixel of the tile is with the sprite on it</param>
    public sealed record Stack(Rgba32[][] Layers, int Bottom, Rgba32[] Shade, byte[] Tops);

    /// <summary>
    /// How thick each pixel of a sprite is, in pixels. 0 where there's nothing.
    /// </summary>
    /// <param name="pixels">The sprite, row by row from the top</param>
    /// <param name="size">How wide and high it is</param>
    /// <param name="boxy">It's a valve or a pump, with a flat top where it's wider than a pipe</param>
    public static byte[] FindThickness(Rgba32[] pixels, int size, bool boxy) {
        // How far in from the edge each pixel is, and the same for the middle of the widest part it belongs to
        var depths = new float[size * size];
        var radii = new float[size * size];
        for (var y = 0; y < size; y++) {
            for (var x = 0; x < size; x++) {
                if (IsFilled(x, y))
                    depths[y * size + x] = FindDepth(x, y);
            }
        }

        for (var y = 0; y < size; y++) {
            for (var x = 0; x < size; x++) {
                var radius = depths[y * size + x];
                var reach = (int)MathF.Ceiling(radius);

                for (var j = Math.Max(0, y - reach); j <= Math.Min(size - 1, y + reach); j++) {
                    for (var i = Math.Max(0, x - reach); i <= Math.Min(size - 1, x + reach); i++) {
                        if (Distance(i - x, j - y) < radius)
                            radii[j * size + i] = Math.Max(radii[j * size + i], radius);
                    }
                }
            }
        }

        var thickness = new byte[size * size];
        for (var i = 0; i < thickness.Length; i++) {
            float depth = depths[i], radius = radii[i];
            if (depth == 0)
                continue;

            if (boxy && radius > MaxPipeRadius) {
                thickness[i] = (byte)(depth < 1 ? BoxHeight - 1 : BoxHeight);
                continue;
            }

            // Round from its widest up, and straight down to the ground from there
            var height = Math.Clamp(2 * radius, 2, MaxHeight);
            var widest = Math.Max(0, height - radius);
            thickness[i] = (byte)Math.Max(1, MathF.Round(widest + (height - widest) * Rise(depth / radius)));
        }

        return thickness;

        // Pipes go on past the edge of their tile
        bool IsFilled(int x, int y) {
            return pixels[Math.Clamp(y, 0, size - 1) * size + Math.Clamp(x, 0, size - 1)].A >= FilledAlpha;
        }

        // A valve's corners belong to it as much as its sides do
        float Distance(int x, int y) => boxy ? Math.Max(Math.Abs(x), Math.Abs(y)) : MathF.Sqrt(x * x + y * y);

        float FindDepth(int x, int y) {
            float nearest = Reach;
            for (var j = -Reach; j <= Reach; j++) {
                for (var i = -Reach; i <= Reach; i++) {
                    var distance = Distance(i, j);
                    if (distance < nearest && !IsFilled(x + i, y + j))
                        nearest = distance;
                }
            }

            return nearest - 0.5f;
        }
    }

    /// <summary>
    /// Puts a sprite on top of what's on its tile already
    /// </summary>
    /// <param name="pixels">The sprite, row by row from the top</param>
    /// <param name="thickness">How thick it is, see <see cref="FindThickness"/></param>
    /// <param name="size">How wide and high the sprite and the tile are</param>
    /// <param name="offset">How far the sprite is from its place on the tile, in pixels right and down</param>
    /// <param name="under">How high each pixel of the tile is under the atom the sprite belongs to</param>
    /// <param name="tops">How high each pixel of the tile is with what's drawn of that atom so far. The sprite paints over
    /// that, rather than lying on top of it.</param>
    /// <param name="dives">The edges of the tile where it goes under a floor</param>
    public static Stack Build(Rgba32[] pixels, byte[] thickness, int size, Vector2i offset, byte[] under, byte[] tops,
        AtomDirection dives) {
        var columnTops = new int[size * size];
        var columnBottoms = new int[size * size];
        var newTops = (byte[])tops.Clone();
        var highest = 0;

        var grounds = new int[size * size];
        for (var y = 0; y < size; y++) {
            for (var x = 0; x < size; x++) {
                if (TileIndex(x, y) is var tile and not -1)
                    grounds[y * size + x] = under[tile];
            }
        }

        SmoothClimbs(grounds, pixels, thickness, size);

        for (var y = 0; y < size; y++) {
            for (var x = 0; x < size; x++) {
                var i = y * size + x;
                if (pixels[i].A == 0)
                    continue;

                var tile = TileIndex(x, y);
                var ground = grounds[i];
                var painted = tile == -1 ? 0 : tops[tile];
                var thick = thickness[i] == 0 ? 0 : Math.Max(1, (int)MathF.Round(thickness[i] * DiveScale(x, y)));

                columnTops[i] = Math.Max(1, Math.Max(ground + thick, painted));
                columnBottoms[i] = Math.Min(ground, columnTops[i] - 1);
                highest = Math.Max(highest, columnTops[i]);
                if (tile != -1 && thick != 0)
                    newTops[tile] = (byte)columnTops[i];
            }
        }

        // Where it goes up or down, its columns reach down to the ones next to them
        var climbs = new int[size * size]; // How far down along the sprite, rather than at its round sides
        var lowest = highest;
        for (var y = 0; y < size; y++) {
            for (var x = 0; x < size; x++) {
                var i = y * size + x;
                if (columnTops[i] == 0)
                    continue;

                foreach (var (stepX, stepY) in Steps) {
                    int nextX = x + stepX, nextY = y + stepY;
                    if (nextX < 0 || nextY < 0 || nextX >= size || nextY >= size || columnTops[nextY * size + nextX] == 0)
                        continue;

                    columnBottoms[i] = Math.Min(columnBottoms[i], columnTops[nextY * size + nextX] - 1);
                    climbs[i] = Math.Max(climbs[i], grounds[i] - grounds[nextY * size + nextX]);
                }

                lowest = Math.Min(lowest, columnBottoms[i]);
            }
        }

        var layers = new Rgba32[highest - lowest][];
        for (var layer = 0; layer < layers.Length; layer++) {
            var height = lowest + layer;

            layers[layer] = new Rgba32[size * size];
            for (var i = 0; i < columnTops.Length; i++) {
                if (height < columnBottoms[i] || height >= columnTops[i])
                    continue;

                layers[layer][i] = height < columnTops[i] - 1 && height >= columnTops[i] - 1 - climbs[i]
                    ? Darken(pixels[i], SlopeLight)
                    : ShadeSide(pixels[i], height - columnBottoms[i] + 1, columnTops[i] - columnBottoms[i]);
            }
        }

        return new Stack(layers, lowest, FindShade(), newTops);

        int TileIndex(int x, int y) {
            x += offset.X;
            y += offset.Y;
            return x < 0 || y < 0 || x >= size || y >= size ? -1 : y * size + x;
        }

        float DiveScale(int x, int y) {
            var edge = DiveLength;
            if ((dives & AtomDirection.North) != 0)
                edge = Math.Min(edge, y + offset.Y + 0.5f);
            if ((dives & AtomDirection.South) != 0)
                edge = Math.Min(edge, size - y - offset.Y - 0.5f);
            if ((dives & AtomDirection.West) != 0)
                edge = Math.Min(edge, x + offset.X + 0.5f);
            if ((dives & AtomDirection.East) != 0)
                edge = Math.Min(edge, size - x - offset.X - 0.5f);

            return Rise(edge / DiveLength);
        }

        Rgba32[] FindShade() {
            var shade = new Rgba32[size * size];
            for (var y = 0; y < size; y++) {
                for (var x = 0; x < size; x++) {
                    var tile = TileIndex(x, y);
                    if (tile == -1)
                        continue;

                    if (newTops[tile] != 0) {
                        if (columnBottoms[y * size + x] > 0 && tops[tile] == 0) // It's above the bare ground here
                            shade[y * size + x] = new Rgba32(0, 0, 0, 90);
                        continue;
                    }

                    var nearest = int.MaxValue; // Squared
                    for (var j = Math.Max(0, y - 2); j <= Math.Min(size - 1, y + 2); j++) {
                        for (var i = Math.Max(0, x - 2); i <= Math.Min(size - 1, x + 2); i++) {
                            if (thickness[j * size + i] != 0 && columnBottoms[j * size + i] == 0)
                                nearest = Math.Min(nearest, (i - x) * (i - x) + (j - y) * (j - y));
                        }
                    }

                    if (nearest <= 4)
                        shade[y * size + x] = new Rgba32(0, 0, 0, (byte)(nearest <= 2 ? 90 : 40));
                }
            }

            return shade;
        }
    }

    /// <summary>
    /// Makes a sprite rise gradually to what it lies on, rather than all at once
    /// </summary>
    /// <param name="grounds">How high what's under each pixel of the sprite is. It's changed to how high the sprite is there.</param>
    /// <param name="pixels">The sprite, row by row from the top</param>
    /// <param name="thickness">How thick it is, see <see cref="FindThickness"/></param>
    /// <param name="size">How wide and high it is</param>
    private static void SmoothClimbs(int[] grounds, Rgba32[] pixels, byte[] thickness, int size) {
        var under = (int[])grounds.Clone();
        var highest = 0;
        for (var i = 0; i < under.Length; i++) {
            if (thickness[i] != 0)
                highest = Math.Max(highest, under[i]);
        }

        if (highest == 0)
            return;

        var sprite = new bool[size * size];
        var edges = new bool[size * size]; // Where it leaves its icon, and goes on on the next tile
        for (var i = 0; i < sprite.Length; i++) {
            sprite[i] = pixels[i].A != 0;
            edges[i] = sprite[i] && (i % size == 0 || i % size == size - 1 || i / size == 0 || i / size == size - 1);
        }

        // It's as high as the highest of the climbs to everything it lies on
        for (var height = 1; height <= highest; height++) {
            var level = height;
            var fromTop = FindDistances(sprite, size, i => thickness[i] != 0 && under[i] >= level);

            // It has to be down at its edges, to meet the sprite on the next tile. It's up at one if any of its width there is.
            var alongEdge = FindDistances(edges, size, i => fromTop[i] == 0);
            var fromEdge = FindDistances(sprite, size, i => edges[i] && float.IsPositiveInfinity(alongEdge[i]));

            for (var i = 0; i < under.Length; i++) {
                if (fromTop[i] is 0 or float.PositiveInfinity)
                    continue;

                var into = fromTop[i] / Math.Min(ClimbLength * height, fromTop[i] + fromEdge[i]);
                if (into < 1)
                    grounds[i] = Math.Max(grounds[i], (int)MathF.Round(height * (1 - into * into * (3 - 2 * into))));
            }
        }
    }

    /// <summary>
    /// How far each pixel of a shape is from the nearest one that it starts from, without leaving the shape. Infinity if it
    /// can't be reached.
    /// </summary>
    private static float[] FindDistances(bool[] shape, int size, Func<int, bool> isStart) {
        var distances = new float[size * size];
        var queue = new Queue<int>();
        for (var i = 0; i < distances.Length; i++) {
            distances[i] = float.PositiveInfinity;
            if (!shape[i] || !isStart(i))
                continue;

            distances[i] = 0;
            queue.Enqueue(i);
        }

        while (queue.TryDequeue(out var i)) {
            foreach (var step in Steps)
                Visit(i, step, 1);
            foreach (var step in DiagonalSteps)
                Visit(i, step, MathF.Sqrt(2));
        }

        return distances;

        void Visit(int from, (int X, int Y) step, float length) {
            int x = from % size + step.X, y = from / size + step.Y;
            if (x < 0 || y < 0 || x >= size || y >= size)
                return;

            var to = y * size + x;
            if (!shape[to] || distances[to] <= distances[from] + length)
                return;

            distances[to] = distances[from] + length;
            queue.Enqueue(to);
        }
    }

    /// <summary>
    /// How high a quarter circle is, part of the way in from its foot. Both from 0 to 1.
    /// </summary>
    private static float Rise(float into) {
        var left = 1 - Math.Clamp(into, 0, 1);

        return MathF.Sqrt(1 - left * left);
    }

    /// <summary>
    /// The color of a column part of the way up it. Its top is as drawn, and its sides are darker towards the ground.
    /// </summary>
    private static Rgba32 ShadeSide(Rgba32 pixel, int height, int top) {
        if (height == top)
            return pixel;

        return Darken(pixel, 0.45f + 0.35f * height / top);
    }

    private static Rgba32 Darken(Rgba32 pixel, float light) {
        return new Rgba32((byte)(pixel.R * light), (byte)(pixel.G * light), (byte)(pixel.B * light), pixel.A);
    }
}
