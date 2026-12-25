using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenDreamRuntime.Rendering;
using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;
using Robust.Shared.Maths;

namespace Content.Tests;

/// <summary>
/// How bright the server works out tiles are for DM code (opendream_lumcount()), which has to be what clients draw
/// </summary>
[TestFixture]
public sealed class LightFieldTests {
    private const float Bounce = 0.6f;
    private static readonly Vector2i MapSize = new(96, 96);

    /// <param name="Middle">The middle of the light</param>
    /// <param name="Offset">Where it shines from, from there</param>
    private sealed record Light(Vector2 Middle, float Range, Vector3 Color, Vector2 Offset = default) {
        public Vector2 Position => Middle + Offset;
    }

    /// <summary>
    /// The light on every tile of a view, worked out the way DreamViewOverlay.Lights.cs does it on clients: walls, lights and
    /// the sky around the view, bounced light around it, then the light on each tile with the bounced light and the sky's
    /// smoothed as it's drawn
    /// </summary>
    /// <param name="viewOrigin">The view's bottom-left tile</param>
    /// <param name="sky">The sky's light on each tile, if it's outdoors</param>
    private static Vector3[,] ClientLight(Func<Vector2i, bool> opaque, Func<Vector2i, Vector3> tint, List<Light> lights,
        Vector2i viewOrigin, Vector2i viewSize, Func<Vector2i, Vector3>? sky = null) {
        const int margin = LightGrid.MaxRange;
        var origin = viewOrigin - new Vector2i(margin, margin);
        var size = viewSize + new Vector2i(margin * 2, margin * 2);
        var grid = new LightGrid();
        var tints = new Vector3[size.X * size.Y];
        var skyLight = new Vector3[size.X * size.Y];
        grid.Begin(size.X, size.Y, missing: true);
        for (var y = 0; y < size.Y; y++) {
            for (var x = 0; x < size.X; x++) {
                var tile = origin + new Vector2i(x, y);
                if (tile.X < 0 || tile.Y < 0 || tile.X >= MapSize.X || tile.Y >= MapSize.Y)
                    continue; // No tile there

                grid.SetOpaque(new(x, y), opaque(tile));
                if (!opaque(tile) && sky != null)
                    skyLight[y * size.X + x] = sky(tile);
                tints[y * size.X + x] = tint(tile);
            }
        }

        var area = UIBox2i.FromDimensions(new Vector2i(margin - LightGrid.BounceMargin, margin - LightGrid.BounceMargin),
            viewSize + new Vector2i(LightGrid.BounceMargin * 2, LightGrid.BounceMargin * 2));
        var lit = Box2.FromDimensions(new Vector2(margin - LightGrid.BounceMargin),
            viewSize + new Vector2i(LightGrid.BounceMargin * 2, LightGrid.BounceMargin * 2));
        var direct = new Vector3[size.X * size.Y * 4];
        var corners = new Vector3[(size.X + 1) * (size.Y + 1)];
        var bounced = new Vector3[size.X * size.Y];
        var depths = new float[LightGrid.Directions];
        foreach (var light in lights) {
            var range = Math.Min(light.Range, LightGrid.MaxRange);
            var reach = LightGrid.Reach(range);
            var middle = light.Middle - origin;
            var nearest = Vector2.Clamp(middle, lit.BottomLeft, lit.TopRight);
            if (reach <= 0 || (nearest - middle).LengthSquared() >= reach * reach)
                continue;

            var tileReach = LightGrid.TileReach(range);
            var width = tileReach * 2 + 1;
            var tiles = new float[width * width * 4];
            var tileCorners = new float[(width + 1) * (width + 1)];
            grid.Shine(middle + light.Offset, middle, range, depths, tiles, tileCorners);

            var corner = LightGrid.TileOf(middle) - new Vector2i(tileReach, tileReach);
            for (var y = Math.Max(corner.Y, area.Top); y < Math.Min(corner.Y + width, area.Bottom); y++) {
                for (var x = Math.Max(corner.X, area.Left); x < Math.Min(corner.X + width, area.Right); x++) {
                    for (var i = 0; i < 4; i++)
                        direct[(y * size.X + x) * 4 + i] += light.Color * tiles[((y - corner.Y) * width + x - corner.X) * 4 + i];
                }
            }

            for (var y = Math.Max(corner.Y, area.Top); y <= Math.Min(corner.Y + width, area.Bottom); y++) {
                for (var x = Math.Max(corner.X, area.Left); x <= Math.Min(corner.X + width, area.Right); x++)
                    corners[y * (size.X + 1) + x] += light.Color * tileCorners[(y - corner.Y) * (width + 1) + x - corner.X];
            }
        }

        var bounceSource = new Vector3[size.X * size.Y];
        LightGrid.FindBounceSource(direct, skyLight, bounceSource);

        grid.Bounce(bounceSource, tints, Bounce, area, bounced);
        var shadows = new Vector3[size.X * size.Y * 4];
        grid.FindShadowLight(bounced, corners, UIBox2i.FromDimensions(new(margin, margin), viewSize), shadows);

        var result = new Vector3[viewSize.X, viewSize.Y];
        for (var y = 0; y < viewSize.Y; y++) {
            for (var x = 0; x < viewSize.X; x++) {
                var tile = new Vector2i(x + margin, y + margin);
                if (!grid.IsOpaque(tile))
                    result[x, y] = grid.LightOn(direct, shadows, corners, skyLight, tile);
            }
        }

        return result;
    }

