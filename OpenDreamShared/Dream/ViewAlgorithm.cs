using System;
using System.Collections.Generic;
using System.Threading;

namespace OpenDreamShared.Dream;

public static class ViewAlgorithm {
    [Flags]
    public enum VisibilityFlags {
        LineOfSight = 1,
        Normal = 2,
        Infrared = 4
    }

    public sealed class Tile {
        public bool Opaque;

        /// <summary>
        /// The turf itself is opaque (a wall), not only something on it (a closed door)
        /// </summary>
        public bool OpaqueTurf;

        /// <summary>
        /// The highest luminosity of the turf and the movables directly on it (not ones inside them)
        /// </summary>
        public int Luminosity;

        /// <summary>
        /// The tile's area is lit (has a non-zero luminosity). This lights only the tile itself.
        /// </summary>
        public bool Lit;

        public int InfraredLuminosity;

        /// <summary>
        /// The distance from the eye in tiles
        /// </summary>
        public int DeltaX, DeltaY;

        private int AbsDeltaX => Math.Abs(DeltaX);
        private int AbsDeltaY => Math.Abs(DeltaY);

        public int MaxDelta => Math.Max(AbsDeltaX, AbsDeltaY);
        public int SumDelta => AbsDeltaX + AbsDeltaY;

        // Values used during calculation
        public int Vis;
        public int Vis2;

        /// <summary>
        /// The light reaching this tile, as a luminosity (1 lights only this tile). Set by the light loop.
        /// </summary>
        public int Lamp;

        public VisibilityFlags Visibility;
        public bool IsVisible => ((Visibility & VisibilityFlags.Normal) != 0);
    }

    /// <summary>
    /// Tiles waiting to spread their light, by light level. Index = x * height + y.
    /// A call takes these for its own use and puts them back when done. A server and a client can share a process
    /// (integration tests), and the client sandbox doesn't allow [ThreadStatic].
    /// </summary>
    private static List<int>[]? _spareLightBuckets;

