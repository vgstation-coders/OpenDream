using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamShared.Dream;
using Robust.Shared.Maths;

namespace Content.Tests;

/// <summary>
/// What a sprite gets of its plane master when it's drawn somewhere else than on its plane
/// </summary>
[TestFixture]
public sealed class PlaneColorTests {
    private static readonly ColorMatrix AlphaToBlue = new(1, 0, 0, 0, 0, 0.5f, 0, 0, 0, 0, 1, 0, 0, 0, 0.2f, 1, 0, 0, 0, 0);

    [Test]
    public void PlainColorIsMultiplied() {
        var sprite = new RendererMetaData { ColorToApply = new Color(1f, 0.5f, 1f), AlphaToApply = 0.5f };

        new PlaneColor(new RendererMetaData { ColorToApply = new Color(0.2f, 1f, 0.5f), AlphaToApply = 0.5f }).ApplyTo(sprite);
        Assert.That(sprite.ColorToApply, Is.EqualTo(new Color(0.2f, 0.5f, 0.5f)));
        Assert.That(sprite.AlphaToApply, Is.EqualTo(0.25f));
        Assert.That(sprite.PlaneColor, Is.Null);
    }

    /// <summary>
    /// The master's alpha comes out of the matrix, and what the matrix makes of the alpha stays the same
    /// </summary>
    [Test]
    public void AlphaIsTakenOutOfMatrix() {
        var sprite = new RendererMetaData();
        var faded = ColorMatrix.WithColor(AlphaToBlue, Color.White); // As client.color is added to a plane master at half its alpha
        faded.SetRow(3, 0, 0, 0.1f, 0.5f);

        new PlaneColor(new RendererMetaData { ColorMatrixToApply = faded }).ApplyTo(sprite);
        Assert.That(sprite.AlphaToApply, Is.EqualTo(0.5f));
        Assert.That(sprite.PlaneColor!.Matrix.GetValues(), Is.EqualTo(AlphaToBlue.GetValues()).Within(0.0001f));
    }

    /// <summary>
    /// A sprite's client.color matrix comes before its plane master's color, so that can't go into the sprite's own color
    /// </summary>
    [Test]
    public void GoesAfterClientColor() {
        var sprite = new RendererMetaData { ClientColor = new ClientColorMatrix(AlphaToBlue) };

        new PlaneColor(new RendererMetaData { ColorToApply = new Color(0.5f, 1f, 1f) }).ApplyTo(sprite);
        Assert.That(sprite.ColorToApply, Is.EqualTo(Color.White));
        Assert.That(sprite.PlaneColor!.Matrix.c11, Is.EqualTo(0.5f));
    }

    /// <summary>
    /// What's behind a BLEND_MULTIPLY sprite has the plane's color already
    /// </summary>
    [Test]
    public void MultiplyingSpriteKeepsItsColor() {
        var sprite = new RendererMetaData { BlendMode = BlendMode.Multiply };

        new PlaneColor(new RendererMetaData { ColorToApply = new Color(0.5f, 1f, 1f), AlphaToApply = 0.5f }).ApplyTo(sprite);
        Assert.That(sprite.ColorToApply, Is.EqualTo(Color.White));
        Assert.That(sprite.AlphaToApply, Is.EqualTo(0.5f));
    }
}