    /// <summary>
    /// Rooms 9 tiles across with a doorway in the middle of each wall
    /// </summary>
    private static bool IsStationWall(Vector2i tile) {
        var wallX = tile.X % 10 == 0;
        var wallY = tile.Y % 10 == 0;
        var door = (wallX && tile.Y % 10 == 5) || (wallY && tile.X % 10 == 5);

        return (wallX || wallY) && !door;
    }

    private static Vector3 StationTint(Vector2i tile) {
        // Some rooms have colored floors
        return (tile.X / 10 + tile.Y / 10) % 3 == 0 ? new Vector3(0.6f, 0.8f, 1f) : Vector3.One;
    }

    [Test]
    public void SameAsClientsDrawIt() {
        var lights = new List<Light>();
        var random = new Random(1);
        for (var y = 3; y < 7; y++) {
            for (var x = 3; x < 7; x++) {
                if (random.Next(3) == 0)
                    continue; // A dark room

                // A lamp on the south wall of the room, as vgstation13 has them, sometimes colored
                var color = random.Next(4) == 0 ? new Vector3(1f, 0.5f, 0.3f) : Vector3.One;
                lights.Add(new(new(x * 10 + 5.5f, y * 10 + 1.5f), 6 + random.Next(3), color * 1.5f, new(0, -13 / 32f)));
            }
        }

        // And someone walking about with a flashlight, mid-tile
        lights.Add(new(new(47.3f, 52.8f), 4, Vector3.One));

        var field = new LightField(MapSize, new TestTiles(IsStationWall, StationTint), Bounce);
        for (var i = 0; i < lights.Count; i++)
            SetLight(field, i + 1, lights[i]);

        var viewOrigin = new Vector2i(38, 41);
        var viewSize = new Vector2i(21, 15);
        var client = ClientLight(IsStationWall, StationTint, lights, viewOrigin, viewSize);

        var worst = 0f;
        var lit = 0;
        for (var y = 0; y < viewSize.Y; y++) {
            for (var x = 0; x < viewSize.X; x++) {
                var tile = viewOrigin + new Vector2i(x, y);
                if (IsStationWall(tile))
                    continue;

                var server = field.LightAt(tile);
                worst = Math.Max(worst, (server - client[x, y]).Length());
                if (server.X > 0.1f)
                    lit++;
            }
        }

        TestContext.Out.WriteLine($"{lit} lit tiles, furthest apart by {worst}");
        Assert.Multiple(() => {
            Assert.That(lit, Is.GreaterThan(50), "Lit tiles to compare");
            Assert.That(worst, Is.LessThan(0.005f), "The furthest the server's light is from the client's");
        });
    }

