using System;
using NUnit.Framework;
using OpenDreamRuntime.Procs.Native;
using OpenDreamShared.Dream;

namespace Content.Tests;

/// <summary>
/// <see cref="ViewersVisibility"/>, which viewers() and hearers() use, against building and solving each mob's
/// whole view with <see cref="ViewAlgorithm.CalculateVisibility"/> (what they did before), on random maps.
/// </summary>
[TestFixture]
public sealed class ViewersVisibilityTests {
    private const int Seed = 20261208;
    private const int Scenes = 20000;

    private const ViewAlgorithm.VisibilityFlags Seen = ViewAlgorithm.VisibilityFlags.Normal | ViewAlgorithm.VisibilityFlags.LineOfSight;

    /// <summary>
    /// A map with tiles at (1, 1) to (Width, Height), like a z-level
    /// </summary>
    private sealed class RandomMap(int width, int height) : ViewersVisibility.ITileSource {
        public readonly int Width = width, Height = height;
        public readonly bool[,] Opaque = new bool[width + 1, height + 1];
        public readonly int[,] Luminosity = new int[width + 1, height + 1];
        public readonly bool[,] Lit = new bool[width + 1, height + 1];

        /// <summary>
        /// How many times each tile was read since the last reset
        /// </summary>
        public readonly int[,] Reads = new int[width + 1, height + 1];

        public bool Exists(int x, int y) => x >= 1 && y >= 1 && x <= Width && y <= Height;

        public bool TryGetTile(int x, int y, out bool opaque, out int luminosity, out bool lit) {
            if (!Exists(x, y)) {
                opaque = false;
                luminosity = 0;
                lit = false;
                return false;
            }

            Reads[x, y]++;
            opaque = Opaque[x, y];
            luminosity = Luminosity[x, y];
            lit = Lit[x, y];
            return true;
        }
    }

    private readonly record struct Eye(int X, int Y, int SeeInDark);

    [Test]
    public void MatchesSolvingEachView() {
        var random = new Random(Seed);
        var visibility = new ViewersVisibility();
        var checks = 0;
        int opaqueTargets = 0, darkVisible = 0, lineOfSightOnly = 0, hidden = 0, visible = 0, heardNotSeen = 0;

        for (int scene = 0; scene < Scenes; scene++) {
            var map = MakeMap(random);
            var range = PickRange(random);
            var targetX = random.Next(1, map.Width + 1);
            var targetY = random.Next(1, map.Height + 1);
            if (random.Next(4) == 0)
                map.Opaque[targetX, targetY] = true;

            var eyes = PickEyes(random, map, targetX, targetY, range);
            Array.Clear(map.Reads);
            visibility.Begin(map, targetX, targetY, range, PickMaxLuminosity(random, map));

            foreach (var eye in eyes) {
                // Both modes for each eye, in a random order, so cached answers get asked for in other ways
                var hearersFirst = random.Next(2) == 0;

                for (int pass = 0; pass < 2; pass++) {
                    var ignoreLight = (pass == 0) == hearersFirst;
                    var lineOfSightSuffices = random.Next(2) == 0;
                    var expected = Reference(map, targetX, targetY, range, eye, ignoreLight);
                    var expectedDecision = (expected & ViewAlgorithm.VisibilityFlags.Normal) != 0 ||
                                           (!ignoreLight && lineOfSightSuffices && (expected & ViewAlgorithm.VisibilityFlags.LineOfSight) != 0);
                    var context = $"scene {scene}: map {map.Width}x{map.Height}, range {range}, target ({targetX},{targetY}), " +
                                  $"eye ({eye.X},{eye.Y}) see_in_dark {eye.SeeInDark}, ignoreLight {ignoreLight}\n{Describe(map, targetX, targetY, eye, range)}";

                    // Ask for the decision first half the time, as viewers() only asks for that
                    if (random.Next(2) == 0) {
                        Assert.That(visibility.CanSeeOrHear(eye.X, eye.Y, eye.SeeInDark, ignoreLight, lineOfSightSuffices), Is.EqualTo(expectedDecision), context);
                        Assert.That(visibility.GetTargetVisibility(eye.X, eye.Y, eye.SeeInDark, ignoreLight), Is.EqualTo(expected), context);
                    } else {
                        Assert.That(visibility.GetTargetVisibility(eye.X, eye.Y, eye.SeeInDark, ignoreLight), Is.EqualTo(expected), context);
                        Assert.That(visibility.CanSeeOrHear(eye.X, eye.Y, eye.SeeInDark, ignoreLight, lineOfSightSuffices), Is.EqualTo(expectedDecision), context);
                    }

                    checks++;
                    if (map.Exists(targetX, targetY) && map.Opaque[targetX, targetY])
                        opaqueTargets++;

                    if (expected == Seen) {
                        visible++;
                        if (!ignoreLight && !map.Lit[targetX, targetY] && map.Luminosity[targetX, targetY] <= 0)
                            darkVisible++;
                    } else if (expected == ViewAlgorithm.VisibilityFlags.LineOfSight) {
                        lineOfSightOnly++;
                    } else {
                        hidden++;
                    }
                }

                if (Reference(map, targetX, targetY, range, eye, true) == Seen && Reference(map, targetX, targetY, range, eye, false) != Seen)
                    heardNotSeen++;
            }

            visibility.End();

            // Every tile is read once at most per call
            foreach (var reads in map.Reads)
                Assert.That(reads, Is.LessThanOrEqualTo(1), $"scene {scene}: a tile was read more than once");
        }

        TestContext.Out.WriteLine($"{checks} checks over {Scenes} scenes (seed {Seed}): {visible} visible ({darkVisible} of them on a dark tile), " +
                                  $"{lineOfSightOnly} in line of sight only, {hidden} hidden, {opaqueTargets} with an opaque target, {heardNotSeen} heard but not seen");

        // Make sure the maps cover every kind of answer
        Assert.That(visible, Is.GreaterThan(Scenes));
        Assert.That(darkVisible, Is.GreaterThan(Scenes / 10));
        Assert.That(lineOfSightOnly, Is.GreaterThan(Scenes / 10));
        Assert.That(hidden, Is.GreaterThan(Scenes));
        Assert.That(opaqueTargets, Is.GreaterThan(Scenes / 2));
        Assert.That(heardNotSeen, Is.GreaterThan(Scenes / 10));
    }

