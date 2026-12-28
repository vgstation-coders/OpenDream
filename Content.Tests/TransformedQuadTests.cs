using System;
using System.Numerics;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using Robust.Client.Graphics;
using Robust.Shared.Maths;

namespace Content.Tests;

/// <summary>
/// Drawing turned and resized sprites where they belong, though the engine only has quads with their corners on whole pixels
/// (<see cref="TransformedQuad"/>)
/// </summary>
[TestFixture]
public sealed class TransformedQuadTests {
    private const int Size = 32;

    private static readonly Vector2i TargetSize = new(100, 100);

    [TestCase(0, 1, false)]
    [TestCase(90, 1, false)] // Such as someone lying down
    [TestCase(180, 2, false)]
    [TestCase(0, 0.5f, false)]
    [TestCase(1, 1, true)]
    [TestCase(45, 1, true)]
    [TestCase(0, 1.2f, true)]
    public void OnlyForWhatWouldBend(float degrees, float scale, bool expected) {
        Assert.That(TransformedQuad.IsNeeded(new Vector2(Size), Place(degrees, scale)), Is.EqualTo(expected));
    }

    [Test]
    public void ShowsEachPixelWhereItBelongs([Values(3.7f, 45, 100, 263)] float degrees, [Values(1, 1.2f)] float scale) {
        var matrix = Place(degrees, scale);
        var uv = new Box2(0.25f, 0.5f, 0.5f, 0.75f); // Part of an atlas
        var vertices = new DrawVertexUV2DColor[4];
        Assert.That(TransformedQuad.TryGetVertices(new Vector2(Size), matrix, uv, Color.White, vertices));

        // The engine leaves these where they are
        foreach (var vertex in vertices)
            Assert.That(ClickMap.Snap(vertex.Position), Is.EqualTo(vertex.Position));

        // Between the corners, everything changes evenly. That's enough to find any point of the sprite.
        Vector2 toRight = vertices[1].Position - vertices[0].Position, toTop = vertices[3].Position - vertices[0].Position;
        foreach (var inSprite in new Vector2[] { new(0, 0), new(1, 0), new(1, 1), new(0, 1), new(0.3f, 0.8f) }) {
            var position = Vector2.Transform(inSprite * Size, matrix) - vertices[0].Position;
            var right = position.X / toRight.X;
            var top = position.Y / toTop.Y;

            Assert.That(right, Is.InRange(-0.001f, 1.001f));
            Assert.That(top, Is.InRange(-0.001f, 1.001f));
            AssertNear(Between(vertices[0].UV2, vertices[1].UV2, vertices[3].UV2), inSprite);
            AssertNear(Between(vertices[0].UV, vertices[1].UV, vertices[3].UV), uv.BottomLeft + inSprite * uv.Size);

            Vector2 Between(Vector2 bottomLeft, Vector2 bottomRight, Vector2 topLeft) =>
                bottomLeft + (bottomRight - bottomLeft) * right + (topLeft - bottomLeft) * top;
        }

        static void AssertNear(Vector2 actual, Vector2 expected) => Assert.That((actual - expected).Length(), Is.LessThan(0.001f));
    }

    /// <summary>
    /// Resized to these, some pixels are right between two of the sprite's. In BYOND the outermost ones still show.
    /// </summary>
    [Test]
    public void ShowsTheOutermostPixels([Values(0.7f, 0.9f)] float scale) {
        var vertices = new DrawVertexUV2DColor[4];
        TransformedQuad.TryGetVertices(new Vector2(Size), Place(0, scale), new Box2(0, 0, 1, 1), Color.White, vertices);

        float left = vertices[0].Position.X, width = vertices[1].Position.X - left;
        float first = Size, last = 0;
        for (var x = 0.5f; x < width; x++) {
            var inSprite = MathHelper.Lerp(vertices[0].UV2.X, vertices[1].UV2.X, x / width);
            if (inSprite is < 0 or > 1) // sprite_edge.swsl
                continue;

            var pixel = MathHelper.Lerp(vertices[0].UV.X, vertices[1].UV.X, x / width) * Size;
            Assert.That(pixel, Is.InRange(0.001f, Size - 0.001f)); // Not the next icon's
            first = MathF.Min(first, MathF.Floor(pixel));
            last = MathF.Max(last, MathF.Floor(pixel));
        }

        Assert.That((first, last), Is.EqualTo((0f, Size - 1f)));
    }

    [Test]
    public void NothingIsLeftAtNoSize() {
        Assert.That(TransformedQuad.TryGetVertices(new Vector2(Size), Place(45, 0), new Box2(0, 0, 1, 1), Color.White,
            new DrawVertexUV2DColor[4]), Is.False);
    }

    /// <summary>
    /// A solar panel turns 5 degrees a second. The end of it that's 16 pixels from the middle then takes 0.7 seconds for each
    /// pixel, so its corners stand still most of the time.
    /// </summary>
    [Test]
    public void SlowTurnsAreSmooth() {
        var vertices = new DrawVertexUV2DColor[4];
        var last = Vector2.Zero;

        for (var degrees = 30f; degrees < 40; degrees += 0.1f) {
            TransformedQuad.TryGetVertices(new Vector2(Size), Place(degrees, 1), new Box2(0, 0, 1, 1), Color.White, vertices);

            // Which way the sprite's bottom goes from left to right
            Vector2 toRight = (vertices[1].UV2 - vertices[0].UV2) / (vertices[1].Position.X - vertices[0].Position.X) * Size;
            if (last != Vector2.Zero)
                Assert.That((toRight - last).Length(), Is.EqualTo(MathF.PI / 1800).Within(0.0002f), $"{degrees}");
            last = toRight;
        }
    }

    /// <summary>
    /// Clicks go where the sprite is drawn
    /// </summary>
    [Test]
    public void ClickMapHasTheSameCorners() {
        var map = new ClickMap();
        Vector2[] corners = { new(0.4f, 0.4f), new(4.4f, 0.4f), new(4.4f, 4.4f), new(0.4f, 4.4f) };
        Vector2[] uvs = { new(0, 0), new(1, 0), new(1, 1), new(0, 1) };
        var sprite = new RendererMetaData();

        map.AddQuad(corners, uvs, null, map.AddSprite(sprite), isTransformed: true);
        Assert.That(map.Find(new Vector2i(0, 0), false, new TextureMasks()), Is.SameAs(sprite));
        Assert.That(map.Find(new Vector2i(4, 4), false, new TextureMasks()), Is.Null);

        corners = [new(0.6f, 0.6f), new(4.6f, 0.6f), new(4.6f, 4.6f), new(0.6f, 4.6f)];
        map.Clear();
        map.AddQuad(corners, uvs, null, map.AddSprite(sprite), isTransformed: true);
        Assert.That(map.Find(new Vector2i(0, 0), false, new TextureMasks()), Is.Null);
        Assert.That(map.Find(new Vector2i(4, 4), false, new TextureMasks()), Is.SameAs(sprite));
    }

    /// <summary>Somewhere on a render target, turned clockwise and resized</summary>
    private static Matrix3x2 Place(float degrees, float scale) {
        var (sin, cos) = MathF.SinCos(MathHelper.DegreesToRadians(degrees));
        var transform = new Matrix3x2(cos * scale, -sin * scale, sin * scale, cos * scale, 0, 0);

        return DreamViewOverlay.CalculateDrawingMatrix(transform, new Vector2(20, 40), new Vector2i(Size, Size), TargetSize);
    }
}