    /// <summary>
    /// How bright vgstation13's own lighting makes a tile in BYOND: each light lights the corners of the clear tiles in view()
    /// of it, and get_lumcount() takes a tile to be as bright as its four corners are on average
    /// </summary>
    private static float[,] ByondLight(bool[,] walls, List<Light> lights) {
        var (width, height) = (walls.GetLength(0), walls.GetLength(1));
        var corners = new float[width + 1, height + 1];
        foreach (var light in lights) {
            var middle = LightGrid.TileOf(light.Middle);
            var reach = (int)light.Range;
            var view = new ViewAlgorithm.Tile?[reach * 2 + 1, reach * 2 + 1];
            for (var x = -reach; x <= reach; x++) {
                for (var y = -reach; y <= reach; y++) {
                    var tile = middle + new Vector2i(x, y);
                    if (tile.X >= 0 && tile.Y >= 0 && tile.X < width && tile.Y < height)
                        view[x + reach, y + reach] = new() { DeltaX = x, DeltaY = y, Opaque = walls[tile.X, tile.Y] };
                }
            }

            ViewAlgorithm.CalculateVisibility(view, ignoreLight: true);
            var reached = new HashSet<Vector2i>();
            foreach (var tile in view) {
                if (tile is not { IsVisible: true, Opaque: false })
                    continue;

                for (var i = 0; i < 4; i++)
                    reached.Add(middle + new Vector2i(tile.DeltaX + i % 2, tile.DeltaY + i / 2));
            }

            foreach (var corner in reached) {
                var offset = corner - (middle + new Vector2(0.5f));
                corners[corner.X, corner.Y] += LightGrid.Falloff(offset.LengthSquared(), light.Range) * light.Color.X;
            }
        }

        var result = new float[width, height];
        for (var x = 0; x < width; x++) {
            for (var y = 0; y < height; y++)
                result[x, y] = (corners[x, y] + corners[x + 1, y] + corners[x, y + 1] + corners[x + 1, y + 1]) / 4;
        }

        return result;
    }

    /// <summary>
    /// Players must not see better here than in BYOND, so what's dark there has to be dark here. Nor may what's lit there be
    /// black here, as it'd look like it's out of sight.
    /// </summary>
    [Test]
    public void DarkWhereByondIsDark() {
        const int size = 48;
        var random = new Random(3);
        var (dark, seenInTheDark, lit, unseenInTheLight, brighter, sumHere, sumByond, wallsApart) = (0, 0, 0, 0, 0, 0f, 0f, 0f);
        for (var scene = 0; scene < 40; scene++) {
            // Rooms of different sizes with doorways, and things in them that stop light
            var walls = new bool[size, size];
            var (roomWidth, roomHeight) = (random.Next(6, 17), random.Next(6, 17));
            for (var x = 0; x < size; x++) {
                for (var y = 0; y < size; y++) {
                    var wall = x % roomWidth == 0 || y % roomHeight == 0;

                    walls[x, y] = random.Next(100) < (wall ? 88 : 3);
                }
            }

            var lights = new List<Light>();
            for (var i = 0; i < 5; i++) {
                var tile = new Vector2i(random.Next(size), random.Next(size));
                if (!walls[tile.X, tile.Y])
                    lights.Add(new(tile + new Vector2(0.5f), random.Next(2, 10), Vector3.One * (1 + random.NextSingle() * 3)));
            }

            var byond = ByondLight(walls, lights);
            var field = new LightField(new(size, size), new TestTiles(tile => walls[tile.X, tile.Y], _ => Vector3.One), Bounce);
            for (var i = 0; i < lights.Count; i++)
                SetLight(field, i + 1, lights[i]);

            for (var x = 0; x < size; x++) {
                for (var y = 0; y < size; y++) {
                    var here = field.LightAt(new(x, y));
                    if (walls[x, y]) {
                        wallsApart = Math.Max(wallsApart, Math.Abs(here.X - byond[x, y]));
                        continue;
                    }

                    if (byond[x, y] <= 0) {
                        dark++;
                        if (LightGrid.IsSeenBy(here))
                            seenInTheDark++;
                    } else {
                        lit++;
                        sumHere += here.X;
                        sumByond += byond[x, y];
                        if (here.X > byond[x, y] + 0.0001f)
                            brighter++;
                        if (byond[x, y] > 0.03f && !LightGrid.IsSeenBy(here))
                            unseenInTheLight++;
                    }
                }
            }
        }

        TestContext.Out.WriteLine($"{seenInTheDark} of {dark} tiles that are dark in BYOND can be seen here, {brighter} of {lit} " +
                                  $"lit ones are brighter here, and they're {sumHere / lit} bright on average (BYOND: {sumByond / lit})");
        Assert.Multiple(() => {
            Assert.That(dark, Is.GreaterThan(10000), "Dark tiles to compare");
            Assert.That(lit, Is.GreaterThan(5000), "Lit tiles to compare");
            Assert.That(seenInTheDark, Is.Zero, "Dark tiles that can be seen");
            Assert.That(unseenInTheLight, Is.Zero, "Lit tiles that can't be seen");
            Assert.That(brighter, Is.Zero, "Tiles that are brighter");
            Assert.That(sumHere, Is.LessThan(sumByond), "All light");
            Assert.That(wallsApart, Is.LessThan(0.0001f), "The furthest the light on a wall is from BYOND's");
        });
    }

