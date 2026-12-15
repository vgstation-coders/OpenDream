using System;
using System.IO;
using NUnit.Framework;
using OpenDreamPackaging;
using OpenDreamShared.Dream;
using OpenDreamShared.Resources;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Tests;

/// <summary>
/// GIFs and JPEGs used as icons, which BYOND takes as well as DMIs (vgstation13's lobby splash screens are mostly GIFs).
/// The server converts them to DMIs, and these read the result the way a client does.
/// </summary>
[TestFixture]
public sealed class OtherIconFormatsTests {
    private static readonly Rgba32[] FrameColors = [
        new(255, 0, 0), new(0, 255, 0), new(0, 0, 255), new(255, 255, 0), new(255, 0, 255)
    ];

    private static byte[] MakeGif(int width, int height, params int[] delays) {
        using var image = new Image<Rgba32>(width, height, FrameColors[0]);
        image.Frames.RootFrame.Metadata.GetGifMetadata().FrameDelay = delays[0];

        for (int i = 1; i < delays.Length; i++) {
            using var frame = new Image<Rgba32>(width, height, FrameColors[i]);
            frame.Frames.RootFrame.Metadata.GetGifMetadata().FrameDelay = delays[i];
            image.Frames.AddFrame(frame.Frames.RootFrame);
        }

        using var stream = new MemoryStream();
        image.SaveAsGif(stream);
        return stream.ToArray();
    }

    /// <summary>
    /// Converts an icon and reads it back as a client does (OpenDreamClient's DMIResource)
    /// </summary>
    private static (DMIParser.ParsedDMIDescription Description, Image<Rgba32> Image) ConvertAndRead(byte[] file) {
        Assert.That(OtherIconFormats.IsGifOrJpeg(file));

        var dmi = OtherIconFormats.ConvertToDmi(file);
        var description = DMIParser.ParseDMI(new MemoryStream(dmi));
        var image = Image.Load<Rgba32>(dmi);
        return (description, image);
    }

    [Test]
    public void AnimatedGifIsOneStateWithAFramePerGifFrame() {
        var (description, image) = ConvertAndRead(MakeGif(6, 4, 5, 20, 0, 1, 7));
        using var _ = image;

        Assert.That(description.Width, Is.EqualTo(6));
        Assert.That(description.Height, Is.EqualTo(4));
        Assert.That(description.States.Keys, Is.EquivalentTo(new[] { string.Empty }));

        var frames = description.States[string.Empty].GetFrames(AtomDirection.South);
        Assert.That(frames, Has.Length.EqualTo(5));

        // Laid out 3 across, 2 down, so the image stays near square
        Assert.That(image.Width, Is.EqualTo(18));
        Assert.That(image.Height, Is.EqualTo(8));

        var expectedDelays = new[] { 50, 200, 100, 100, 70 }; // None (or one hundredth) is taken as a tenth of a second
        Assert.Multiple(() => {
            for (int i = 0; i < frames.Length; i++) {
                Assert.That(frames[i].X, Is.EqualTo(i % 3 * 6), $"frame {i} X");
                Assert.That(frames[i].Y, Is.EqualTo(i / 3 * 4), $"frame {i} Y");
                Assert.That(frames[i].Delay, Is.EqualTo(TimeSpan.FromMilliseconds(expectedDelays[i])), $"frame {i} delay");
                Assert.That(image[frames[i].X, frames[i].Y], Is.EqualTo(FrameColors[i]), $"frame {i} top-left");
                Assert.That(image[frames[i].X + 5, frames[i].Y + 3], Is.EqualTo(FrameColors[i]), $"frame {i} bottom-right");
            }
        });
    }

    [Test]
    public void StillGifIsOneFrame() {
        var (description, image) = ConvertAndRead(MakeGif(5, 3, 0));
        using var _ = image;

        Assert.That(description.Width, Is.EqualTo(5));
        Assert.That(description.Height, Is.EqualTo(3));
        Assert.That(description.States[string.Empty].GetFrames(AtomDirection.South), Has.Length.EqualTo(1));
        Assert.That(image.Width, Is.EqualTo(5));
        Assert.That(image.Height, Is.EqualTo(3));
        Assert.That(image[4, 2], Is.EqualTo(FrameColors[0]));
    }

    [Test]
    public void JpegIsOneFrame() {
        using var source = new Image<Rgba32>(7, 9, FrameColors[1]);
        using var stream = new MemoryStream();
        source.SaveAsJpeg(stream);

        var (description, image) = ConvertAndRead(stream.ToArray());
        using var _ = image;

        Assert.That(description.Width, Is.EqualTo(7));
        Assert.That(description.Height, Is.EqualTo(9));
        Assert.That(description.States[string.Empty].GetFrames(AtomDirection.South), Has.Length.EqualTo(1));
        Assert.That(image.Width, Is.EqualTo(7));
        Assert.That(image.Height, Is.EqualTo(9));
    }

    [Test]
    public void PngIsNotConverted() {
        using var source = new Image<Rgba32>(2, 2, FrameColors[2]);
        using var stream = new MemoryStream();
        source.SaveAsPng(stream);

        Assert.That(OtherIconFormats.IsGifOrJpeg(stream.ToArray()), Is.False);
    }
}
