using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Png.Chunks;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenDreamPackaging;

/// <summary>
/// GIF and JPEG files, which BYOND also takes as icons (vgstation13's lobby splash screens are mostly GIFs).<br/>
/// Clients only ever get the DMI the server converts one to. Their sandbox doesn't allow the ImageSharp calls that
/// read a GIF's frames, so this can't be in OpenDreamShared, which clients load.
/// </summary>
public static class OtherIconFormats {
    /// <summary>
    /// The extensions of the files the server loads as icons
    /// </summary>
    private static readonly string[] IconExtensions = [".dmi", ".png", ".bmp", ".gif", ".jpg", ".jpeg"];

    private static readonly PngEncoder PngEncoder = new() { TextCompressionThreshold = 0 }; // Always encode the description in a zTXt chunk

    public static bool IsGifOrJpeg(ReadOnlySpan<byte> data) {
        return data is [(byte)'G', (byte)'I', (byte)'F', (byte)'8', ..] or [0xFF, 0xD8, 0xFF, ..];
    }

    /// <summary>
    /// Converts a GIF or JPEG to a DMI: one unnamed state facing south, with a frame for each of the GIF's frames.<br/>
    /// The frames are laid out in a grid as near square as it gets, so long GIFs still fit in a texture.
    /// </summary>
    /// <param name="data">The GIF or JPEG file</param>
    /// <returns>The DMI file, a PNG with the description in it</returns>
    public static byte[] ConvertToDmi(byte[] data) {
        using var image = Image.Load<Rgba32>(data);
        var width = image.Width;
        var height = image.Height;
        var frameCount = image.Frames.Count;
        var columns = (int)Math.Ceiling(Math.Sqrt(frameCount));
        var rows = (frameCount + columns - 1) / columns;

        using var sheet = new Image<Rgba32>(columns * width, rows * height);
        var pixels = new Rgba32[width * height];
        var delays = new string[frameCount];

        for (int i = 0; i < frameCount; i++) {
            var left = (i % columns) * width;
            var top = (i / columns) * height;

            image.Frames[i].CopyPixelDataTo(pixels);
            sheet.ProcessPixelRows(accessor => {
                for (int y = 0; y < height; y++)
                    pixels.AsSpan(y * width, width).CopyTo(accessor.GetRowSpan(top + y).Slice(left, width));
            });

            // In hundredths of a second, and a DMI's are in tenths. Like browsers, take none (or one) as a tenth.
            var delay = image.Frames[i].Metadata.GetGifMetadata().FrameDelay;
            if (delay <= 1)
                delay = 10;

            delays[i] = (delay / 10.0).ToString(CultureInfo.InvariantCulture);
        }

        var description = new StringBuilder();
        description.Append("# BEGIN DMI\nversion = 4.0\n");
        description.Append($"\twidth = {width}\n\theight = {height}\n");
        description.Append($"state = \"\"\n\tdirs = 1\n\tframes = {frameCount}\n\tdelay = {string.Join(',', delays)}\n");
        description.Append("# END DMI\n");

        sheet.Metadata.GetPngMetadata().TextData.Add(new PngTextData("Description", description.ToString(), string.Empty, string.Empty));
        using var dmiStream = new MemoryStream();
        sheet.SaveAsPng(dmiStream, PngEncoder);

        // ToArray(), not GetBuffer(): the buffer runs on past the PNG
        return dmiStream.ToArray();
    }

    /// <summary>
    /// Converts an icon file on disk to the DMI clients get, if it's a GIF or JPEG
    /// </summary>
    /// <param name="path">The file</param>
    /// <param name="dmi">The DMI it converts to</param>
    /// <returns>False if the file isn't an icon that needs converting, or it couldn't be decoded</returns>
    public static bool TryConvertFile(string path, [NotNullWhen(true)] out byte[]? dmi) {
        dmi = null;
        if (!IconExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()) || !File.Exists(path))
            return false;

        Span<byte> header = stackalloc byte[4];
        using (var file = File.OpenRead(path)) {
            if (file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length || !IsGifOrJpeg(header))
                return false;
        }

        try {
            dmi = ConvertToDmi(File.ReadAllBytes(path));
            return true;
        } catch (Exception) {
            return false; // Leave it as it is. The server will fail to load it as an icon too.
        }
    }
}