    // As described by https://www.byond.com/forum/post/2130277#comment20659267
    // Step 1 is done by the calling code so this can be shared between server and client
    /// <param name="tiles">The view grid, with the eye in the centre. Only lights inside it count, as in BYOND.</param>
    /// <param name="ignoreLight">Skip the lighting checks, for hearers()</param>
    /// <param name="seeInDark">The eye's see_in_dark. The eye sees as if it were a light of this luminosity.</param>
    public static void CalculateVisibility(Tile?[,] tiles, bool ignoreLight = false, int seeInDark = 0) {
        var width = tiles.GetLength(0);
        var height = tiles.GetLength(1);
        var viewRange = new ViewRange(width, height);

        // Step 2
        // Assume the delta values are done by calling code, and that the eye is in the center
        var (eyeX, eyeY) = viewRange.Center;
        var eye = tiles[eyeX, eyeY];
        var highestMaxDelta = Math.Max(width - eyeX, height - eyeY);
        var highestSumDelta = (width - eyeX) + (height - eyeY);

        // Step 3, Diagonal shadow loop
        // Radiates out from the eye and updates Vis2:
        // 2 2 2 2 2
        // 2 1 1 1 2
        // 2 1   1 2
        // 2 1 1 1 2
        // 2 2 2 2 2
        for (int d = 0; d < highestMaxDelta; d++) {
            var lowerX = eyeX - d - 1;
            var upperX = eyeX + d + 1;

            for (int x = Math.Max(lowerX, 0); x <= Math.Min(upperX, width - 1); x++) {
                var y = eyeY - d - 1;
                var upperY = eyeY + d + 1;
                var skipMiddle = x != lowerX && x != upperX;

                if (y < 0)
                    y = skipMiddle ? upperY : 0;

                while (y <= upperY && y < height) {
                    var tile = tiles[x, y];
                    if (tile != null && CheckNeighborsVis(tiles, true, x, y, d)) {
                        tile.Vis2 = (tile.Opaque) ? -1 : d + 1;
                    }

                    // Jump to the other side if we're not on the left or right
                    if (skipMiddle && y != upperY) {
                        y = upperY;
                    } else {
                        y++;
                    }
                }
            }
        }

        // Step 4, Straight shadow loop
        // Radiates out from the eye in a diamond shape and updates Vis:
        //     2
        //   2 1 2
        // 2 1   1 2
        //   2 1 2
        //     2
        for (int d = 0; d < highestSumDelta; d++) {
            var lowerX = Math.Max(eyeX - d - 1, 0);
            var upperX = Math.Min(eyeX + d + 1, width - 1);

            for (int x = lowerX; x <= upperX; x++) {
                var offsetY = (d + 1) - Math.Abs(eyeX - x);

                UpdateTile(eyeY - offsetY);
                if (offsetY != 0)
                    UpdateTile(eyeY + offsetY);

                continue;

                void UpdateTile(int y) {
                    if (y >= 0 && y < height && tiles[x, y] is { } tile) {
                        if (CheckNeighborsVis(tiles, false, x, y, d)) {
                            if (tile.Opaque) {
                                tile.Vis = -1;
                            } else if (tile.Vis2 != 0) {
                                // Lummox says "set vis=d" but that's a typo
                                tile.Vis = d + 1;
                            }
                        }
                    }
                }
            }
        }

        // Step 5
        if (eye != null)
            eye.Vis = 1;

        // Step 6, Light loop
        if (!ignoreLight)
            SpreadLight(tiles, eye, seeInDark);

        // TODO: Step 7, Infrared sight

        // Step 8
        foreach (var tile in tiles) {
            if (tile == null)
                continue;

            tile.Vis2 = tile.Vis;

            // Luminosity & lit area check: unlit tiles can't be seen
            if (!ignoreLight && tile.Lamp <= 0 && !tile.Lit)
                tile.Vis = 0;
        }

        // Step 9, opaque tiles between visible tiles (walls and corners) are visible, lit or not.
        // Like BYOND, this goes from the north-east corner and makes each one visible right away,
        // so it counts for the tiles to its south and west (checked against dd.exe on vg's maps).
        for (int x = width - 1; x >= 0; x--) {
            for (int y = height - 1; y >= 0; y--) {
                var tile = tiles[x, y];
                if (tile == null)
                    continue;
                if (!tile.Opaque || tile.Vis != 0)
                    continue;

                // Can't have both east and west visible if you're on the east or west border
                if (x != 0 && x != width - 1) {
                    var west = tiles[x - 1, y];
                    var east = tiles[x + 1, y];

                    if (west != null && east != null) {
                        if (west.Vis != 0 && east.Vis != 0) {
                            // Considered a "wall"
                            tile.Vis = -1;

                            continue;
                        }
                    }
                }

                // Can't have both north and south visible if you're on the north or south border
                if (y != 0 && y != height - 1) {
                    var south = tiles[x, y - 1];
                    var north = tiles[x, y + 1];

                    if (south != null && north != null) {
                        if (south.Vis != 0 && north.Vis != 0) {
                            // Considered a "wall"
                            tile.Vis = -1;

                            continue;
                        }
                    }
                }

                if (IsCorner(tiles, x, y, 1, 1) ||
                    IsCorner(tiles, x, y, 1, -1) ||
                    IsCorner(tiles, x, y, -1, -1) ||
                    IsCorner(tiles, x, y, -1, 1)) {
                    tile.Vis = -1;
                }
            }
        }

        // Step 10
        foreach (var tile in tiles) {
            if (tile == null)
                continue;

            if (tile.Vis != 0)
                tile.Visibility |= VisibilityFlags.Normal;
            if (tile.Vis2 != 0)
                tile.Visibility |= VisibilityFlags.LineOfSight;
            if (tile.InfraredLuminosity != 0)
                tile.Visibility |= VisibilityFlags.Infrared;
        }
    }

