using System;
using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamShared.Dream;
using Robust.Shared.Maths;

namespace Content.Tests;

/// <summary>
/// What <see cref="SightLines"/> hides behind walls, for opendream.pixel_shadows in the 3D view
/// </summary>
[TestFixture]
public sealed class SightLinesTests {
    private static readonly Vector2 Middle = new(0.5f, 0.5f);

    [Test]
    public void OpenGroundIsAllSeen() {
        var sight = Look(Middle,
            ".....",
            ".....",
            "..@..",
            ".....",
            ".....");

        Assert.That(sight.Shades, Is.Empty);
        for (var x = -2; x <= 2; x++) {
            for (var y = -2; y <= 2; y++)
                Assert.That(sight[new(x, y)], Is.EqualTo(SightLines.Sight.Whole), $"{x},{y}");
        }
    }

    [TestCase(1, 0)]
    [TestCase(-1, 0)] // Across the direction where angles wrap around
    [TestCase(0, 1)]
    [TestCase(0, -1)]
    public void WallHidesWhatIsBehindIt(int x, int y) {
        var tiles = Open(9);
        tiles[4 + x, 4 + y]!.Opaque = true;

        var sight = new SightLines();
        sight.Update(tiles, new(4, 4), Middle);

        var wall = new Vector2i(x, y);
        Assert.That(sight[wall], Is.EqualTo(SightLines.Sight.Whole), "The wall itself");
        Assert.That(sight[wall * 2], Is.EqualTo(SightLines.Sight.Hidden), "Right behind it");
        Assert.That(sight[-wall], Is.EqualTo(SightLines.Sight.Whole), "Behind the eye");
        Assert.That(sight.Sees(wall * 2 + Middle), Is.False);
        Assert.That(sight.Sees(-wall * 2 + Middle), Is.True);
    }

    [Test]
    public void WallsThatMeetLeaveNoGap() {
        var sight = Look(new(0.3f, 0.6f),
            ".......",
            "WWWWWWW",
            ".......",
            "...@...",
            ".......",
            ".......",
            ".......");

        for (var x = -3; x <= 3; x++)
            Assert.That(sight[new(x, 3)], Is.EqualTo(SightLines.Sight.Hidden), $"{x}");
    }

    [Test]
    public void OffTheMapIsHidden() {
        var tiles = Open(5);
        tiles[4, 2] = null;

        var sight = new SightLines();
        sight.Update(tiles, new(2, 2), Middle);

        Assert.That(sight[new(2, 0)], Is.EqualTo(SightLines.Sight.Hidden));
        Assert.That(sight[new(9, 0)], Is.EqualTo(SightLines.Sight.Hidden));
        Assert.That(sight.Sees(new(2.5f, 0.5f)), Is.False);
        Assert.That(sight.Sees(new(9.5f, 0.5f)), Is.False);
    }

