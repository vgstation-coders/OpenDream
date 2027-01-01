using System.Numerics;
using NUnit.Framework;
using OpenDreamClient.Rendering;

namespace Content.Tests;

/// <summary>
/// The clouds whose shadows opendream_weather() puts on the ground
/// </summary>
[TestFixture]
public sealed class CloudShapesTests {
    private static readonly CloudShapes Shapes = new();

    [TestCase(0.25f)]
    [TestCase(0.5f)]
    [TestCase(0.57f)]
    [TestCase(0.8f)]
    public void CoverAsMuchOfTheSkyAsAskedFor(float clouds) {
        const int points = 300;
        var atEdge = CloudShapes.MostShade(clouds) * (1 - CloudShapes.Thinning(clouds));
        var covered = 0;

        for (var y = 0; y < points; y++) {
            for (var x = 0; x < points; x++) {
                if (Shapes.Shade(new Vector2(x, y) * CloudShapes.Repeat / points, Vector2.Zero, clouds) > atEdge / 2)
                    covered++;
            }
        }

        Assert.That(covered / (float)(points * points), Is.EqualTo(clouds).Within(0.02f));
    }

    [Test]
    public void HaveNoShapesInAFullSky() {
        var shade = Shapes.Shade(Vector2.Zero, Vector2.Zero, 1);

        Assert.That(shade, Is.GreaterThan(0.2f));
        for (var i = 0; i < 100; i++)
            Assert.That(Shapes.Shade(new Vector2(i * 0.97f, i * 1.31f), Vector2.Zero, 1), Is.EqualTo(shade).Within(0.001f));
    }

    [TestCase(0.4f)]
    [TestCase(0.65f)]
    public void MoveWithTheirDrift(float clouds) {
        var drift = new Vector2(3.5f, -7.25f);
        var seen = 0;

        for (var i = 0; i < 100; i++) {
            var position = new Vector2(i * 0.47f, i * 1.31f);
            var shade = Shapes.Shade(position, Vector2.Zero, clouds);

            seen += shade > 0 ? 1 : 0;
            Assert.That(Shapes.Shade(position + drift, drift, clouds), Is.EqualTo(shade).Within(0.001f));
            Assert.That(Shapes.Shade(position, new Vector2(CloudShapes.Repeat), clouds), Is.EqualTo(shade).Within(0.001f));
        }

        Assert.That(seen, Is.InRange(10, 90), "It has to be a sky with some clouds");
    }
}
