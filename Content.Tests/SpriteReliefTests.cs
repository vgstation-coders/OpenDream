using System;
using System.Linq;
using NUnit.Framework;
using OpenDreamClient.Rendering;
using OpenDreamShared.Dream;
using Robust.Shared.Maths;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests;

/// <summary>
/// The shapes that <see cref="SpriteRelief"/> gives pipes and cables, for the 3D view
/// </summary>
[TestFixture]
public sealed class SpriteReliefTests {
    private const int Size = 32;
    private static readonly Rgba32 Grey = new(100, 100, 100);

    // Both cross their whole tile: the pipe from north to south, the cable from west to east
    private static readonly Rgba32[] Pipe = MakeSprite(new UIBox2i(13, 0, 19, Size));
    private static readonly Rgba32[] Cable = MakeSprite(new UIBox2i(0, 15, Size, 17));

    [Test]
    public void PipesAreRound() {
        var thickness = SpriteRelief.FindThickness(Pipe, Size, false);

        for (var y = 0; y < Size; y++) { // All along it, as it goes on past the edges of its tile
            var across = thickness.Skip(y * Size).Take(Size).Select(height => (int)height).ToArray();

            Assert.That(across[..13].Concat(across[19..]), Is.All.Zero, $"row {y}");
            Assert.That(across[13..19], Is.EqualTo(new[] { 4, 5, 5, 5, 5, 4 }), $"row {y}");
        }
    }

    [Test]
    public void WidePipesAreHalfSunk() {
        var thickness = SpriteRelief.FindThickness(MakeSprite(new UIBox2i(8, 0, 24, Size)), Size, false);

        Assert.That(thickness.Max(), Is.EqualTo(SpriteRelief.MaxHeight));
        Assert.That(thickness[16 * Size + 8], Is.LessThan(SpriteRelief.MaxHeight / 2));
    }

    [Test]
    public void ValvesHaveAFlatTop() {
        var thickness = SpriteRelief.FindThickness(MakeSprite(new UIBox2i(13, 0, 19, Size), new UIBox2i(8, 8, 24, 24)), Size, true);

        for (var y = 9; y < 23; y++) {
            for (var x = 9; x < 23; x++)
                Assert.That(thickness[y * Size + x], Is.EqualTo(SpriteRelief.BoxHeight), $"{x},{y}");
        }

        Assert.That(thickness[2 * Size + 16], Is.EqualTo(5)); // The pipe into it
    }

    [Test]
    public void CablesGoOverPipes() {
        var pipe = Build(Pipe, new byte[Size * Size]);
        var cable = Build(Cable, pipe.Tops);

        Assert.Multiple(() => {
            Assert.That(cable.Tops[15 * Size + 2], Is.EqualTo(2));
            Assert.That(cable.Tops[15 * Size + 16], Is.EqualTo(pipe.Tops[15 * Size + 16] + 2));
            Assert.That(cable.Tops[5 * Size + 16], Is.EqualTo(pipe.Tops[5 * Size + 16])); // The pipe next to it
        });

        // No gaps where it climbs: every column reaches down to the top of the one next to it
        for (var x = 1; x < Size; x++) {
            var here = FindColumn(cable, x, 15);
            var next = FindColumn(cable, x - 1, 15);

            Assert.That(here.Bottom, Is.LessThan(next.Top), $"{x}");
            Assert.That(next.Bottom, Is.LessThan(here.Top), $"{x}");
        }
    }

    [Test]
    public void CablesRiseGradually() {
        var pipe = Build(Pipe, new byte[Size * Size]);
        var cable = Build(Cable, pipe.Tops);

        for (var x = 1; x < Size; x++)
            Assert.That(Math.Abs(cable.Tops[15 * Size + x] - cable.Tops[15 * Size + x - 1]), Is.LessThanOrEqualTo(1), $"{x}");

        // It's off the ground next to the pipe, with a shade on the ground under it
        Assert.Multiple(() => {
            Assert.That(FindColumn(cable, 11, 15).Bottom, Is.GreaterThan(1));
            Assert.That(cable.Shade[15 * Size + 11].A, Is.Not.Zero);
            Assert.That(cable.Shade[15 * Size + 16].A, Is.Zero); // On the pipe
            Assert.That(FindColumn(cable, 1, 15).Bottom, Is.Zero);
        });
    }