    /// <summary>
    /// There's nothing outside the map for light to get around a wall by, on the server or on clients
    /// </summary>
    [Test]
    public void LightStaysInRoomAtTheEdgeOfTheMap() {
        // A room in the corner of the map, with nothing but the map's edge on two sides
        static bool Wall(Vector2i tile) => (tile.X == 6 && tile.Y <= 9) || (tile.Y == 9 && tile.X <= 6);

        var lights = new List<Light> { new(new(4.5f, 1.5f), 9, Vector3.One * 2), new(new(1.5f, 6.5f), 9, Vector3.One * 2) };
        var field = new LightField(MapSize, new TestTiles(Wall, _ => Vector3.One), Bounce);
        for (var i = 0; i < lights.Count; i++)
            SetLight(field, i + 1, lights[i]);

        var client = ClientLight(Wall, _ => Vector3.One, lights, Vector2i.Zero, new(21, 15));
        for (var x = 0; x < 21; x++) {
            for (var y = 0; y < 15; y++) {
                if (Wall(new(x, y)))
                    continue;

                var server = field.LightAt(new(x, y));
                if (x < 6 && y < 9)
                    Assert.That(server.X, Is.GreaterThan(0), $"{x}, {y}, in the room");
                else
                    Assert.That(server, Is.EqualTo(Vector3.Zero), $"{x}, {y}, outside it");
                Assert.That((server - client[x, y]).Length(), Is.LessThan(0.005f), $"{x}, {y}, on clients");
            }
        }
    }

    /// <summary>
    /// What vgstation13 decides by how bright a tile is shouldn't depend on whether it's on BYOND
    /// </summary>
    [Test]
    public void SameAsByondWithoutShadows() {
        const int size = 40;
        var random = new Random(5);
        var lights = new List<Light>();
        for (var i = 0; i < 12; i++) {
            var middle = new Vector2(random.Next(size), random.Next(size)) + new Vector2(0.5f);

            // Lamps shine from up to 13 pixels from the middle of their tile
            lights.Add(new(middle, 1.4f + random.NextSingle() * 9, Vector3.One * (0.2f + random.NextSingle() * 2),
                new(random.Next(-13, 14) / 32f, random.Next(-13, 14) / 32f)));
        }

        // Some take light away
        for (var i = 0; i < 3; i++)
            lights.Add(new(new Vector2(random.Next(size), random.Next(size)) + new Vector2(0.5f), 6, Vector3.One * -1.5f));

        var byond = ByondLight(new bool[size, size], lights);
        var field = new LightField(new(size, size), new TestTiles(_ => false, _ => Vector3.One), Bounce);
        for (var i = 0; i < lights.Count; i++)
            SetLight(field, i + 1, lights[i]);

        for (var x = 0; x < size; x++) {
            for (var y = 0; y < size; y++)
                Assert.That(field.LightAt(new(x, y)).X, Is.EqualTo(byond[x, y]).Within(0.0001f), $"{x}, {y}");
        }
    }

