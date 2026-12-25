using System.Numerics;
using Moq;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Shared.Maths;

namespace Content.Tests;

/// <summary>
/// Drawing KEEP_TOGETHER groups once for as long as they look the same (<see cref="KeepTogetherCache"/>)
/// </summary>
[TestFixture]
public sealed class KeepTogetherCacheTests {
    private static readonly Vector2i Size = new(32, 32);

    private readonly Texture _frame = new Mock<Texture>(Size).Object;
    private RenderTargetPool _pool = default!;
    private KeepTogetherCache _cache = default!;

    [SetUp]
    public void SetUp() {
        _pool = new RenderTargetPool(Mock.Of<IClyde>());
        _cache = new KeepTogetherCache(_pool);
    }

    [Test]
    public void GroupsThatLookTheSameShareOne() {
        var footprint = Sprite(Color.Red);
        var floor = Sprite(Color.White) with { BlendMode = BlendMode.InsertOverlay };
        Assert.That(Find(footprint, floor), Is.Null);

        var texture = AddTexture();

        Assert.That(Find(footprint, floor)?.Texture, Is.SameAs(texture));
        Assert.That(Find(floor, footprint), Is.Null, "Another order");
        Assert.That(Find(footprint), Is.Null, "Less in it");
        Assert.That(Find(footprint, floor with { Color = Color.Blue }), Is.Null, "Another color");
        Assert.That(Find(footprint, floor with { BlendMode = BlendMode.Overlay }), Is.Null, "Another blend mode");
        Assert.That(Find(footprint, floor with { Position = new Vector2i(256, 0) }), Is.Null, "Another position");
        Assert.That(Find(footprint, floor with { Transform = Matrix3x2.CreateScale(2) }), Is.Null, "Another transform");
        Assert.That(Find(footprint, floor with { Frame = new Mock<Texture>(Size).Object }), Is.Null, "Another icon state");

        _cache.Contents.Start(Size * 2);
        _cache.Contents.Add(footprint);
        _cache.Contents.Add(floor);
        Assert.That(_cache.Find(), Is.Null, "Another size");
    }

    [Test]
    public void GroupsAreKeptWhileTheyAreDrawn() {
        var sprite = Sprite(Color.Red);
        Find(sprite);

        var texture = AddTexture();

        for (var frame = 0; frame < 3; frame++) {
            _cache.EndFrame();
            Assert.That(Find(sprite)?.Texture, Is.SameAs(texture));
        }

        _cache.EndFrame();
        Assert.That(_pool.Rent(Size), Is.Not.SameAs(texture), "Still used by the last frame");
        _cache.EndFrame();
        Assert.That(Find(sprite), Is.Null);
        Assert.That(_pool.Rent(Size), Is.SameAs(texture));
    }

    private KeepTogetherCache.Sprite Sprite(Color color) {
        return new(_frame, Vector2i.Zero, Matrix3x2.Identity, color, BlendMode.Default);
    }

    private KeepTogetherCache.Group? Find(params KeepTogetherCache.Sprite[] sprites) {
        _cache.Contents.Start(Size);
        foreach (var sprite in sprites)
            _cache.Contents.Add(sprite);

        return _cache.Find();
    }

    private IRenderTexture AddTexture() {
        var texture = Mock.Of<IRenderTexture>(target => target.Size == Size);

        _cache.Add(texture, new TextureLayers());
        return texture;
    }
}