    /// <summary>
    /// A line of sight to a point and the shades covering the ground are worked out in different ways, and have to agree
    /// </summary>
    [Test]
    public void ShadesCoverJustWhatIsOutOfSight() {
        var random = new Random(13);
        var sight = new SightLines();
        int seen = 0, hidden = 0;

        for (var map = 0; map < 200; map++) {
            const int reach = 8;
            var tiles = Open(reach * 2 + 1);
            foreach (var tile in tiles)
                tile!.Opaque = random.NextDouble() < 0.15;

            // Mid-glide and right at the edge of a tile too
            var eye = map % 4 == 0 ? new Vector2(map % 8 == 0 ? 0 : 1, random.NextSingle()) : new Vector2(random.NextSingle(), random.NextSingle());
            sight.Update(tiles, new(reach, reach), eye);

            var hiddenBy = new Dictionary<Vector2i, List<SightLines.ShadePoint[]>>();
            foreach (var shade in sight.Shades) {
                if (shade.IsSoft)
                    continue;

                if (!hiddenBy.TryGetValue(shade.Tile, out var outlines))
                    hiddenBy.Add(shade.Tile, outlines = new());
                outlines.Add([.. sight.Outline(shade)]);
            }

            for (var i = 0; i < 400; i++) {
                var offset = new Vector2i(random.Next(-reach, reach + 1), random.Next(-reach, reach + 1));
                if (tiles[reach + offset.X, reach + offset.Y]!.Opaque || offset == Vector2i.Zero)
                    continue;

                var point = offset + new Vector2(random.NextSingle(), random.NextSingle());

                // Rounding decides what's right on the edge of a shadow
                var side = Vector2.Normalize(new Vector2(eye.Y - point.Y, point.X - eye.X)) * 0.003f;
                var sees = sight.Sees(point);
                if (sight.Sees(point + side) != sees || sight.Sees(point - side) != sees)
                    continue;

                var covered = sight[offset] == SightLines.Sight.Hidden;
                if (hiddenBy.TryGetValue(offset, out var shades)) {
                    foreach (var outline in shades)
                        covered |= IsInside(outline, point);
                }

                Assert.That(covered, Is.EqualTo(!sees), $"map {map}, eye {eye}, point {point}, tile {sight[offset]}");
                if (sees)
                    seen++;
                else
                    hidden++;
            }
        }

        Assert.That(seen, Is.GreaterThan(1000));
        Assert.That(hidden, Is.GreaterThan(1000));
    }

    [Test]
    public void SoftEdgeFadesOutAwayFromTheShadow() {
        var sight = Look(Middle,
            ".........",
            ".........",
            ".........",
            ".........",
            "....@.W..",
            ".........",
            ".........",
            ".........",
            ".........");

        var soft = 0;
        foreach (var shade in sight.Shades) {
            foreach (var point in sight.Outline(shade)) {
                Assert.That(point.Alpha, Is.InRange(0f, 1f));
                if (!shade.IsSoft)
                    Assert.That(point.Alpha, Is.EqualTo(1f));
            }

            if (!shade.IsSoft)
                continue;

            soft++;
            Assert.That(shade.FromAlpha + shade.ToAlpha, Is.EqualTo(1f), "Hidden on one side and seen on the other");
        }

        Assert.That(soft, Is.GreaterThan(0));
    }

    private static bool IsInside(SightLines.ShadePoint[] outline, Vector2 point) {
        for (var i = 0; i < outline.Length; i++) { // Counterclockwise
            Vector2 a = outline[i].Position, b = outline[(i + 1) % outline.Length].Position;
            if ((b.X - a.X) * (point.Y - a.Y) - (b.Y - a.Y) * (point.X - a.X) < 0)
                return false;
        }

        return outline.Length > 0;
    }

    /// <param name="eye">Where the eye is on its tile</param>
    /// <param name="rows">North at the top: . floor, W wall, @ the eye's tile</param>
    private static SightLines Look(Vector2 eye, params string[] rows) {
        var tiles = new ViewAlgorithm.Tile?[rows[0].Length, rows.Length];
        var eyeIndex = Vector2i.Zero;
        for (var row = 0; row < rows.Length; row++) {
            for (var x = 0; x < rows[row].Length; x++) {
                var y = rows.Length - 1 - row;

                tiles[x, y] = new ViewAlgorithm.Tile { Opaque = rows[row][x] == 'W' };
                if (rows[row][x] == '@')
                    eyeIndex = new(x, y);
            }
        }

        var sight = new SightLines();
        sight.Update(tiles, eyeIndex, eye);
        return sight;
    }

    private static ViewAlgorithm.Tile?[,] Open(int size) {
        var tiles = new ViewAlgorithm.Tile?[size, size];
        for (var x = 0; x < size; x++) {
            for (var y = 0; y < size; y++)
                tiles[x, y] = new ViewAlgorithm.Tile();
        }

        return tiles;
    }
}
