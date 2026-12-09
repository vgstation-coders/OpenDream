using System.Numerics;
using NUnit.Framework;
using OpenDreamClient.Interface.Controls;
using Robust.Shared.Maths;

namespace Content.Tests;

/// <summary>
/// Where anchored controls end up as their window resizes
/// </summary>
[TestFixture]
public sealed class ControlAnchorTests {
    private static readonly Vector2i TopLeft = new(0, 0);
    private static readonly Vector2i BottomRight = new(100, 100);

    [Test]
    public void DMFControlKeepsItsMarginsToTheWindowEdges() {
        // vgstation13's mainvsplit: 3px in from the sides of a 640x440 window, 24px clear of the bottom
        var (position, size) = ControlWindow.CalculateAnchoredLayout(new(3, 0), new(634, 416),
            TopLeft, BottomRight, anchorSpace: new(640, 440), windowSize: new(1280, 700));

        Assert.That(position, Is.EqualTo(new Vector2(3, 0)));
        Assert.That(size, Is.EqualTo(new Vector2(1274, 676)));
    }

    [Test]
    public void ControlWithOnlyAnchor1MovesButKeepsItsSize() {
        // vgstation13's OOC button, anchored to the bottom-right corner
        var (position, size) = ControlWindow.CalculateAnchoredLayout(new(440, 420), new(40, 20),
            BottomRight, null, anchorSpace: new(640, 440), windowSize: new(1280, 700));

        Assert.That(position, Is.EqualTo(new Vector2(1080, 680)));
        Assert.That(size, Is.Null);
    }

    [Test]
    public void SizeZeroWinsetKeepsReachingTheEdgeAfterAResize() {
        // vgstation13's info on-show winsets "rpanewindow.pos=0,30;size=0x0" in whatever size the pane is then.
        // It has to keep filling the pane below y=30 when the pane grows or shrinks afterwards.
        var winsetIn = new Vector2i(528, 672);

        foreach (var windowSize in new Vector2[] { new(528, 672), new(900, 1320), new(400, 500) }) {
            var (position, size) = ControlWindow.CalculateAnchoredLayout(new(0, 30), new(0, 0),
                TopLeft, BottomRight, winsetIn, windowSize);

            Assert.That(position, Is.EqualTo(new Vector2(0, 30)), $"position in a {windowSize} window");
            Assert.That(size, Is.EqualTo(windowSize - new Vector2(0, 30)), $"size in a {windowSize} window");
        }
    }

    [Test]
    public void WinsetControlKeepsItsMarginsFromWhenItWasWinset() {
        // pos=10,20;size=100x50 in a 200x100 window leaves 90px on the right and 30px below
        var (position, size) = ControlWindow.CalculateAnchoredLayout(new(10, 20), new(100, 50),
            TopLeft, BottomRight, anchorSpace: new(200, 100), windowSize: new(300, 200));

        Assert.That(position, Is.EqualTo(new Vector2(10, 20)));
        Assert.That(size, Is.EqualTo(new Vector2(200, 150)));
    }
}
