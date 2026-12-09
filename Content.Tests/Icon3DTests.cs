using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenDreamClient.Resources.ResourceTypes;
using Robust.Client.Graphics;
using Robust.Shared.Maths;

namespace Content.Tests;

/// <summary>
/// The boxes that <see cref="Icon3DResource"/> makes of 3D textures, for the 3D view (opendream.view3d)
/// </summary>
[TestFixture]
public sealed class Icon3DTests {
    private static readonly Vector2i IconSize = new(32, 32);

    [Test]
    public void BoxIsMeasuredFromItsTopAndFront() {
        // 4 to 28 across, 6 to 20 back, 10 to 25 up
        var part = MakePart(1, new Box2(4, 6, 28, 20), 10, 25);

        Assert.Multiple(() => {
            Assert.That(part.Footprint, Is.EqualTo(new Box2(4, 6, 28, 20)));
            Assert.That(part.Bottom, Is.EqualTo(10));
            Assert.That(part.Top, Is.EqualTo(25));
        });
    }

    [Test]
    public void WithoutATopTheSidesGiveTheDepth() {
        var part = new Icon3DResource.Part(1) {
            [Icon3DFace.Front] = MakeFace(new UIBox2i(5, 2, 27, 32)),
            [Icon3DFace.Side] = MakeFace(new UIBox2i(8, 2, 24, 32))
        };
        part.Measure(IconSize);

        Assert.That(part.Footprint, Is.EqualTo(new Box2(5, 8, 27, 24)));

        // The left side has the front on its right
        part[Icon3DFace.Side] = null;
        part[Icon3DFace.Left] = MakeFace(new UIBox2i(2, 2, 18, 32));
        part.Measure(IconSize);

        Assert.That(part.Footprint, Is.EqualTo(new Box2(5, 14, 27, 30)));
    }

    [Test]
    public void FrontsBehindOtherBoxesAreCutOut() {
        var desk = MakePart(1, new Box2(2, 4, 30, 26), 0, 12);
        var monitor = MakePart(2, new Box2(4, 16, 28, 24), 8, 28); // Its foot is behind the desk
        var lamp = MakePart(3, new Box2(10, 10, 14, 14), 12, 20); // In front of the monitor
        var parts = new List<Icon3DResource.Part> { desk, monitor, lamp };
        foreach (var part in parts)
            part.FindFrontSeen(parts);

        Assert.That(desk.FrontSeen, Is.EqualTo(new[] { new Box2(2, 0, 30, 12) }));
        Assert.That(lamp.FrontSeen, Is.EqualTo(new[] { new Box2(10, 12, 14, 20) }));
        for (var x = 0.5f; x < 32; x++) {
            for (var z = 0.5f; z < 32; z++) {
                var seen = x is > 4 and < 28 && z is > 12 and < 28 && !(x is > 10 and < 14 && z < 20);

                Assert.That(monitor.FrontSeen.Count(piece => piece.Contains(new Vector2(x, z))), Is.EqualTo(seen ? 1 : 0), $"{x},{z}");
            }
        }
    }

    [Test]
    public void BoxesThatCoverOthersAreFound() {
        var random = new Random(13);
        var covering = 0;

        for (var i = 0; i < 20000; i++) {
            var a = RandomPart(random);
            var b = RandomPart(random);
            if (Overlap(a, b))
                continue;

            // Where the line from the camera to a point of one box goes through the other, that one covers it
            var camera = new Vector3(random.Next(-200, 232), random.Next(-200, 232), random.Next(40, 400));
            var point = new Vector3(Within(b.Footprint.Left, b.Footprint.Right), Within(b.Footprint.Bottom, b.Footprint.Top),
                Within(b.Bottom, b.Top));
            if (!Crosses(a, camera, point))
                continue;

            covering++;
            Assert.That(a.CanCover(b, camera), $"{a.Footprint} {a.Bottom}-{a.Top}, {b.Footprint} {b.Bottom}-{b.Top} from {camera}");
        }

        Assert.That(covering, Is.GreaterThan(100));

        float Within(float low, float high) => low + (high - low) * random.NextSingle();
    }

    private static Icon3DResource.Part RandomPart(Random random) {
        var (x, width) = Span();
        var (y, depth) = Span();
        var (z, height) = Span();

        return MakePart(1, Box2.FromDimensions(x, y, width, depth), z, z + height);

        (int, int) Span() {
            var size = random.Next(1, 20);
            return (random.Next(0, 33 - size), size);
        }
    }

    private static bool Overlap(Icon3DResource.Part a, Icon3DResource.Part b) {
        return a.Footprint.Left < b.Footprint.Right && b.Footprint.Left < a.Footprint.Right &&
               a.Footprint.Bottom < b.Footprint.Top && b.Footprint.Bottom < a.Footprint.Top &&
               a.Bottom < b.Top && b.Bottom < a.Top;
    }

    /// <summary>
    /// Whether the line between two points goes through a box
    /// </summary>
    private static bool Crosses(Icon3DResource.Part box, Vector3 from, Vector3 to) {
        float enter = 0, leave = 1;

        return Clip(box.Footprint.Left, box.Footprint.Right, from.X, to.X) &&
               Clip(box.Footprint.Bottom, box.Footprint.Top, from.Y, to.Y) &&
               Clip(box.Bottom, box.Top, from.Z, to.Z) && leave - enter > 0.0001f;

        bool Clip(float low, float high, float start, float end) {
            var step = end - start;
            if (step == 0)
                return start > low && start < high;

            enter = Math.Max(enter, Math.Min((low - start) / step, (high - start) / step));
            leave = Math.Min(leave, Math.Max((low - start) / step, (high - start) / step));
            return enter < leave;
        }
    }

    private static Icon3DResource.Part MakePart(int number, Box2 footprint, int bottom, int top) {
        int left = (int)footprint.Left, right = (int)footprint.Right;
        var part = new Icon3DResource.Part(number) {
            [Icon3DFace.Front] = MakeFace(new UIBox2i(left, 32 - top, right, 32 - bottom)),
            [Icon3DFace.Top] = MakeFace(new UIBox2i(left, 32 - (int)footprint.Top, right, 32 - (int)footprint.Bottom))
        };

        part.Measure(IconSize);
        return part;
    }

    private static Icon3DResource.Face MakeFace(UIBox2i opaque) {
        return new Icon3DResource.Face(Array.Empty<AtlasTexture>(), Array.Empty<TimeSpan>(), TimeSpan.Zero, opaque);
    }
}
