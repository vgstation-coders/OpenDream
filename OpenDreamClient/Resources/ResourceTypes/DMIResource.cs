using System.IO;
using OpenDreamShared.Dream;
using OpenDreamShared.Resources;
using Robust.Client.Graphics;
using Robust.Client.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OpenDreamClient.Resources.ResourceTypes;

public sealed class DMIResource : DreamResource {
    /// <summary>
    /// How many rows of pixels, up from the lowest one filled, count as what an icon state stands on
    /// </summary>
    private const int FootRows = 12;

    public Texture Texture;
    public Vector2i IconSize;
    public DMIParser.ParsedDMIDescription Description;

    private readonly Dictionary<string, State> _states;

    /// <summary>
    /// What <see cref="GetFrameShape"/> found for each frame that isn't empty, by its top-left corner in the image
    /// </summary>
    private Dictionary<Vector2i, FrameShape>? _frameShapes;

    private Texture? _textureWithoutBlack;
    private Rgba32[]? _pixels;

    /// <summary>
    /// Which pixels of the image are filled (half opaque or more), a bit each, row by row
    /// </summary>
    private ulong[] _filled = Array.Empty<ulong>();

    private int _imageWidth;

    /// <summary>
    /// The frames that fill only half their icon, cut along a diagonal (corner walls), by their top-left pixel in the
    /// image: the corner at the right angle of the half they fill
    /// </summary>
    private readonly Dictionary<Vector2i, AtomDirection> _halfFrames = new();

    /// <summary>
    /// <see cref="GetFilledPixels"/>'s answers so far, by the frame's top-left pixel in the image and the part asked for
    /// </summary>
    private readonly Dictionary<(Vector2i Frame, UIBox2i Part), UIBox2i?> _filledBoxes = new();

    public DMIResource(int id, byte[] data) : base(id, data) {
        _states = new Dictionary<string, State>();
        ProcessDMIData();
    }

    public override void UpdateData(byte[] data) {
        base.UpdateData(data);
        ProcessDMIData();
    }

    private void ProcessDMIData() {
        using Stream dmiStream = new MemoryStream(Data);
        DMIParser.ParsedDMIDescription description = DMIParser.ParseDMI(dmiStream);

        dmiStream.Seek(0, SeekOrigin.Begin);

        Image<Rgba32> image = Image.Load<Rgba32>(dmiStream);
        Texture = IoCManager.Resolve<IClyde>().LoadTextureFromImage(image, name: $"DMI Resource #{Id}");
        IconSize = new Vector2i(description.Width, description.Height);
        Description = description;
        _frameShapes = null;
        _textureWithoutBlack = null;
        _pixels = null;

        _states.Clear();
        foreach (DMIParser.ParsedDMIState parsedState in description.States.Values) {
            State state = new State(Texture, parsedState, description.Width, description.Height);

            _states.Add(parsedState.Name, state);
        }

        FindFilledPixels(image);
        _filledBoxes.Clear();
        _halfFrames.Clear();
        foreach (DMIParser.ParsedDMIState parsedState in description.States.Values) {
            foreach (DMIParser.ParsedDMIFrame[] parsedFrames in parsedState.Directions.Values) {
                foreach (DMIParser.ParsedDMIFrame frame in parsedFrames) {
                    if (FindHalf(frame.X, frame.Y, description.Width, description.Height) is { } corner)
                        _halfFrames[new Vector2i(frame.X, frame.Y)] = corner;
                }
            }
        }
    }

    public State? GetState(string? stateName) {
        if (stateName == null || !_states.ContainsKey(stateName))
            return _states.TryGetValue(string.Empty, out var state) ? state : null; // Default state, if one exists

        return _states[stateName];
    }

    /// <summary>
    /// Whether this has a state of exactly this name, without falling back to the default state
    /// </summary>
    public bool HasState(string stateName) {
        return _states.ContainsKey(stateName);
    }

