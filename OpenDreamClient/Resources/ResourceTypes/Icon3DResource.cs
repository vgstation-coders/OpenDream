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
/// pixels give the box's footprint, and the front's give how high it starts and ends, at the map's icon size per tile.
/// Without a top, the front's width and a side's depth make the footprint. "side" stands in for a missing left (mirrored)
/// or right. A number after the face is another box of the same model: "computer front2", "computer top2".
/// "bed rest" isn't a face: seen from in front, its lowest opaque row is how high up what's on a bed rests, and its opaque
/// columns are where along the bed. With more rows it's shelves: what's in its vis_contents and has 3D textures too goes on
/// the one at its pixel offset, with the icon's height split evenly between them. "shield fixed" isn't a face either: it keeps
/// a model without directions from being turned away from the wall it's against, for those that join the ones next to them.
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
        /// The frame to show at a time
        /// </summary>
        /// <param name="time">How long it's been playing</param>
        /// <param name="loop">Start over after the last frame, instead of staying on it</param>
        public AtlasTexture GetFrame(TimeSpan time, bool loop = true) {
            if (Frames.Length == 1 || Duration <= TimeSpan.Zero)
                return Frames[0];
            if (!loop && time >= Duration)
                return Frames[^1];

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
    /// One box of a model, in pixels. Its own coordinates are right (X), back (Y) and up from the front-left corner of the
    /// model's tile, as seen from in front of it.
    /// </summary>
    public sealed class Part(int number) {
        /// <summary>
        /// The number after its faces' names, 1 if there's none
        /// </summary>
        public readonly int Number = number;

        public Box2 Footprint { get; private set; }
        public float Bottom { get; private set; }
        public float Top { get; private set; }

        /// <summary>
        /// What of its front isn't behind another box of the model, seen from straight in front: right (X) and up (Y)
        /// </summary>
        public readonly List<Box2> FrontSeen = new();

        private readonly Face?[] _faces = new Face?[6];

        public Face? this[Icon3DFace face] {
            get => _faces[(int)face];
            set => _faces[(int)face] = value;
        }

        /// <summary>
        /// Works out the box from its faces' opaque pixels
        /// </summary>
        /// <param name="size">The size of each texture</param>
        public void Measure(Vector2i size) {
            var front = this[Icon3DFace.Front]?.Opaque;
            var right = (this[Icon3DFace.Right] ?? this[Icon3DFace.Side])?.Opaque;
            var left = this[Icon3DFace.Left]?.Opaque;
            var back = this[Icon3DFace.Back]?.Opaque;

            // The top's opaque pixels are the footprint, else the front's are its width and a side's its depth
            if (this[Icon3DFace.Top]?.Opaque is { } top) {
                Footprint = new Box2(top.Left, size.Y - top.Bottom, top.Right, size.Y - top.Top);
            } else {
                float x0 = 0, x1 = size.X, y0 = 0, y1 = Math.Min(size.X, size.Y);
                if (front is { } frontPixels)
                    (x0, x1) = (frontPixels.Left, frontPixels.Right);

                if (right is { } rightPixels)
                    (y0, y1) = (rightPixels.Left, rightPixels.Right);
                else if (left is { } leftPixels)
                    (y0, y1) = (size.X - leftPixels.Right, size.X - leftPixels.Left);

                Footprint = new Box2(x0, y0, x1, y1);
            }

            // As high as the front's opaque pixels, else a side's
            (Bottom, Top) = (front ?? right ?? left ?? back) is { } upright
                ? (size.Y - upright.Bottom, size.Y - upright.Top)
                : (0, size.Y);
        }

        /// <summary>
        /// Works out <see cref="FrontSeen"/>, once every box of the model is measured
        /// </summary>
        public void FindFrontSeen(List<Part> parts) {
            FrontSeen.Clear();
            FrontSeen.Add(new Box2(Footprint.Left, Bottom, Footprint.Right, Top));

            foreach (var other in parts) {
                if (other == this || other.Footprint.Bottom >= Footprint.Bottom)
                    continue;

                // What's left of each piece around the box in front of it
                for (var i = FrontSeen.Count - 1; i >= 0; i--) {
                    var piece = FrontSeen[i];
                    var low = Math.Max(piece.Bottom, other.Bottom);
                    var high = Math.Min(piece.Top, other.Top);
                    var left = Math.Max(piece.Left, other.Footprint.Left);
                    var right = Math.Min(piece.Right, other.Footprint.Right);
                    if (low >= high || left >= right)
                        continue;

                    FrontSeen.RemoveAt(i);
                    if (piece.Bottom < low)
                        FrontSeen.Add(new Box2(piece.Left, piece.Bottom, piece.Right, low));
                    if (piece.Top > high)
                        FrontSeen.Add(new Box2(piece.Left, high, piece.Right, piece.Top));
                    if (piece.Left < left)
                        FrontSeen.Add(new Box2(piece.Left, low, left, high));
                    if (piece.Right > right)
                        FrontSeen.Add(new Box2(right, low, piece.Right, high));
                }
            }
        }

        /// <summary>
        /// Whether this box could cover some of another that doesn't overlap it. It can't if the camera and the other box are
        /// both past one of its sides.
        /// </summary>
        /// <param name="other">The other box</param>
        /// <param name="camera">Where they're seen from, in the model's own coordinates</param>
        public bool CanCover(Part other, Vector3 camera) {
            return CanCover(other.Footprint, other.Bottom, other.Top, camera);
        }

        /// <inheritdoc cref="CanCover(Part,Vector3)"/>
        public bool CanCover(Box2 footprint, float bottom, float top, Vector3 camera) {
            return CanCover(Footprint, Bottom, Top, footprint, bottom, top, camera);
        }

        /// <inheritdoc cref="CanCover(Part,Vector3)"/>
        public static bool CanCover(Box2 footprint, float bottom, float top, Box2 other, float otherBottom, float otherTop,
            Vector3 camera) {
            return !IsPast(footprint.Left, footprint.Right, other.Left, other.Right, camera.X) &&
                   !IsPast(footprint.Bottom, footprint.Top, other.Bottom, other.Top, camera.Y) &&
                   !IsPast(bottom, top, otherBottom, otherTop, camera.Z);

            static bool IsPast(float low, float high, float otherLow, float otherHigh, float camera) {
                return (otherLow >= high && camera >= high) || (otherHigh <= low && camera <= low);
            }
        }

        /// <summary>
        /// Whether the line between two points goes through this box, in the model's own coordinates. Touching it doesn't count.
        /// </summary>
        public bool IsBetween(Vector3 from, Vector3 to) {
            float enter = 0, leave = 1;

            return Clip(Footprint.Left, Footprint.Right, from.X, to.X) &&
                   Clip(Footprint.Bottom, Footprint.Top, from.Y, to.Y) &&
                   Clip(Bottom, Top, from.Z, to.Z) && leave - enter > 0.0001f;

            bool Clip(float low, float high, float start, float end) {
                var step = end - start;
                if (step == 0)
                    return start > low && start < high;

                enter = Math.Max(enter, Math.Min((low - start) / step, (high - start) / step));
                leave = Math.Min(leave, Math.Max((low - start) / step, (high - start) / step));
                return enter < leave;
            }
        }
    }

    /// <summary>
    /// Where what's on a model rests, in pixels: how high up each of its levels is, lowest first, and from where to where
    /// along its front
    /// </summary>
    public readonly record struct Rest(float[] Levels, float Left, float Right) {
        public float Height => Levels[0];
    }

    /// <summary>
    /// The size of each texture, in pixels
    /// </summary>
    public Vector2i IconSize { get; private set; }

    private readonly Dictionary<string, List<Part>> _parts = new();
    private readonly Dictionary<string, Rest> _rests = new();
    private readonly HashSet<string> _fixed = new();

    public Icon3DResource(int id, byte[] data) : base(id, data) {
        Load();
    }

    public override void UpdateData(byte[] data) {
        base.UpdateData(data);
        Load();
    }

    /// <summary>
    /// The boxes that make an icon state, or null if it has no faces here
    /// </summary>
    public List<Part>? GetParts(string? iconState) {
        return _parts.GetValueOrDefault(iconState ?? string.Empty);
    }

    /// <summary>
    /// Where what's on an icon state rests, or null if nothing does
    /// </summary>
    public Rest? GetRest(string? iconState) {
        return _rests.TryGetValue(iconState ?? string.Empty, out var rest) ? rest : null;
    }

    /// <summary>
    /// Whether an icon state always faces south, rather than away from the wall it's against
    /// </summary>
    public bool IsFixed(string? iconState) {
        return _fixed.Contains(iconState ?? string.Empty);
    }

    private void Load() {
        _parts.Clear();
        _rests.Clear();
        _fixed.Clear();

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
            var faceName = split == -1 ? state.Name : state.Name[(split + 1)..];
            var parsedFrames = state.GetFrames(AtomDirection.South);
            if (parsedFrames.Length == 0)
                continue;

            if (faceName.Equals("rest", StringComparison.OrdinalIgnoreCase)) {
                var (x, y) = (parsedFrames[0].X, parsedFrames[0].Y);
                if (FindOpaquePixels(image, x, y, width, height) is { } rest) {
                    var levels = new List<float>();
                    for (var row = rest.Bottom - 1; row >= rest.Top; row--) {
                        if (IsOpaque(row) && (row + 1 == rest.Bottom || !IsOpaque(row + 1)))
                            levels.Add(height - row - 1);
                    }

                    _rests[iconState] = new Rest(levels.ToArray(), rest.Left, rest.Right);

                    bool IsOpaque(int row) => FindOpaquePixels(image, x, y + row, width, 1) != null;
                }

                continue;
            }

            if (faceName.Equals("fixed", StringComparison.OrdinalIgnoreCase)) {
                _fixed.Add(iconState);
                continue;
            }

            if (!TryParseFace(faceName, out var face, out var number))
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
            if (!_parts.TryGetValue(iconState, out var parts))
                _parts.Add(iconState, parts = new List<Part>());

            var part = parts.Find(part => part.Number == number);
            if (part == null) {
                part = new Part(number);
                parts.Add(part);
            }

            part[face] = new Face(frames, delays, duration, opaque);
        }

        foreach (var parts in _parts.Values) {
            parts.Sort((a, b) => a.Number.CompareTo(b.Number));
            foreach (var part in parts)
                part.Measure(IconSize);
            foreach (var part in parts)
                part.FindFrontSeen(parts);
        }
    }

    /// <summary>
    /// Reads a face's name and the number of the box it's on: "front" is the first box's, "front2" the second's
    /// </summary>
    private static bool TryParseFace(string name, out Icon3DFace face, out int number) {
        var letters = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');

        number = 1;
        face = default;
        if (letters.Length != name.Length && !int.TryParse(name[letters.Length..], out number))
            return false;

        switch (letters.ToLowerInvariant()) {
            case "front": face = Icon3DFace.Front; return true;
            case "back": face = Icon3DFace.Back; return true;
            case "left": face = Icon3DFace.Left; return true;
            case "right": face = Icon3DFace.Right; return true;
            case "side": face = Icon3DFace.Side; return true;
            case "top": face = Icon3DFace.Top; return true;
            default: return false;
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