    /// <summary>
    /// One lamp in the corner of a big hall left all of the hall dimly lit
    /// </summary>
    [Test]
    public void LampDoesNotLightTheWholeHall() {
        static bool Wall(Vector2i tile) => tile.X is 0 or 25 || tile.Y is 0 or 20;

        var field = new LightField(new(26, 21), new TestTiles(Wall, _ => Vector3.One), Bounce);
        SetLight(field, 1, new(new(24.5f, 10.5f), 6, Vector3.One * 1.5f));

        Assert.That(LightGrid.IsSeenBy(field.LightAt(new(20, 10))), Is.True, "In its range");
        for (var x = 1; x < 17; x++)
            Assert.That(field.LightAt(new(x, 10)), Is.EqualTo(Vector3.Zero), $"{24 - x} tiles away");
    }

    [Test]
    public void WallsAndLightsChanging() {
        var walls = new HashSet<Vector2i>();
        var field = new LightField(new(40, 40), new TestTiles(walls.Contains, _ => Vector3.One), Bounce);
        SetLight(field, 1, new(new(10.5f, 10.5f), 8, Vector3.One));

        var nearby = field.LightAt(new(12, 10));
        var behind = field.LightAt(new(14, 10));
        Assert.That(nearby.X, Is.GreaterThan(behind.X), "Further from the light");
        Assert.That(behind.X, Is.GreaterThan(0), "Still lit");

        // A wall goes up between them
        for (var y = 5; y <= 15; y++)
            walls.Add(new(13, y));
        for (var y = 5; y <= 15; y++)
            field.TileChanged(new(13, y), false);

        var shadowed = field.LightAt(new(14, 10));
        Assert.That(shadowed.X, Is.LessThan(behind.X * 0.5f), "Behind the wall");
        Assert.That(field.LightAt(new(13, 10)).X, Is.GreaterThan(0).And.LessThan(field.LightAt(new(12, 10)).X), "Only one side of it is lit");
        Assert.That(field.IsLightOn(new(13, 10)), Is.True, "A wall is seen by the light beside it");
        Assert.That(field.IsLightOn(new(13, 0)), Is.False, "Not in the dark");

        // And comes down again
        walls.Clear();
        for (var y = 5; y <= 15; y++)
            field.TileChanged(new(13, y), false);
        Assert.That(field.LightAt(new(14, 10)), Is.EqualTo(behind));

        // The light moves next to where it was dim
        SetLight(field, 1, new(new(14.5f, 10.5f), 8, Vector3.One));
        Assert.That(field.LightAt(new(14, 10)).X, Is.GreaterThan(nearby.X));

        // And it's gone
        field.RemoveLight(1);
        Assert.That(field.LightAt(new(14, 10)), Is.EqualTo(Vector3.Zero));
    }

    /// <summary>
    /// Light bounces onto what a shadow falls on, and some of it is there without that
    /// </summary>
    [Test]
    public void ShadowsAreNotBlack() {
        // A small room with a lamp in a corner and a pillar beside it
        static bool Wall(Vector2i tile) => tile.X is 5 or 11 || tile.Y is 5 or 11 || tile == new Vector2i(8, 8);

        var field = new LightField(new(17, 17), new TestTiles(Wall, _ => Vector3.One), 1);
        SetLight(field, 1, new(new(6.5f, 6.5f), 9, Vector3.One));

        var withBounce = LightInRoom();
        field.Bounce = 0;
        var without = LightInRoom();
        Assert.Multiple(() => {
            Assert.That(without, Has.All.GreaterThan(0.05f));
            Assert.That(withBounce.Zip(without, (a, b) => a - b), Has.All.GreaterThanOrEqualTo(0).And.Some.GreaterThan(0.02f));
        });
        return;

        float[] LightInRoom() {
            return (from y in Enumerable.Range(6, 5)
                from x in Enumerable.Range(6, 5)
                where !Wall(new(x, y))
                select field.LightAt(new(x, y)).X).ToArray();
        }
    }

