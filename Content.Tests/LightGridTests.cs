using System;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenDreamShared.Rendering;
using Robust.Shared.Maths;

namespace Content.Tests;

/// <summary>
/// How far light gets and where it bounces to, for the lights made with opendream_light()
/// </summary>
[TestFixture]
public sealed class LightGridTests {
    private const float Range = 12;

    [Test]
    public void LightReachesAllOfOpenGround() {
        var grid = Map(
            ".....",
            ".....",
            ".....");
        var depths = Cast(grid, new(2.5f, 1.5f));

        Assert.That(depths, Is.All.EqualTo(Range));
    }

    [TestCase(1, 0)]
    [TestCase(-1, 0)] // Across the direction where angles wrap around
    [TestCase(0, 1)]
    [TestCase(0, -1)]
    public void WallStopsLight(int x, int y) {
        var grid = new LightGrid();
        var middle = new Vector2(4.5f, 4.5f);
        var towards = new Vector2(x, y);
        grid.Begin(9, 9);
        grid.SetOpaque(new(4 + x * 2, 4 + y * 2));

        var depths = Cast(grid, middle);
        Assert.Multiple(() => {
            Assert.That(LightGrid.Reaches(depths, towards * 1.4f), Is.True, "In front of the wall");
            Assert.That(LightGrid.Reaches(depths, towards * 3), Is.False, "Behind it");
            Assert.That(LightGrid.Reaches(depths, towards * -3), Is.True, "The other way");
            Assert.That(depths.Min(), Is.EqualTo(1.5f).Within(0.01f));
        });
    }

    [Test]
    public void LightGetsOutOfTheWallItIsIn() {
        var grid = Map(
            ".....",
            "WWWWW",
            ".....");
        var depths = Cast(grid, new(2.5f, 1.5f));

        Assert.Multiple(() => {
            Assert.That(LightGrid.Reaches(depths, new(0, 1)), Is.True);
            Assert.That(LightGrid.Reaches(depths, new(0, -1)), Is.True);
            Assert.That(LightGrid.Reaches(depths, new(1, 0)), Is.False);
        });
    }

    [Test]
    public void WallsThatTouchAtACornerLeaveNoGap() {
        var grid = Map(
            "...W",
            "..W.",
            ".W..",
            "W...");

        // From the bottom-right half to the other
        for (var x = 1.1f; x < 4; x += 0.13f) {
            var light = new Vector2(x, 0.4f);
            var depths = Cast(grid, light);
            Assert.That(LightGrid.Reaches(depths, new Vector2(0.5f, 3.5f) - light), Is.False, $"{x}");
        }
    }

    [Test]
    public void ShadowsMatchLinesThroughTheWalls() {
        var random = new Random(7);

        for (var map = 0; map < 50; map++) {
            var grid = new LightGrid();
            grid.Begin(17, 17);
            for (var i = 0; i < 40; i++)
                grid.SetOpaque(new(random.Next(17), random.Next(17)));

            var light = new Vector2(8 + random.NextSingle(), 8 + random.NextSingle());
            var depths = Cast(grid, light);
            for (var i = 0; i < LightGrid.Directions; i += 17) {
                var angle = ((i + 0.5f) / LightGrid.Directions - 0.5f) * MathF.Tau;
                var ray = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                var hit = Range;
                for (var along = 0f; along < Range; along += 0.002f) {
                    var tile = LightGrid.TileOf(light + ray * along);
                    if (tile == LightGrid.TileOf(light) || !grid.IsOpaque(tile))
                        continue;

                    hit = along;
                    break;
                }

                // Stepping along the ray can skip right past the very corner of a wall, but there has to be one
                Assert.That(depths[i], Is.LessThanOrEqualTo(hit + 0.001f), $"Map {map}, direction {i}");
                if (depths[i] < hit - 0.003f)
                    Assert.That(IsByWall(light + ray * depths[i]), Is.True, $"Map {map}, direction {i}");

                bool IsByWall(Vector2 point) {
                    const float near = 0.003f;

                    return grid.IsOpaque(LightGrid.TileOf(point + new Vector2(near, near))) ||
                           grid.IsOpaque(LightGrid.TileOf(point + new Vector2(near, -near))) ||
                           grid.IsOpaque(LightGrid.TileOf(point + new Vector2(-near, near))) ||
                           grid.IsOpaque(LightGrid.TileOf(point + new Vector2(-near, -near)));
                }
            }
        }
    }

