using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenDreamClient.Rendering.View3D;
using Robust.Shared.Maths;

namespace Content.Tests;

/// <summary>
/// How deep the 3D view's water is and how far it is to its shore
/// </summary>
[TestFixture]
public sealed class View3DWaterTests {
    private const float Diagonal = 1.41421356f;

    [Test]
    public void FindsHowFarLandIs() {
        // A pond with an island in its corner, up to the edges of what's known on the right
        const string map = """
                           .......
                           .######
                           .######
                           .###.##
                           .######
                           .######
                           """;
        var isWater = map.Replace("\r", "").Replace("\n", "").Select(tile => tile == '#').ToArray();
        var distances = new float[isWater.Length];
        WaterField.FindDistances(isWater, distances, width: 7, most: 2);

        Assert.Multiple(() => {
            Assert.That(At(0, 0), Is.Zero, "Land");
            Assert.That(At(4, 3), Is.Zero, "The island");
            Assert.That(At(1, 5), Is.EqualTo(0.5f), "The shore is halfway to the land beside it");
            Assert.That(At(5, 3), Is.EqualTo(0.5f), "Right of the island");
            Assert.That(At(3, 3), Is.EqualTo(0.5f), "Left of the island");
            Assert.That(At(5, 4), Is.EqualTo(Diagonal - 0.5f).Within(0.001f), "Diagonally from the island");
            Assert.That(At(2, 5), Is.EqualTo(1.5f), "Two tiles from the left");
            Assert.That(At(6, 5), Is.EqualTo(2), "What's outside isn't land");
        });
        return;

        float At(int x, int y) => distances[y * 7 + x];
    }

    [Test]
    public void NothingIsFurtherThanTheMost() {
        var isWater = Enumerable.Repeat(true, 100).ToArray();
        var distances = new float[isWater.Length];
        WaterField.FindDistances(isWater, distances, width: 10, most: 4);

        Assert.That(distances, Is.All.EqualTo(4));
    }

    [TestCase(-0.5f, 0, Description = "The middle of land")]
    [TestCase(0, 0.5f, Description = "The shore")]
    [TestCase(0.5f, 1, Description = "The middle of the tile beside it")]
    [TestCase(1.5f, 1)]
    public void GetsDeeperSmoothlyFromTheShore(float x, float expected) {
        Assert.That(DepthAt(x), Is.EqualTo(expected).Within(0.0001f));
    }

    [Test]
    public void DepthHasNoSteps() {
        for (var x = -1f; x < 1; x += 0.01f)
            Assert.That(DepthAt(x + 0.01f) - DepthAt(x), Is.InRange(0, 0.02f), $"From {x}");
    }

    /// <summary>Land left of 0, and water that's 1 deep right of it</summary>
    private static float DepthAt(float x) {
        return WaterField.Interpolate(new Vector2(x, 3.7f), tile => tile.X < 0 ? 0 : 1);
    }
}