    [Test]
    public void LightFromAnotherChunk() {
        // The light is in one chunk and lights the next, which was worked out before it was there
        var field = new LightField(new(64, 64), new TestTiles(_ => false, _ => Vector3.One), Bounce);
        var tile = new Vector2i(LightField.ChunkSize + 1, 5);
        Assert.That(field.LightAt(tile), Is.EqualTo(Vector3.Zero));

        SetLight(field, 1, new(new(LightField.ChunkSize - 2.5f, 5.5f), 8, Vector3.One));
        Assert.That(field.LightAt(tile).X, Is.GreaterThan(0.2f));
    }

    [Test]
    public void SmallerThanAChunk() {
        var field = new LightField(new(5, 5), new TestTiles(_ => false, _ => Vector3.One), Bounce);
        Assert.That(field.LightAt(new(2, 2)), Is.EqualTo(Vector3.Zero));

        SetLight(field, 1, new(new(0.5f, 2.5f), 5, Vector3.One));
        var atLight = field.LightAt(new(0, 2));
        var near = field.LightAt(new(2, 2));
        Assert.That(atLight.X, Is.GreaterThan(near.X));
        Assert.That(near.X, Is.GreaterThan(0));
    }

    [Test]
    public void TooSmallToLightAnything() {
        var field = new LightField(new(8, 8), new TestTiles(_ => false, _ => Vector3.One), Bounce);
        SetLight(field, 1, new(new(4.5f, 4.5f), 5, Vector3.One));
        SetLight(field, 1, new(new(4.5f, 4.5f), 1, Vector3.One * 10));

        Assert.That(field.LightAt(new(4, 4)), Is.EqualTo(Vector3.Zero));
    }

    [Test]
    public void LightsAddUp() {
        var field = new LightField(new(32, 32), new TestTiles(_ => false, _ => Vector3.One), 0);
        SetLight(field, 1, new(new(16.5f, 16.5f), 8, Vector3.One));
        var one = field.LightAt(new(16, 16)).X;
        for (var i = 2; i <= 3; i++)
            SetLight(field, i, new(new(16.5f, 16.5f), 8, Vector3.One));

        Assert.That(field.LightAt(new(16, 16)).X, Is.EqualTo(one * 3).Within(0.0001f));
    }

    /// <summary>
    /// Open ground under the sky to the west, and the station to the east of it, with lights in its rooms
    /// </summary>
    [Test]
    public void SkySameAsClientsDrawIt() {
        var sky = new Vector3(0.9f, 0.7f, 0.5f);
        bool Opaque(Vector2i tile) => tile.X >= 50 && IsStationWall(tile);
        bool Outdoors(Vector2i tile) => tile.X < 50;
        Vector3 SkyLight(Vector2i tile) => Outdoors(tile) ? sky : Vector3.Zero;

        var lights = new List<Light>();
        for (var y = 3; y < 7; y++) {
            for (var x = 5; x < 8; x++)
                lights.Add(new(new(x * 10 + 5.5f, y * 10 + 1.5f), 7, Vector3.One * 1.5f, new(0, -13 / 32f)));
        }

        // A lamp outside, which shines on the sky's light
        lights.Add(new(new(44.5f, 47.5f), 5, new(1f, 0.8f, 0.4f)));

        var field = new LightField(MapSize, new TestTiles(Opaque, StationTint, Outdoors, _ => sky), Bounce);
        for (var i = 0; i < lights.Count; i++)
            SetLight(field, i + 1, lights[i]);

        var viewOrigin = new Vector2i(38, 41);
        var viewSize = new Vector2i(21, 15);
        var client = ClientLight(Opaque, StationTint, lights, viewOrigin, viewSize, SkyLight);

        var worst = 0f;
        var spilled = 0;
        for (var y = 0; y < viewSize.Y; y++) {
            for (var x = 0; x < viewSize.X; x++) {
                var tile = viewOrigin + new Vector2i(x, y);
                if (Opaque(tile))
                    continue;

                var server = field.LightAt(tile);
                worst = Math.Max(worst, (server - client[x, y]).Length());
                if (!Outdoors(tile) && tile.X < 60 && server.Z > 0.05f) // Sky light that got into the station's first rooms
                    spilled++;
            }
        }

        TestContext.Out.WriteLine($"{spilled} tiles inside with light from outside, furthest apart by {worst}");
        Assert.Multiple(() => {
            Assert.That(spilled, Is.GreaterThan(5), "Tiles inside lit through the doorways");
            Assert.That(worst, Is.LessThan(0.005f), "The furthest the server's light is from the client's");
        });
    }