    /// <summary>
    /// What viewers() and hearers() did before: build the eye's whole view grid and solve it
    /// </summary>
    private static ViewAlgorithm.VisibilityFlags Reference(RandomMap map, int targetX, int targetY, ViewRange range, Eye eye, bool ignoreLight) {
        var x = targetX - eye.X + range.Width / 2;
        var y = targetY - eye.Y + range.Height / 2;
        if (x < 0 || y < 0 || x >= range.Width || y >= range.Height)
            return 0;

        var tiles = new ViewAlgorithm.Tile?[range.Width, range.Height];
        for (int viewX = 0; viewX < range.Width; viewX++) {
            for (int viewY = 0; viewY < range.Height; viewY++) {
                var deltaX = -(range.Width / 2) + viewX;
                var deltaY = -(range.Height / 2) + viewY;
                var tileX = eye.X + deltaX;
                var tileY = eye.Y + deltaY;
                if (!map.Exists(tileX, tileY))
                    continue;

                tiles[viewX, viewY] = new ViewAlgorithm.Tile {
                    Opaque = map.Opaque[tileX, tileY],
                    Luminosity = map.Luminosity[tileX, tileY],
                    Lit = map.Lit[tileX, tileY],
                    DeltaX = deltaX,
                    DeltaY = deltaY
                };
            }
        }

        ViewAlgorithm.CalculateVisibility(tiles, ignoreLight, eye.SeeInDark);
        return (tiles[x, y]?.Visibility ?? 0) & Seen;
    }

    private static RandomMap MakeMap(Random random) {
        // Mostly bigger than a view, sometimes smaller so views hang off the edges
        var map = random.Next(5) == 0
            ? new RandomMap(random.Next(1, 8), random.Next(1, 8))
            : new RandomMap(random.Next(8, 41), random.Next(8, 41));

        // Scattered opaque tiles
        double[] densities = [0, 0.03, 0.1, 0.2, 0.35, 0.55, 0.8];
        var density = densities[random.Next(densities.Length)];
        for (int x = 1; x <= map.Width; x++) {
            for (int y = 1; y <= map.Height; y++)
                map.Opaque[x, y] = random.NextDouble() < density;
        }

        // Walls with gaps, as in rooms and corridors
        var walls = random.Next(0, 7);
        for (int i = 0; i < walls; i++) {
            var horizontal = random.Next(2) == 0;
            var at = random.Next(1, (horizontal ? map.Height : map.Width) + 1);
            var from = random.Next(1, (horizontal ? map.Width : map.Height) + 1);
            var length = random.Next(1, 20);

            for (int j = from; j < from + length; j++) {
                var (x, y) = horizontal ? (j, at) : (at, j);
                if (!map.Exists(x, y))
                    break;

                map.Opaque[x, y] = random.Next(6) != 0; // Some gaps (doors)
            }
        }

        // Lights: most tiles 0 or 1 like vg's lighting overlays, some brighter, a few odd values
        var lightStyle = random.Next(5);
        for (int x = 1; x <= map.Width; x++) {
            for (int y = 1; y <= map.Height; y++) {
                map.Luminosity[x, y] = lightStyle switch {
                    0 => 0, // All dark
                    1 => x < map.Width / 2 ? 1 : 0, // A lit half
                    2 => random.Next(3) == 0 ? 1 : 0,
                    _ => RandomLuminosity(random)
                };
            }
        }

        var bright = random.Next(0, 4);
        for (int i = 0; i < bright; i++)
            map.Luminosity[random.Next(1, map.Width + 1), random.Next(1, map.Height + 1)] = random.Next(2, 10);

        // Lit areas: none, some rectangles, or everything
        switch (random.Next(6)) {
            case 0:
                for (int x = 1; x <= map.Width; x++) {
                    for (int y = 1; y <= map.Height; y++)
                        map.Lit[x, y] = true;
                }

                break;
            case 1:
            case 2:
                for (int i = random.Next(1, 4); i > 0; i--) {
                    var left = random.Next(1, map.Width + 1);
                    var bottom = random.Next(1, map.Height + 1);
                    var right = Math.Min(map.Width, left + random.Next(0, 10));
                    var top = Math.Min(map.Height, bottom + random.Next(0, 10));

                    for (int x = left; x <= right; x++) {
                        for (int y = bottom; y <= top; y++)
                            map.Lit[x, y] = true;
                    }
                }

                break;
        }

        return map;
    }

