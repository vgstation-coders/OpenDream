using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenDreamClient.Rendering.View3D;
using OpenDreamShared.Dream;
using Robust.Shared.Maths;
using Color = Robust.Shared.Maths.Color;

namespace Content.Tests;

/// <summary>
/// Cutting off what the 3D view's camera can't see of what's under the floor, through a hole in it
/// </summary>
[TestFixture]
public sealed class HoleClipperTests {
    private const float Depth = 0.25f;
    private const AtomDirection AllSides = AtomDirection.North | AtomDirection.South | AtomDirection.East | AtomDirection.West;

    private static readonly Box2 View = new(92.5f, 42.5f, 107.5f, 57.5f);

    private static View3DCamera Look(int heading) {
        var camera = new View3DCamera();
        camera.TurnTowards(heading, 0);
        camera.SetUp(View, 32, 40, 20, 0.55f);
        return camera;
    }

    private static HoleClipper.Corner[] MakeBottom(Vector2 tile, float height = -Depth) {
        return [
            new(new Vector3(tile, height), new Vector2(0, 1), Color.White),
            new(new Vector3(tile + Vector2.UnitX, height), new Vector2(1, 1), Color.White),
            new(new Vector3(tile + Vector2.One, height), new Vector2(1, 0), Color.Black),
            new(new Vector3(tile + Vector2.UnitY, height), new Vector2(0, 0), Color.Black)
        ];
    }

    private static List<HoleClipper.Corner> Cut(View3DCamera camera, HoleClipper.Corner[] corners, Vector2 tile, AtomDirection closed) {
        return new HoleClipper(camera).Cut(corners, tile, closed).ToList();
    }

    [Test]
    public void NothingIsSeenPastTheEdges([Range(0, 3)] int heading, [Values(-6, 0, 5)] int x, [Values(-3, 0, 7)] int y) {
        var camera = Look(heading);
        var tile = new Vector2(100 + x, 50 + y);
        var seen = Cut(camera, MakeBottom(tile), tile, AllSides);

        Assert.That(seen, Has.Count.InRange(3, 8));
        foreach (var corner in seen) {
            // Where the line of sight to it goes through the floor
            Assert.That(camera.Project(corner.World, out var shown, out _), Is.True);
            var through = camera.ScreenToGround(shown)!.Value - tile;

            Assert.That(corner.World.Z, Is.EqualTo(-Depth).Within(0.0001f));
            Assert.That(Math.Min(through.X, through.Y), Is.GreaterThan(-HoleClipper.Slack - 0.001f));
            Assert.That(Math.Max(through.X, through.Y), Is.LessThan(1 + HoleClipper.Slack + 0.001f));
        }
    }

    [TestCase(0, AtomDirection.South, AtomDirection.North)]
    [TestCase(1, AtomDirection.West, AtomDirection.East)]
    [TestCase(2, AtomDirection.North, AtomDirection.South)]
    [TestCase(3, AtomDirection.East, AtomDirection.West)]
    public void OnlyTheNearEdgeHidesTheBottom(int heading, AtomDirection near, AtomDirection far) {
        var camera = Look(heading);
        var tile = new Vector2(99.5f, 49.5f); // Straight ahead
        var bottom = MakeBottom(tile);

        Assert.Multiple(() => {
            Assert.That(AreaOf(Cut(camera, bottom, tile, AtomDirection.None)), Is.EqualTo(1).Within(0.0001f));
            Assert.That(AreaOf(Cut(camera, bottom, tile, far)), Is.EqualTo(1).Within(0.0001f));
            Assert.That(AreaOf(Cut(camera, bottom, tile, near)), Is.InRange(0.7f, 0.9f));
        });
    }

    [Test]
    public void WhatIsLevelWithTheFloorIsAllSeen([Range(0, 3)] int heading) {
        var tile = new Vector2(103, 46);

        Assert.That(AreaOf(Cut(Look(heading), MakeBottom(tile, 0), tile, AllSides)), Is.EqualTo(1).Within(0.0001f));
    }

    [Test]
    public void WhatIsUnderTheFloorBesideItIsNotSeen() {
        var tile = new Vector2(100, 50);

        Assert.That(Cut(Look(0), MakeBottom(tile - Vector2.UnitY), tile, AllSides), Is.Empty);
    }

    [Test]
    public void TheTextureStaysInPlace([Range(0, 3)] int heading) {
        var tile = new Vector2(104, 53);

        foreach (var corner in Cut(Look(heading), MakeBottom(tile), tile, AllSides)) {
            var within = new Vector2(corner.World.X, corner.World.Y) - tile;

            Assert.That(corner.UV.X, Is.EqualTo(within.X).Within(0.0001f));
            Assert.That(corner.UV.Y, Is.EqualTo(1 - within.Y).Within(0.0001f));
            Assert.That(corner.Color.R, Is.EqualTo(1 - within.Y).Within(0.0001f));
        }
    }

    private static float AreaOf(List<HoleClipper.Corner> corners) {
        var area = 0f;
        for (var i = 0; i < corners.Count; i++) {
            Vector3 a = corners[i].World, b = corners[(i + 1) % corners.Count].World;
            area += (a.X * b.Y - b.X * a.Y) / 2;
        }

        return MathF.Abs(area);
    }
}