    /// <summary>
    /// Step 6: spreads every light in the grid (and the eye's see_in_dark) into <see cref="Tile.Lamp"/>.
    /// Matches what BYOND 516 does, checked against dd.exe:
    /// <list type="bullet">
    /// <item>A light of luminosity L lights tiles up to L-1 steps away (8-way steps, so a square), and a tile's
    /// light is the highest that reaches it, never a sum.</item>
    /// <item>Light flows through clear tiles whether or not the eye can see them, so it goes around corners,
    /// but not through opaque tiles.</item>
    /// <item>An opaque tile is lit (as 1) by a neighbour with light 2 or more only if the eye can see that
    /// neighbour, and doesn't pass the light on. Its own luminosity still spreads normally.</item>
    /// </list>
    /// </summary>
    private static void SpreadLight(Tile?[,] tiles, Tile? eye, int seeInDark) {
        var width = tiles.GetLength(0);
        var height = tiles.GetLength(1);

        // Light past this reaches every tile of the grid anyway (see_in_dark is often 8 or 100)
        var maxLight = width + height;
        var highest = 0;

        foreach (var tile in tiles) {
            if (tile == null)
                continue;

            tile.Lamp = Math.Clamp(tile.Luminosity, 0, maxLight);
            highest = Math.Max(highest, tile.Lamp);
        }

        if (eye != null && seeInDark > eye.Lamp) {
            eye.Lamp = Math.Min(seeInDark, maxLight);
            highest = Math.Max(highest, eye.Lamp);
        }

        // Light 1 only lights its own tile, which is the common case (vg lights every lit tile with 1)
        if (highest < 2)
            return;

        // A call running at the same time on another thread finds none and makes its own
        var buckets = Interlocked.Exchange(ref _spareLightBuckets, null) ?? [];
        if (buckets.Length <= highest) {
            var grown = new List<int>[highest + 1];

            for (int i = 0; i < grown.Length; i++)
                grown[i] = i < buckets.Length ? buckets[i] : new();
            buckets = grown;
        }

        for (int x = 0; x < width; x++) {
            for (int y = 0; y < height; y++) {
                var tile = tiles[x, y];

                if (tile is { Lamp: >= 2 })
                    buckets[tile.Lamp].Add(x * height + y);
            }
        }

        // Brightest first, so each tile spreads once with its final light
        for (int level = highest; level >= 2; level--) {
            var bucket = buckets[level];
            var spread = level - 1;

            for (int i = 0; i < bucket.Count; i++) {
                var x = bucket[i] / height;
                var y = bucket[i] % height;
                var tile = tiles[x, y]!;
                if (tile.Lamp != level) // Queued again at a higher level and already spread from there
                    continue;

                var sourceVisible = tile.Vis != 0;
                for (int nx = Math.Max(x - 1, 0); nx <= Math.Min(x + 1, width - 1); nx++) {
                    for (int ny = Math.Max(y - 1, 0); ny <= Math.Min(y + 1, height - 1); ny++) {
                        var neighbor = tiles[nx, ny];
                        if (neighbor == null || neighbor == tile)
                            continue;

                        if (neighbor.Opaque) {
                            if (sourceVisible && neighbor.Lamp < 1)
                                neighbor.Lamp = 1;
                        } else if (neighbor.Lamp < spread) {
                            neighbor.Lamp = spread;
                            if (spread >= 2)
                                buckets[spread].Add(nx * height + ny);
                        }
                    }
                }
            }

            bucket.Clear();
        }

        // Every bucket is empty again
        _spareLightBuckets = buckets;
    }

    /// <summary>
    /// Checks if any of a tile's neighbors have Vis == d or Vis2 == d
    /// </summary>
    private static bool CheckNeighborsVis(Tile?[,] tiles, bool checkingVis2, int x, int y, int d) {
        var width = tiles.GetLength(0);
        var height = tiles.GetLength(1);

        for (int neighborX = Math.Max(x - 1, 0); neighborX < Math.Min(x + 2, width); neighborX++) {
            for (int neighborY = Math.Max(y - 1, 0); neighborY < Math.Min(y + 2, height); neighborY++) {
                if (neighborX == x && neighborY == y) // Not a neighbor
                    continue;

                var tile = tiles[neighborX, neighborY];
                if (tile == null)
                    continue;

                if (checkingVis2 && tile.Vis2 == d)
                    return true;
                if (!checkingVis2 && tile.Vis == d)
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Checks whether this tile fits the definition of a "corner"
    /// </summary>
    private static bool IsCorner(Tile?[,] tiles, int x, int y, int deltaX, int deltaY) {
        int diagonalX = x + deltaX;
        int diagonalY = y + deltaY;
        if (diagonalX < 0 || diagonalY < 0 || diagonalX >= tiles.GetLength(0) || diagonalY >= tiles.GetLength(1))
            return false; // Out of bounds

        var diagonal = tiles[diagonalX, diagonalY];
        var cardinal1 = tiles[x, diagonalY];
        var cardinal2 = tiles[diagonalX, y];
        if (diagonal == null)
            return false;

        return diagonal.Vis != 0 && cardinal1!.Vis != 0 && cardinal2!.Vis != 0 &&
               cardinal1.Opaque && cardinal2.Opaque && !diagonal.Opaque;
    }
}