    [Test]
    public void OnlyWallsNearTheLightChangeItsHash() {
        var light = new Vector2(10.5f, 10.5f);
        var before = Hash(null);

        Assert.Multiple(() => {
            Assert.That(Hash(new(10, 14)), Is.Not.EqualTo(before));
            Assert.That(Hash(new(6, 6)), Is.Not.EqualTo(before));
            Assert.That(Hash(new(10, 18)), Is.EqualTo(before));
        });

        int Hash(Vector2i? wall) {
            var grid = new LightGrid();
            grid.Begin(21, 21);
            if (wall != null)
                grid.SetOpaque(wall.Value);

            return grid.HashAround(light, 4);
        }
    }

    [Test]
    public void ChangedWallsAreNoticed() {
        var grid = new LightGrid();
        Assert.Multiple(() => {
            Assert.That(Find(new(1, 1)), Is.True);
            Assert.That(Find(new(1, 1)), Is.False);
            Assert.That(Find(new(2, 1)), Is.True);
        });

        bool Find(Vector2i wall) {
            grid.Begin(4, 4);
            grid.SetOpaque(wall);
            return grid.End();
        }
    }

    [Test]
    public void BouncedLightStaysOnItsSideOfWalls() {
        var grid = Map(
            "...W...",
            "...W...",
            "...W...",
            "...W...");
        var bounced = Bounce(grid, new(0, 1), Vector3.One);

        Assert.Multiple(() => {
            Assert.That(bounced(new(2, 1)).X, Is.GreaterThan(0));
            Assert.That(bounced(new(0, 1)).X, Is.GreaterThan(bounced(new(2, 1)).X), "Less of it further away");
            Assert.That(bounced(new(3, 1)), Is.EqualTo(Vector3.Zero));
            Assert.That(bounced(new(4, 1)), Is.EqualTo(Vector3.Zero));
        });
    }

    [Test]
    public void BouncedLightDoesNotGoBetweenTouchingCorners() {
        var grid = Map(
            ".W",
            "W.");

        Assert.That(Bounce(grid, new(1, 0), Vector3.One)(new(0, 1)), Is.EqualTo(Vector3.Zero));
    }

    [Test]
    public void BouncedLightTakesTheColorOfTheFloor() {
        var grid = Map(".....");
        var bounced = Bounce(grid, new(2, 0), new(1, 0.5f, 0.25f))(new(4, 0));

        Assert.That(bounced.Y / bounced.X, Is.EqualTo(0.5f).Within(0.001f));
        Assert.That(bounced.Z / bounced.X, Is.EqualTo(0.25f).Within(0.001f));
    }

    [Test]
    public void EvenLightBouncesEvenly() {
        var grid = new LightGrid();
        grid.Begin(6, 6);
        var direct = new Vector3[36];
        var tint = new Vector3[36];
        var bounced = new Vector3[36];
        Array.Fill(direct, Vector3.One);
        Array.Fill(tint, Vector3.One);

        grid.Bounce(direct, tint, 0.5f, new(0, 0, 6, 6), bounced);
        foreach (var light in bounced) {
            Assert.That(light.X, Is.EqualTo(bounced[0].X).Within(0.0001f));
            Assert.That(light.X, Is.EqualTo(0.5f).Within(0.0001f));
        }
    }

    [Test]
    public void BouncedLightSpillsThroughDoorways() {
        // A lit room above, and one that only gets what comes through the doorway
        var grid = Map(
            ".......",
            ".......",
            ".......",
            "WWW.WWW",
            ".......",
            ".......",
            ".......");
        var bounced = BounceWhere(grid, tile => tile.Y >= 4);

        Assert.Multiple(() => {
            Assert.That(bounced(new(3, 5)).X, Is.GreaterThan(0.35f), "The lit room stays lit");
            Assert.That(bounced(new(3, 2)).X, Is.InRange(0.05f, 0.25f), "Past the doorway");
            Assert.That(bounced(new(0, 0)).X, Is.GreaterThan(0.03f).And.LessThan(bounced(new(3, 2)).X), "The far corner");
        });
    }

    [Test]
    public void DarknessDoesNotBounce() {
        // A light with negative power can leave less than no light on a tile
        var grid = Map("...");
        var bounced = new Vector3[3];

        grid.Bounce([new(-1), new(-1, 0, 1), new(-1)], [Vector3.One, Vector3.One, Vector3.One], 0.5f, new(0, 0, 3, 1), bounced);
        foreach (var light in bounced) {
            Assert.That(light.X, Is.Zero);
            Assert.That(light.Y, Is.Zero);
            Assert.That(light.Z, Is.GreaterThan(0));
        }
    }

