using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamShared.Dream;
using Robust.Shared.Maths;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests;

[TestFixture]
public sealed class SpriteJoinsTests {
    private static readonly HashSet<string> WallStates =
        Enumerable.Range(0, 16).Select(junction => $"metal{junction}").Append("shutter0").Append("shutter1").ToHashSet();

    [TestCase("metal0", "metal", 0)]
    [TestCase("metal7", "metal", 7)]
    [TestCase("metal15", "metal", 15)]
    public void SplitsJunctions(string iconState, string prefix, int junction) {
        Assert.That(SpriteJoins.TrySplitJunction(iconState, WallStates.Contains, out var foundPrefix, out var foundJunction));
        Assert.Multiple(() => {
            Assert.That(foundPrefix, Is.EqualTo(prefix));
            Assert.That(foundJunction, Is.EqualTo(junction));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("metal")]
    [TestCase("metal16", Description = "Past every direction at once")]
    [TestCase("shutter1", Description = "Its icon has no states for the other directions")]
    public void OtherStatesAreNotJunctions(string? iconState) {
        Assert.That(SpriteJoins.TrySplitJunction(iconState, WallStates.Contains, out _, out _), Is.False);
    }

    [TestCase(false, false, "metal0")]
    [TestCase(true, false, "metal8")]
    [TestCase(false, true, "metal4")]
    [TestCase(true, true, "metal12")]
    public void WallSidesOnlyJoinLeftAndRight(bool left, bool right, string expected) {
        Assert.That(SpriteJoins.WallSide("metal", left, right), Is.EqualTo(expected));
    }

    [TestCase("reinftable_middle", false, false, "reinftable", AtomDirection.South)]
    [TestCase("reinftable_dir2", true, false, "reinftable_1tileendtable", AtomDirection.West)]
    [TestCase("reinftable", false, true, "reinftable_1tileendtable", AtomDirection.East)]
    [TestCase("reinftable_1tilethick", true, true, "reinftable_1tilethick", AtomDirection.East)]
    public void TableSidesOnlyJoinLeftAndRight(string iconState, bool left, bool right, string expected, AtomDirection direction) {
        Assert.That(SpriteJoins.TableSide(iconState, left, right), Is.EqualTo((expected, direction)));
    }

    [Test]
    public void MeasuresRows() {
        var row = new Rgba32[] { new(10, 10, 10), new(20, 10, 0), new(0, 0, 0, 0), new(255, 255, 255) };

        // The change across the gap doesn't count
        Assert.That(SpriteJoins.MeasureRow(row), Is.EqualTo((3, 20, 30 + 30 + 765)));
    }

    [TestCase("", "", ExpectedResult = false, TestName = "On its own")]
    [TestCase("", "N", ExpectedResult = true, TestName = "A wall to the north")]
    [TestCase("", "NSE", ExpectedResult = true, TestName = "Between two walls, with one behind it")]
    [TestCase("", "NE", ExpectedResult = false, TestName = "In a corner")]
    [TestCase("E", "NS", ExpectedResult = false, TestName = "Beside another curtain, between walls")]
    [TestCase("S", "E", ExpectedResult = true, TestName = "At the end of a row, with a wall behind it")]
    public bool CurtainsRunAlongTheirRow(string curtains, string walls) {
        var tile = new Vector2i(5, 7);

        return SpriteJoins.RunsNorthSouth(tile, IsIn(curtains), IsIn(walls));

        Predicate<Vector2i> IsIn(string sides) => beside => sides.Contains((beside - tile) switch {
            { X: 0, Y: 1 } => 'N',
            { X: 0, Y: -1 } => 'S',
            { X: 1, Y: 0 } => 'E',
            _ => 'W'
        });
    }
}