    private static int RandomLuminosity(Random random) {
        var roll = random.Next(100);
        return roll switch {
            < 55 => 0,
            < 80 => 1,
            < 90 => random.Next(2, 4),
            < 96 => random.Next(4, 10),
            < 97 => 100,
            < 98 => int.MaxValue,
            < 99 => -1,
            _ => int.MinValue
        };
    }

    private static ViewRange PickRange(Random random) {
        var roll = random.Next(100);
        if (roll < 55) // view(N)-style squares
            return new ViewRange(random.Next(0, 9));
        if (roll < 85) // "WxH", even sizes too
            return new ViewRange(random.Next(1, 18), random.Next(1, 18));
        if (roll < 97)
            return new ViewRange(15, 15);

        return new ViewRange(random.Next(-2, 1), random.Next(-2, 3)); // Nothing in view
    }

    private static Eye[] PickEyes(Random random, RandomMap map, int targetX, int targetY, ViewRange range) {
        var eyes = new Eye[random.Next(1, 17)];

        for (int i = 0; i < eyes.Length; i++) {
            int x, y;
            var roll = random.Next(20);
            if (i > 0 && roll < 4) { // Another mob on the same tile
                (x, y) = (eyes[i - 1].X, eyes[i - 1].Y);
            } else if (roll < 6) { // On the target
                (x, y) = (targetX, targetY);
            } else if (roll < 7) { // Anywhere, maybe too far away
                (x, y) = (random.Next(1, map.Width + 1), random.Next(1, map.Height + 1));
            } else { // Where viewers() looks for mobs
                var halfWidth = Math.Max(range.Width / 2, 0);
                var halfHeight = Math.Max(range.Height / 2, 0);

                x = Math.Clamp(targetX + random.Next(-halfWidth, halfWidth + 1), 1, map.Width);
                y = Math.Clamp(targetY + random.Next(-halfHeight, halfHeight + 1), 1, map.Height);
            }

            eyes[i] = new Eye(x, y, PickSeeInDark(random));
        }

        return eyes;
    }

    /// <summary>
    /// A bound on the map's luminosity, as the server's appearances give: exact, looser, or none
    /// </summary>
    private static int PickMaxLuminosity(Random random, RandomMap map) {
        var max = int.MinValue;
        foreach (var luminosity in map.Luminosity)
            max = Math.Max(max, luminosity);

        return random.Next(4) switch {
            0 => int.MaxValue,
            1 => max < 1000 ? max + random.Next(0, 4) : max,
            _ => max
        };
    }

    private static int PickSeeInDark(Random random) {
        int[] common = [0, 0, 1, 2, 2, 2, 3, 4, 5, 8, 8, 100, -1, int.MaxValue, int.MinValue];
        return random.Next(3) == 0 ? random.Next(0, 20) : common[random.Next(common.Length)];
    }

    /// <summary>
    /// The eye's view, north at the top: W opaque, . dark, digits luminosity, @ eye, T target (&amp; both);
    /// in a lit area , for . and lowercase for the rest
    /// </summary>
    private static string Describe(RandomMap map, int targetX, int targetY, Eye eye, ViewRange range) {
        if (range.Width <= 0 || range.Height <= 0)
            return "";

        var rows = new System.Text.StringBuilder();
        for (int viewY = range.Height - 1; viewY >= 0; viewY--) {
            for (int viewX = 0; viewX < range.Width; viewX++) {
                var x = eye.X - range.Width / 2 + viewX;
                var y = eye.Y - range.Height / 2 + viewY;
                char c;

                if (!map.Exists(x, y)) {
                    c = ' ';
                } else {
                    var luminosity = map.Luminosity[x, y];
                    c = map.Opaque[x, y] ? 'W' : luminosity switch {
                        <= 0 => '.',
                        < 10 => (char)('0' + luminosity),
                        _ => '*'
                    };

                    if (x == eye.X && y == eye.Y)
                        c = '@';
                    if (x == targetX && y == targetY)
                        c = x == eye.X && y == eye.Y ? '&' : 'T';
                    if (map.Lit[x, y])
                        c = c == '.' ? ',' : char.ToLowerInvariant(c);
                }

                rows.Append(c);
            }

            rows.Append('\n');
        }

        return rows.ToString();
    }
}