    /// <summary>
    /// What's drawn in one of this icon's frames, or null if it's empty. Decodes the whole icon the first time, then
    /// remembers every frame.
    /// </summary>
    public FrameShape? GetFrameShape(AtlasTexture frame) {
        if (_frameShapes == null) {
            _frameShapes = new Dictionary<Vector2i, FrameShape>();

            using var dmiStream = new MemoryStream(Data);
            using var image = Image.Load<Rgba32>(dmiStream);
            foreach (var state in Description.States.Values) {
                foreach (var parsedFrames in state.Directions.Values) {
                    foreach (var parsedFrame in parsedFrames) {
                        if (FindFrameShape(image, parsedFrame.X, parsedFrame.Y, IconSize) is { } found)
                            _frameShapes[new Vector2i(parsedFrame.X, parsedFrame.Y)] = found;
                    }
                }
            }
        }

        var region = frame.SubRegion;
        return _frameShapes.TryGetValue(new Vector2i((int)region.Left, (int)region.Top), out var shape) ? shape : null;
    }

    private static FrameShape? FindFrameShape(Image<Rgba32> image, int x, int y, Vector2i size) {
        if (Icon3DResource.FindOpaquePixels(image, x, y, size.X, size.Y) is not { } bounds)
            return null;

        // Only panes have glass, and they're thin
        if (bounds.Width * bounds.Height * 2 > size.X * size.Y)
            return new FrameShape(bounds, null, 1f);

        var pixels = image.GetPixelSpan();
        var colors = new Dictionary<Rgba32, (int Count, Vector2i Pixel)>();
        var filled = 0;
        var seeThrough = false;
        for (var row = bounds.Top; row < bounds.Bottom; row++) {
            for (var column = bounds.Left; column < bounds.Right; column++) {
                var pixel = pixels[(y + row) * image.Width + x + column];
                if (pixel.A == 0)
                    continue;

                var count = colors.TryGetValue(pixel, out var found) ? found.Count : 0;
                colors[pixel] = (count + 1, count == 0 ? new Vector2i(column, row) : found.Pixel);
                filled++;
                seeThrough |= pixel.A < byte.MaxValue;
            }
        }

        if (!seeThrough)
            return new FrameShape(bounds, null, 1f);

        // The clearest color there's enough of to be the pane and not a highlight, or else the most common one
        (int Count, Vector2i Pixel, byte Alpha) glass = default, common = default;
        foreach (var (color, (count, pixel)) in colors) {
            if (count > common.Count)
                common = (count, pixel, color.A);
            if (count * 8 >= filled && color.A < byte.MaxValue && (glass.Count == 0 || color.A < glass.Alpha))
                glass = (count, pixel, color.A);
        }

        if (glass.Count == 0)
            glass = common;

        return new FrameShape(bounds, glass.Pixel, glass.Alpha / (float)byte.MaxValue);
    }

    /// <summary>
    /// This icon's texture with its black pixels made transparent, for what fills the gaps between its bars with black.
    /// Made the first time it's asked for.
    /// </summary>
    public Texture GetTextureWithoutBlack() {
        if (_textureWithoutBlack != null)
            return _textureWithoutBlack;

        using var dmiStream = new MemoryStream(Data);
        using var image = Image.Load<Rgba32>(dmiStream);
        foreach (ref var pixel in image.GetPixelSpan()) {
            if (pixel is { R: 0, G: 0, B: 0 })
                pixel.A = 0;
        }

        _textureWithoutBlack = IoCManager.Resolve<IClyde>().LoadTextureFromImage(image, name: $"DMI Resource #{Id} without black");
        return _textureWithoutBlack;
    }

    /// <summary>
    /// The pixels of one of this icon's frames, row by row from the top. Decodes the whole icon the first time, then keeps
    /// it.
    /// </summary>
    /// <param name="frame">The frame's top-left pixel in the image</param>
    public Rgba32[] GetPixels(Vector2i frame) {
        if (_pixels == null) {
            using var dmiStream = new MemoryStream(Data);
            using var image = Image.Load<Rgba32>(dmiStream);

            _pixels = image.GetPixelSpan().ToArray();
        }

        var pixels = new Rgba32[IconSize.X * IconSize.Y];
        for (var row = 0; row < IconSize.Y; row++)
            Array.Copy(_pixels, (frame.Y + row) * _imageWidth + frame.X, pixels, row * IconSize.X, IconSize.X);

        return pixels;
    }