    [Test]
    public void BouncedLightSpreadsTheSameEveryWay() {
        // It's worked out one tile after the other, which mustn't show
        var grid = Map(
            "...........",
            "...........",
            "..W.....W..",
            "...........",
            "...........",
            "...........",
            "...........",
            "...........",
            "..W.....W..",
            "...........",
            "...........");
        var bounced = Bounce(grid, new(5, 5), Vector3.One);

        for (var y = 0; y < 11; y++) {
            for (var x = 0; x < 11; x++) {
                var light = bounced(new(x, y)).X;

                Assert.That(bounced(new(10 - x, y)).X, Is.EqualTo(light).Within(0.002f));
                Assert.That(bounced(new(x, 10 - y)).X, Is.EqualTo(light).Within(0.002f));
                Assert.That(bounced(new(y, x)).X, Is.EqualTo(light).Within(0.002f));
            }
        }
    }

    [Test]
    public void ShownLightIsAsInByond() {
        Assert.Multiple(() => {
            Assert.That(LightGrid.ShownOnCorner(new(0.5f, 0.25f, 0), Vector3.Zero), Is.EqualTo(new Vector3(0.5f, 0.25f, 0)));
            Assert.That(LightGrid.ShownOnCorner(new(2, 1, 0.5f), Vector3.Zero), Is.EqualTo(new Vector3(1, 0.5f, 0.25f)), "Keeps the color");
            Assert.That(LightGrid.ShownOnCorner(new(0.51f, 0, 0.004f), Vector3.Zero), Is.EqualTo(new Vector3(33 / 64f, 0, 0)), "Rounded");
            Assert.That(LightGrid.ShownOnCorner(new(0.5f, -1, 0), Vector3.Zero), Is.EqualTo(new Vector3(0.5f, -1, 0)), "One color taken away");
            Assert.That(LightGrid.ShownOnCorner(new(0, -1, -0.5f), Vector3.Zero), Is.EqualTo(Vector3.Zero), "All colors taken away");
            Assert.That(LightGrid.ShownOnCorner(Vector3.Zero, new(0.51f)), Is.EqualTo(new Vector3(0.51f)), "Not under the sky");
        });
    }

    [Test]
    public void LightIsSmoothedBetweenCorners() {
        var middle = new Vector2(0.5f, 0.5f);
        var near = LightGrid.SmoothFalloff(middle, 4, new(2, 0));
        var far = LightGrid.SmoothFalloff(middle, 4, new(3, 0));

        Assert.Multiple(() => {
            Assert.That(near, Is.EqualTo(LightGrid.Falloff(2.5f, 4)).Within(0.0001f), "On a corner");
            Assert.That(LightGrid.SmoothFalloff(middle, 4, new(2.5f, 0)), Is.EqualTo((near + far) / 2).Within(0.0001f));
            Assert.That(LightGrid.SmoothFalloff(middle, 4, new(5.5f, 0)), Is.Zero, "Too far away");
        });
    }

    /// <param name="rows">From the top. W is a wall.</param>
    private static LightGrid Map(params string[] rows) {
        var grid = new LightGrid();
        grid.Begin(rows[0].Length, rows.Length);
        for (var y = 0; y < rows.Length; y++) {
            for (var x = 0; x < rows[y].Length; x++) {
                if (rows[rows.Length - 1 - y][x] == 'W')
                    grid.SetOpaque(new(x, y));
            }
        }

        return grid;
    }

    private static float[] Cast(LightGrid grid, Vector2 light) {
        var depths = new float[LightGrid.Directions];

        grid.CastShadows(light, Range, depths);
        return depths;
    }

    /// <returns>The light bounced onto a tile from one lit tile</returns>
    private static Func<Vector2i, Vector3> Bounce(LightGrid grid, Vector2i lit, Vector3 tint) {
        return BounceWhere(grid, tile => tile == lit, tint);
    }

    /// <returns>The light bounced onto a tile from all the lit ones</returns>
    private static Func<Vector2i, Vector3> BounceWhere(LightGrid grid, Func<Vector2i, bool> lit, Vector3? tint = null) {
        var direct = new Vector3[grid.Width * grid.Height];
        var tints = new Vector3[direct.Length];
        var bounced = new Vector3[direct.Length];
        for (var i = 0; i < direct.Length; i++) {
            if (lit(new(i % grid.Width, i / grid.Width)))
                direct[i] = Vector3.One;
        }

        Array.Fill(tints, tint ?? Vector3.One);

        grid.Bounce(direct, tints, 0.5f, new(0, 0, grid.Width, grid.Height), bounced);
        return tile => bounced[tile.Y * grid.Width + tile.X];
    }
}