    [Test]
    public void SkyLightsOutdoorsEvenly() {
        // A hut with its door on the west side
        static bool Wall(Vector2i tile) =>
            tile.X is >= 20 and <= 26 && tile.Y is >= 10 and <= 16 && (tile.X is 20 or 26 || tile.Y is 10 or 16) &&
            tile != new Vector2i(20, 13);
        static bool Outdoors(Vector2i tile) => !(tile.X is > 20 and < 26 && tile.Y is > 10 and < 16);

        var sky = new Vector3(0.5f, 0.45f, 0.4f);
        var field = new LightField(new(40, 40), new TestTiles(Wall, _ => new(0.5f, 1f, 0.5f), Outdoors, _ => sky), Bounce);

        var outside = field.LightAt(new(5, 5));
        var byDoor = field.LightAt(new(21, 13));
        var deepInside = field.LightAt(new(25, 13));
        Assert.Multiple(() => {
            Assert.That(outside, Is.EqualTo(sky), "The sky's color, not the green ground's");
            Assert.That(field.LightAt(new(35, 30)), Is.EqualTo(outside), "Evenly");
            Assert.That(field.LightAt(new(19, 20)), Is.EqualTo(outside), "Beside the hut as well");
            Assert.That(byDoor.X, Is.LessThan(outside.X).And.GreaterThan(0.05f), "In through the door");
            Assert.That(deepInside, Is.EqualTo(Vector3.Zero), "Not any further");
        });
    }

    [Test]
    public void SkyChanging() {
        var sky = new Vector3(0.4f);
        var indoors = new HashSet<Vector2i>();
        var tiles = new TestTiles(_ => false, _ => Vector3.One, tile => !indoors.Contains(tile), tile => tile.X < 20 ? sky : Vector3.Zero);
        var field = new LightField(new(40, 40), tiles, Bounce);

        Assert.That(field.LightAt(new(5, 5)), Is.EqualTo(sky));
        Assert.That(field.LightAt(new(35, 5)).X, Is.LessThan(0.01f), "Not under the sky");

        // The sky gets brighter. The field isn't told about the tiles past the sky, so they're kept as they were.
        sky = new Vector3(0.5f);
        field.SkyChanged(Vector2i.Zero, new(19, 39));
        Assert.That(field.LightAt(new(5, 5)), Is.EqualTo(sky));

        // A tile goes indoors, as a shuttle lands on it
        indoors.Add(new(5, 5));
        field.TileChanged(new(5, 5), false);
        var covered = field.LightAt(new(5, 5));
        Assert.That(covered.X, Is.LessThan(sky.X).And.GreaterThan(0), "Only what bounces onto it");

        // And it leaves again
        indoors.Clear();
        field.TileChanged(new(5, 5), false);
        Assert.That(field.LightAt(new(5, 5)), Is.EqualTo(sky));

        // The sky goes dark
        sky = Vector3.Zero;
        field.SkyChanged(Vector2i.Zero, new(19, 39));
        Assert.That(field.LightAt(new(5, 5)), Is.EqualTo(Vector3.Zero));
    }

    private static void SetLight(LightField field, int id, Light light) {
        field.SetLight(id, light.Position, light.Middle, light.Range, light.Color);
    }

    private sealed class TestTiles(Func<Vector2i, bool> opaque, Func<Vector2i, Vector3> tint,
        Func<Vector2i, bool>? outdoors = null, Func<Vector2i, Vector3>? sky = null) : ILightTiles {
        public bool IsOpaque(Vector2i tile) => opaque(tile);

        public Vector3 TintOf(Vector2i tile) => tint(tile);

        public bool IsOutdoors(Vector2i tile) => outdoors?.Invoke(tile) ?? false;

        public Vector3 SkyOver(Vector2i tile) => sky?.Invoke(tile) ?? Vector3.Zero;
    }
}