    /// <summary>
    /// If an icon state's first frame in a direction fills only half its icon, cut along a diagonal (a corner wall), the
    /// corner at the right angle of that half
    /// </summary>
    public AtomDirection? GetHalfCorner(string? stateName, AtomDirection direction) {
        if (_halfFrames.Count == 0 || GetFrame(stateName, direction) is not { } frame)
            return null;

        return _halfFrames.TryGetValue(frame, out var corner) ? corner : null;
    }

    /// <summary>
    /// The box around the filled pixels in part of an icon state's first frame in a direction
    /// </summary>
    /// <param name="stateName">The icon state</param>
    /// <param name="direction">The direction</param>
    /// <param name="part">The part of the frame to look in, in pixels from its top-left</param>
    /// <returns>In pixels from the frame's top-left. Null if none of the part's pixels are filled.</returns>
    public UIBox2i? GetFilledPixels(string? stateName, AtomDirection direction, UIBox2i part) {
        if (GetFrame(stateName, direction) is not { } frame)
            return null;

        if (_filledBoxes.TryGetValue((frame, part), out var box))
            return box;

        int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
        for (var row = Math.Max(0, part.Top); row < Math.Min(IconSize.Y, part.Bottom); row++) {
            for (var column = Math.Max(0, part.Left); column < Math.Min(IconSize.X, part.Right); column++) {
                if (!IsFilled(frame.X + column, frame.Y + row))
                    continue;

                left = Math.Min(left, column);
                right = Math.Max(right, column + 1);
                top = Math.Min(top, row);
                bottom = Math.Max(bottom, row + 1);
            }
        }

        box = left == int.MaxValue ? null : new UIBox2i(left, top, right, bottom);
        _filledBoxes.Add((frame, part), box);
        return box;
    }

    /// <summary>
    /// The box around what an icon state's first frame in a direction stands on: the filled pixels near its bottom, in
    /// pixels from the frame's top-left. Null if it's empty.
    /// </summary>
    public UIBox2i? GetFootPixels(string? stateName, AtomDirection direction) {
        if (GetFilledPixels(stateName, direction, new UIBox2i(Vector2i.Zero, IconSize)) is not { } filled)
            return null;

        return GetFilledPixels(stateName, direction, new UIBox2i(0, Math.Max(0, filled.Bottom - FootRows), IconSize.X, filled.Bottom));
    }

    /// <summary>
    /// The top-left pixel, in the image, of the first frame drawn for an icon state in a direction
    /// </summary>
    private Vector2i? GetFrame(string? stateName, AtomDirection direction) {
        if (GetState(stateName)?.GetFrames(direction) is not { Length: > 0 } frames)
            return null;

        var region = frames[0].SubRegion;
        return new Vector2i((int)region.Left, (int)region.Top);
    }

    private bool IsFilled(int x, int y) {
        var pixel = y * _imageWidth + x;
        if (x >= _imageWidth || pixel >> 6 >= _filled.Length) // A frame the image doesn't have room for
            return false;

        return (_filled[pixel >> 6] & (1UL << (pixel & 63))) != 0;
    }

    private void FindFilledPixels(Image<Rgba32> image) {
        var pixels = image.GetPixelSpan();

        _imageWidth = image.Width;
        _filled = new ulong[(pixels.Length + 63) / 64];
        for (var i = 0; i < pixels.Length; i++) {
            if (pixels[i].A >= 128)
                _filled[i >> 6] |= 1UL << (i & 63);
        }
    }

