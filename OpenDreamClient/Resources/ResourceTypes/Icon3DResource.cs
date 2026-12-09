using System.IO;
using OpenDreamShared.Dream;
using OpenDreamShared.Resources;
using Robust.Client.Graphics;
using Robust.Client.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenDreamClient.Resources.ResourceTypes;

/// <summary>
/// A side of a 3D icon's box
/// </summary>
public enum Icon3DFace : byte {
    Front,
    Back,
    Left,
    Right,

    /// <summary>Both sides, for those without a left or right of their own</summary>
    Side,
    Top
}

/// <summary>
/// An icon's 3D textures, for the 3D view (opendream.view3d): the ".3d.dmi" file beside a ".dmi". BYOND never loads it.
/// </summary>
/// <remarks>
/// Each state is an icon state of the ".dmi" and a face, separated by a space: "vending front", "vending side",
/// "vending top". An atom whose icon state has any face here is drawn as a box with those faces. The top's opaque
/// pixels give the box's footprint, and the front's give its height, at the map's icon size per tile. Without a top,
/// the front's width and a side's depth make the footprint. "side" stands in for a missing left (mirrored) or right.
/// </remarks>
public sealed class Icon3DResource : DreamResource {
    /// <summary>
    /// One face's texture
    /// </summary>
    public sealed class Face(AtlasTexture[] frames, TimeSpan[] delays, TimeSpan duration, UIBox2i? opaque) {
        public readonly AtlasTexture[] Frames = frames;
        public readonly TimeSpan[] Delays = delays;
        public readonly TimeSpan Duration = duration;

        /// <summary>
        /// The pixels that aren't fully transparent in its first frame, from its top-left; null if there are none
        /// </summary>
        public readonly UIBox2i? Opaque = opaque;

        /// <summary>
        /// The frame to show at a time, looping
        /// </summary>
        public AtlasTexture GetFrame(TimeSpan time) {
            if (Frames.Length == 1 || Duration <= TimeSpan.Zero)
                return Frames[0];

            var into = new TimeSpan(time.Ticks % Duration.Ticks);
            for (var i = 0; i < Frames.Length; i++) {
                if (into < Delays[i])
                    return Frames[i];

                into -= Delays[i];
            }

            return Frames[^1];
        }
    }

    /// <summary>
    /// The size of each texture, in pixels
    /// </summary>
    public Vector2i IconSize { get; private set; }

    private readonly Dictionary<(string IconState, Icon3DFace Face), Face> _faces = new();
    private readonly HashSet<string> _iconStates = new();

    public Icon3DResource(int id, byte[] data) : base(id, data) {
        Load();
    }

    public override void UpdateData(byte[] data) {
        base.UpdateData(data);
        Load();
    }

    /// <summary>
    /// Whether this has any faces for an icon state
    /// </summary>
    public bool HasIconState(string? iconState) {
        return _iconStates.Contains(iconState ?? string.Empty);
    }

    public Face? GetFace(string? iconState, Icon3DFace face) {
        return _faces.GetValueOrDefault((iconState ?? string.Empty, face));
    }

    private void Load() {
        _faces.Clear();
        _iconStates.Clear();

        using var stream = new MemoryStream(Data);
        var description = DMIParser.ParseDMI(stream);
        stream.Seek(0, SeekOrigin.Begin);

        using var image = Image.Load<Rgba32>(stream);
        var texture = IoCManager.Resolve<IClyde>().LoadTextureFromImage(image, name: $"3D Icon #{Id}");
        var width = description.Width;
        var height = description.Height;
        IconSize = new Vector2i(width, height);

        foreach (var state in description.States.Values) {
            var split = state.Name.LastIndexOf(' ');
            var iconState = split == -1 ? string.Empty : state.Name[..split];
            if (!TryParseFace(split == -1 ? state.Name : state.Name[(split + 1)..], out var face))
                continue;

            var parsedFrames = state.GetFrames(AtomDirection.South);
            if (parsedFrames.Length == 0)
                continue;

            var frames = new AtlasTexture[parsedFrames.Length];
            var delays = new TimeSpan[parsedFrames.Length];
            var duration = TimeSpan.Zero;
            for (var i = 0; i < parsedFrames.Length; i++) {
                var frame = parsedFrames[i];

                frames[i] = new AtlasTexture(texture, new UIBox2(frame.X, frame.Y, frame.X + width, frame.Y + height));
                delays[i] = frame.Delay;
                duration += frame.Delay;
            }

            var opaque = FindOpaquePixels(image, parsedFrames[0].X, parsedFrames[0].Y, width, height);
            _faces[(iconState, face)] = new Face(frames, delays, duration, opaque);
            _iconStates.Add(iconState);
        }
    }

    private static bool TryParseFace(string name, out Icon3DFace face) {
        switch (name.ToLowerInvariant()) {
            case "front": face = Icon3DFace.Front; return true;
            case "back": face = Icon3DFace.Back; return true;
            case "left": face = Icon3DFace.Left; return true;
            case "right": face = Icon3DFace.Right; return true;
            case "side": face = Icon3DFace.Side; return true;
            case "top": face = Icon3DFace.Top; return true;
            default: face = default; return false;
        }
    }

    /// <summary>
    /// The pixels of part of an image that aren't fully transparent, from that part's top-left; null if there are none
    /// </summary>
    internal static UIBox2i? FindOpaquePixels(Image<Rgba32> image, int x, int y, int width, int height) {
        var pixels = image.GetPixelSpan();
        int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;

        for (var row = 0; row < height; row++) {
            var start = (y + row) * image.Width + x;

            for (var column = 0; column < width; column++) {
                if (pixels[start + column].A == 0)
                    continue;

                left = Math.Min(left, column);
                right = Math.Max(right, column + 1);
                top = Math.Min(top, row);
                bottom = Math.Max(bottom, row + 1);
            }
        }

        return left == int.MaxValue ? null : new UIBox2i(left, top, right, bottom);
    }
}
