using System.Numerics;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using Robust.Shared.Timing;

namespace Content.Tests;

/// <summary>
/// The client's BYOND-style gliding math (see <see cref="AtomGlideSystem"/>)
/// </summary>
[TestFixture]
public sealed class GlideTests {
    private const int IconSize = 32;
    private const float Tolerance = 0.0001f;

    [Test]
    public void GlideSizeIsPixelsPerServerTick() {
        // 4 pixels a tick is an eighth of a tile per tick, whatever the client's frame rate
        var oneTick = AtomGlideSystem.StepGlide(Vector2.Zero, new(1, 0), 4, true, IconSize, 30, 1f / 30);
        Assert.That(oneTick.X, Is.EqualTo(0.125f).Within(Tolerance));

        var pos = Vector2.Zero;
        for (int i = 0; i < 10; i++)
            pos = AtomGlideSystem.StepGlide(pos, new(1, 0), 4, true, IconSize, 30, 1f / 300);
        Assert.That(pos.X, Is.EqualTo(0.125f).Within(Tolerance));

        // The same time at a 10 tick/second server covers a third as much
        var slowServer = AtomGlideSystem.StepGlide(Vector2.Zero, new(1, 0), 4, true, IconSize, 10, 1f / 30);
        Assert.That(slowServer.X, Is.EqualTo(0.125f / 3).Within(Tolerance));
    }

    [Test]
    public void GlideEndsExactlyOnTheTile() {
        var almost = AtomGlideSystem.StepGlide(new(0.95f, 2), new(1, 2), 8, true, IconSize, 30, 1f / 30);
        Assert.That(almost, Is.EqualTo(new Vector2(1, 2)));
    }

    [Test]
    public void LongGlideDiagonalsTakeAsLongAsCardinals() {
        // Half a cardinal glide's time
        var halfTime = 0.5f / (8f / IconSize * 30);

        var cardinal = AtomGlideSystem.StepGlide(Vector2.Zero, new(1, 0), 8, true, IconSize, 30, halfTime);
        var longDiagonal = AtomGlideSystem.StepGlide(Vector2.Zero, new(1, 1), 8, true, IconSize, 30, halfTime);
        var diagonal = AtomGlideSystem.StepGlide(Vector2.Zero, new(1, 1), 8, false, IconSize, 30, halfTime);

        Assert.That(cardinal.X, Is.EqualTo(0.5f).Within(Tolerance));
        Assert.That(longDiagonal.X, Is.EqualTo(0.5f).Within(Tolerance));
        Assert.That(longDiagonal.Y, Is.EqualTo(0.5f).Within(Tolerance));

        // Without LONG_GLIDE the glide covers half a tile along the straight line
        Assert.That(diagonal.Length(), Is.EqualTo(0.5f).Within(Tolerance));
        Assert.That(diagonal.X, Is.EqualTo(diagonal.Y).Within(Tolerance));
    }

    [Test]
    public void GlideMoreThanAStepBehindCatchesUp() {
        var oneTile = AtomGlideSystem.StepGlide(new(-1, 0), Vector2.Zero, 4, true, IconSize, 30, 0.01f);
        var twoTiles = AtomGlideSystem.StepGlide(new(-2, 0), Vector2.Zero, 4, true, IconSize, 30, 0.01f);

        Assert.That(twoTiles.X + 2, Is.EqualTo((oneTile.X + 1) * 2).Within(Tolerance));
    }

    [Test]
    public void OnlyMovesOfAStepOrLessGlide() {
        Assert.That(AtomGlideSystem.IsJump(new(1, 0)), Is.False);
        Assert.That(AtomGlideSystem.IsJump(new(0, -1)), Is.False);
        Assert.That(AtomGlideSystem.IsJump(new(-1, 1)), Is.False);
        Assert.That(AtomGlideSystem.IsJump(new(2, 0)), Is.True);
        Assert.That(AtomGlideSystem.IsJump(new(1, -3)), Is.True);
        Assert.That(AtomGlideSystem.IsJump(new(10, 10)), Is.True);
    }

    [Test]
    public void GlideLagIsCapped() {
        var capped = AtomGlideSystem.CapGlideOffset(new(-3.5f, 0.5f));

        Assert.That(capped.X, Is.EqualTo(-AtomGlideSystem.MaxGlideLag));
        Assert.That(capped.Y, Is.EqualTo(0.5f));
    }

    [Test]
    public void AutomaticGlideKeepsUpWithMovement() {
        var everyTick = AtomGlideSystem.CalculateAutoGlideSize(new(1, 0), true, IconSize, new GameTick(100), new GameTick(101));
        var everyTwoTicks = AtomGlideSystem.CalculateAutoGlideSize(new(0, -1), true, IconSize, new GameTick(100), new GameTick(102));
        var diagonal = AtomGlideSystem.CalculateAutoGlideSize(new(1, 1), true, IconSize, new GameTick(100), new GameTick(102));
        var slow = AtomGlideSystem.CalculateAutoGlideSize(new(1, 0), true, IconSize, new GameTick(100), new GameTick(120));
        var firstMove = AtomGlideSystem.CalculateAutoGlideSize(new(1, 0), true, IconSize, GameTick.Zero, new GameTick(5000));

        Assert.That(everyTick, Is.EqualTo(32f));
        Assert.That(everyTwoTicks, Is.EqualTo(16f));
        Assert.That(diagonal, Is.EqualTo(16f));
        Assert.That(slow, Is.EqualTo(AtomGlideSystem.MinAutoGlideSize)); // Never below 4 pixels a tick
        Assert.That(firstMove, Is.EqualTo(AtomGlideSystem.MinAutoGlideSize));
    }
}
