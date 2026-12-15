using System.IO;
using OpenDreamPackaging;
using OpenDreamShared.Resources;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenDreamRuntime.Resources;

public sealed class IconResource : DreamResource {
    // From ClientData, so a GIF or JPEG reads as the same DMI here as on clients
    public Image<Rgba32> Texture => _texture ??= Image.Load<Rgba32>(ClientData!);
    public DMIParser.ParsedDMIDescription DMI => _dmi ??= DMIParser.ParseDMI(new MemoryStream(ClientData!));

    /// <summary>
    /// A GIF or JPEG reaches clients as the DMI it converts to, which is all they can decode
    /// </summary>
    public override byte[]? ClientData {
        get {
            var data = ResourceData;
            if (data == null || !OtherIconFormats.IsGifOrJpeg(data))
                return data;

            if (_convertedFrom != data) { // Converted again if the file is reloaded
                _converted = OtherIconFormats.ConvertToDmi(data);
                _convertedFrom = data;
            }

            return _converted;
        }
    }

    private Image<Rgba32>? _texture;
    private DMIParser.ParsedDMIDescription? _dmi;
    private byte[]? _converted, _convertedFrom;

    public IconResource(int id, string? filePath, string? resourcePath) : base(id, filePath, resourcePath) { }

    public IconResource(int id, byte[] data) : base(id, data) { }

    public IconResource(int id, byte[] data, Image<Rgba32> texture, DMIParser.ParsedDMIDescription dmi) :
        base(id, data) {
        _texture = texture;
        _dmi = dmi;
    }
}