    [Test]
    public void CablesAreDownAtTheTilesEdge() {
        // Too near to the edge for all of the climb. The next tile's cable starts on the ground.
        var pipe = Build(MakeSprite(new UIBox2i(3, 0, 9, Size)), new byte[Size * Size]);
        var cable = Build(Cable, pipe.Tops);

        Assert.Multiple(() => {
            Assert.That(cable.Tops[15 * Size], Is.EqualTo(2));
            Assert.That(cable.Tops[15 * Size + 6], Is.EqualTo(7));
            Assert.That(cable.Tops[15 * Size + Size - 1], Is.EqualTo(2));
        });
    }

    [Test]
    public void CablesPartlyOnAPipeStayLevel() {
        var pipe = Build(MakeSprite(new UIBox2i(0, 10, Size, 16)), new byte[Size * Size]);
        var cable = Build(Cable, pipe.Tops); // One row of it is on the pipe, and one next to it

        for (var x = 0; x < Size; x++) {
            Assert.That(cable.Tops[15 * Size + x], Is.EqualTo(cable.Tops[15 * Size]), $"{x}");
            Assert.That(cable.Tops[16 * Size + x], Is.EqualTo(cable.Tops[15 * Size]), $"{x}");
        }
    }

    [Test]
    public void SpritesOfOneAtomDontPileUp() {
        var bare = new byte[Size * Size];
        var first = Build(Pipe, bare);
        var second = SpriteRelief.Build(Pipe, SpriteRelief.FindThickness(Pipe, Size, false), Size, Vector2i.Zero, bare,
            first.Tops, AtomDirection.None);

        Assert.That(second.Tops, Is.EqualTo(first.Tops));
    }

    [Test]
    public void PipesGoDownUnderFloors() {
        var pipe = Build(Pipe, new byte[Size * Size], AtomDirection.North);

        Assert.Multiple(() => {
            Assert.That(pipe.Tops[16], Is.LessThanOrEqualTo(2));
            Assert.That(pipe.Tops[16 * Size + 16], Is.EqualTo(5));
            Assert.That(pipe.Tops[31 * Size + 16], Is.EqualTo(5));
        });
        for (var y = 1; y < Size; y++)
            Assert.That(pipe.Tops[y * Size + 16], Is.GreaterThanOrEqualTo(pipe.Tops[(y - 1) * Size + 16]), $"row {y}");
    }

    [Test]
    public void TopsKeepTheSpritesColors() {
        var pipe = Build(Pipe, new byte[Size * Size]);

        for (var i = 0; i < Pipe.Length; i++) {
            if (Pipe[i].A == 0)
                Assert.That(pipe.Layers.Select(layer => layer[i].A), Is.All.Zero);
            else
                Assert.That(pipe.Layers[pipe.Tops[i] - 1][i], Is.EqualTo(Grey));
        }

        Assert.That(pipe.Layers[0][16 * Size + 13].R, Is.LessThan(Grey.R)); // Its side, down at the ground
    }

    [Test]
    public void OffsetSpritesAreMeasuredWhereTheyAre() {
        var thickness = SpriteRelief.FindThickness(Pipe, Size, false);
        var bare = new byte[Size * Size];
        var moved = SpriteRelief.Build(Pipe, thickness, Size, new Vector2i(16, 0), bare, bare, AtomDirection.None);

        Assert.That(moved.Tops[16 * Size + 16], Is.Zero);
        Assert.That(moved.Tops[16 * Size + 30], Is.EqualTo(5)); // The rest of it is past the tile's edge
    }

    [Test]
    public void EmptySpritesHaveNoLayers() {
        var empty = Build(new Rgba32[Size * Size], new byte[Size * Size]);

        Assert.That(empty.Layers, Is.Empty);
        Assert.That(empty.Tops, Is.All.Zero);
    }

    private static SpriteRelief.Stack Build(Rgba32[] sprite, byte[] under, AtomDirection dives = AtomDirection.None) {
        return SpriteRelief.Build(sprite, SpriteRelief.FindThickness(sprite, Size, false), Size, Vector2i.Zero, under, under, dives);
    }

    private static (int Bottom, int Top) FindColumn(SpriteRelief.Stack stack, int x, int y) {
        var filled = Enumerable.Range(0, stack.Layers.Length).Where(layer => stack.Layers[layer][y * Size + x].A != 0).ToArray();

        return (stack.Bottom + filled[0], stack.Bottom + filled[^1] + 1);
    }

    private static Rgba32[] MakeSprite(params UIBox2i[] filled) {
        var sprite = new Rgba32[Size * Size];
        for (var i = 0; i < sprite.Length; i++) {
            if (filled.Any(box => i % Size >= box.Left && i % Size < box.Right && i / Size >= box.Top && i / Size < box.Bottom))
                sprite[i] = Grey;
        }

        return sprite;
    }
}
