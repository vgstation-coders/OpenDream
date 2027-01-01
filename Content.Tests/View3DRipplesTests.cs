using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenDreamClient.Rendering.View3D;
using Robust.Shared.GameObjects;

namespace Content.Tests;

/// <summary>
/// The rings in the 3D view's water
/// </summary>
[TestFixture]
public sealed class View3DRipplesTests {
    private const double Frame = 1 / 60.0;
    private static readonly EntityUid Walker = new(1000);

    private readonly WaterRipples _ripples = new();

    [SetUp]
    public void Clear() {
        _ripples.Clear();
    }

    [Test]
    public void WalkersLeaveRingsInCrowdedWater() {
        var missing = 0;
        for (var i = 0; i < 600; i++) {
            var now = i * Frame;
            NoteThingsStandingStill(40, now);

            // They walk up, and everything else is below 0
            var at = new Vector2(0, (float)now * 3);
            _ripples.Note(Walker, at, now);
            _ripples.Update(now, Vector2.Zero);
            if (now > 1 && !_ripples.Middles.Take(_ripples.Count).Any(ring => ring.Y > 0 && at.Y - ring.Y < 0.5f))
                missing++;
        }

        Assert.That(missing, Is.Zero, "Frames without a ring right behind the walker");
    }

    [Test]
    public void ThingsComingIntoViewDoNotAllMakeRingsAtOnce() {
        NoteThingsStandingStill(10, 0);
        _ripples.Update(0, Vector2.Zero);

        Assert.That(_ripples.Count, Is.LessThan(5));
    }

    [Test]
    public void ThingsStandingStillMakeRings() {
        for (var i = 0; i < 180; i++)
            NoteThingsStandingStill(1, i * Frame);

        _ripples.Update(180 * Frame, Vector2.Zero);
        Assert.That(_ripples.Count, Is.Not.Zero);
    }

    private void NoteThingsStandingStill(int count, double now) {
        for (var i = 0; i < count; i++)
            _ripples.Note(new EntityUid(i + 1), new Vector2(i, -5), now);
    }
}
