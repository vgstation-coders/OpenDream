using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamShared.Dream;
using Robust.Shared.Maths;

namespace Content.Tests;

[TestFixture]
public sealed class ClientColorMatrixTests {
    private static readonly ColorMatrix Double = new(2, 0, 0, 0, 0, 2, 0, 0, 0, 0, 2, 0, 0, 0, 0, 1, 0.1f, 0, 0, 0);

    /// <summary>
    /// A sprite's own matrix goes first, then its color, then client.color. Nothing's clamped in between.
    /// </summary>
    [Test]
    public void OwnColorsGoFirst() {
        var swapAndHalve = new ColorMatrix(0, 0.5f, 0, 0, 0.5f, 0, 0, 0, 0, 0, 0.5f, 0, 0, 0, 0, 1, 0, 0, 0.2f, 0);
        var color = new Color(0.5f, 1f, 1f, 0.25f);

        AssertMatrix(new ClientColorMatrix(swapAndHalve).AddTo(Double, ref color),
            new ColorMatrix(0, 0.5f, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0.025f, 0.2f, 0));
        Assert.That(color, Is.EqualTo(Color.White.WithAlpha(0.25f)), "The alpha is left to draw with");
    }

    [Test]
    public void AlphaThatTurnsIntoColor() {
        var alphaToGreen = new ColorMatrix(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0.5f, 0, 1, 0, 0, 0, 0);
        var color = new Color(1f, 0.5f, 1f, 0.5f);

        AssertMatrix(new ClientColorMatrix(alphaToGreen).AddTo(ColorMatrix.Identity, ref color),
            new ColorMatrix(1, 0, 0, 0, 0, 0.5f, 0, 0, 0, 0, 1, 0, 0, 0.25f, 0, 0.5f, 0, 0, 0, 0));
        Assert.That(color, Is.EqualTo(Color.White));
    }

    [Test]
    public void LightStaysInRange() {
        Assert.That(new ClientColorMatrix(Double).Apply(new Color(0.75f, 0.25f, 0f)), Is.EqualTo(new Color(1f, 0.5f, 0f)));
    }

    private static void AssertMatrix(ColorMatrix actual, ColorMatrix expected) {
        Assert.That(actual.GetValues(), Is.EqualTo(expected.GetValues()).Within(0.0001f));
    }
}