    /// <summary>
    /// Whether a frame fills just the half of its icon on one side of a diagonal, and which: the corner at that half's
    /// right angle
    /// </summary>
    private AtomDirection? FindHalf(int x, int y, int width, int height) {
        // The middles of the four triangles the diagonals make: a half fills two of them next to each other
        var top = IsFilled(x + width / 2, y + height / 6);
        var bottom = IsFilled(x + width / 2, y + height - 1 - height / 6);
        var left = IsFilled(x + width / 6, y + height / 2);
        var right = IsFilled(x + width - 1 - width / 6, y + height / 2);
        AtomDirection corner;
        if (top && right && !bottom && !left)
            corner = AtomDirection.Northeast;
        else if (right && bottom && !left && !top)
            corner = AtomDirection.Southeast;
        else if (bottom && left && !top && !right)
            corner = AtomDirection.Southwest;
        else if (left && top && !right && !bottom)
            corner = AtomDirection.Northwest;
        else
            return null;

        // All of that half has to be filled, and none of the other, apart from within 2 pixels of the diagonal
        var length = MathF.Sqrt(width * width + height * height);
        for (var row = 0; row < height; row++) {
            for (var column = 0; column < width; column++) {
                float across = (column + 0.5f) * height, down = (row + 0.5f) * width;
                var inHalf = corner switch { // How far this is into the half, in pixels
                    AtomDirection.Northeast => across - down,
                    AtomDirection.Southwest => down - across,
                    AtomDirection.Southeast => across + down - width * height,
                    _ => width * height - across - down
                } / length;

                if (MathF.Abs(inHalf) > 2f && IsFilled(x + column, y + row) != inHalf > 0)
                    return null;
            }
        }

        return corner;
    }

    public ICursor? GetStateAsImage(IClyde clyde, string? stateName) {
        using var dmiStream = new MemoryStream(Data);
        var description = DMIParser.ParseDMI(dmiStream);

        dmiStream.Seek(0, SeekOrigin.Begin);

        Image<Rgba32> image = Image.Load<Rgba32>(dmiStream);
        var state = description.GetStateOrDefault(stateName);
        if (!(state?.Directions.TryGetValue(AtomDirection.South, out var frames) ?? false))
            return null;

        var stateImage = image.Clone(clone => {
            var frame = frames[0];

            clone.Crop(new Rectangle(frame.X, frame.Y, frame.X + description.Width, frame.Y + description.Height));
        });

        var hotspot = state.Hotspot ?? (0, stateImage.Height - 1); // Default to the top-left
        var cursor = clyde.CreateCursor(stateImage, hotspot);
        return cursor;
    }

    /// <summary>
    /// What's drawn in an icon's frame
    /// </summary>
    /// <param name="Bounds">The smallest box around the pixels that aren't fully transparent, from the frame's top-left</param>
    /// <param name="Glass">A pixel with the color of its glass, from the frame's top-left, if it's a thin see-through pane</param>
    /// <param name="GlassAlpha">How opaque that pixel is, from 0 to 1</param>
    public readonly record struct FrameShape(UIBox2i Bounds, Vector2i? Glass, float GlassAlpha);

    public struct State {
        public Dictionary<AtomDirection, AtlasTexture[]> Frames;

        public State(Texture texture, DMIParser.ParsedDMIState parsedState, int width, int height) {
            Frames = new Dictionary<AtomDirection, AtlasTexture[]>();

            foreach (KeyValuePair<AtomDirection, DMIParser.ParsedDMIFrame[]> pair in parsedState.Directions) {
                AtomDirection dir = pair.Key;
                DMIParser.ParsedDMIFrame[] parsedFrames = pair.Value;
                AtlasTexture[] frames = new AtlasTexture[parsedFrames.Length];

                for (int i = 0; i < parsedFrames.Length; i++) {
                    DMIParser.ParsedDMIFrame parsedFrame = parsedFrames[i];

                    frames[i] = new AtlasTexture(texture, new UIBox2(parsedFrame.X, parsedFrame.Y, parsedFrame.X + width, parsedFrame.Y + height));
                }

                Frames.Add(dir, frames);
            }
        }

        public AtlasTexture[] GetFrames(AtomDirection direction) {
            // Find another direction to use if this one doesn't exist
            if (!Frames.ContainsKey(direction)) {
                // The diagonal directions attempt to use east/west
                if (direction is AtomDirection.Northeast or AtomDirection.Southeast)
                    direction = AtomDirection.East;
                else if (direction is AtomDirection.Northwest or AtomDirection.Southwest)
                    direction = AtomDirection.West;

                // Use the south direction if the above still isn't valid
                if (!Frames.ContainsKey(direction))
                    direction = AtomDirection.South;
            }

            return Frames[direction];
        }
    }
}
