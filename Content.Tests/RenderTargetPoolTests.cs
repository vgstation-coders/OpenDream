using Moq;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.Maths;

namespace Content.Tests;

[TestFixture]
public sealed class RenderTargetPoolTests {
    [Test]
    public void UnusedRenderTargetsAreFreed() {
        var clyde = new Mock<IClyde>();
        clyde.Setup(c => c.CreateRenderTarget(It.IsAny<Vector2i>(), It.IsAny<RenderTargetFormatParameters>(), It.IsAny<TextureSampleParameters?>(), It.IsAny<string?>()))
            .Returns((Vector2i size, RenderTargetFormatParameters _, TextureSampleParameters? _, string? _) => Mock.Of<IRenderTexture>(target => target.Size == size));
        var pool = new RenderTargetPool(clyde.Object);

        var kept = pool.Rent((32, 32));
        var spare = pool.Rent((32, 32));
        var rented = pool.Rent((64, 64));
        var other = pool.Rent((96, 96));
        pool.Return(spare);
        pool.Return(kept);
        pool.Return(other);

        for (var frame = 0; frame < RenderTargetPool.MaxUnusedFrames * 2; frame++) {
            Assert.That(pool.Rent((32, 32)), Is.SameAs(kept));
            pool.ReturnAtEndOfFrame(kept);

            #pragma warning disable RA0002
            pool.HandleEndOfFrame();
            #pragma warning restore RA0002
        }

        Mock.Get(spare).Verify(target => target.Dispose(), Times.Once);
        Mock.Get(other).Verify(target => target.Dispose(), Times.Once);
        Mock.Get(kept).Verify(target => target.Dispose(), Times.Never, "Still used");
        Mock.Get(rented).Verify(target => target.Dispose(), Times.Never, "Not returned yet");
        Assert.That(pool.Rent((96, 96)), Is.Not.SameAs(other));
    }
}
