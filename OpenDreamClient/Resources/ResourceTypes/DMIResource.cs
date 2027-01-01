using System.IO;
using OpenDreamClient.Rendering;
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

    /// <summary>
    /// <see cref="GetAverageColor"/>'s answers so far, by the frame's top-left pixel in the image
    /// </summary>
    private readonly Dictionary<Vector2i, Robust.Shared.Maths.Color?> _averageColors = new();

    // What the methods of these names found so far
    private readonly Dictionary<string, WallSides?> _wallSides = new();
    private readonly Dictionary<(string State, bool Left, bool Right), (string, AtomDirection)?> _tableSides = new();
    private readonly Dictionary<string, int> _edgesFaced = new();
    private readonly Dictionary<Vector2i, (int, int)?> _gaps = new();
    private readonly Dictionary<Vector2i, int> _doorTopRows = new();

    public DMIResource(int id, byte[] data) : base(id, data) {
        _states = new Dictionary<string, State>();
        ProcessDMIData();
    }

    public override void UpdateData(byte[] data) {
        base.UpdateData(data);
        ProcessDMIData();
    }

    public override void OnForgotten() {
        var masks = IoCManager.Resolve<TextureMasks>();

        masks.Remove(Texture);
        masks.Remove(_textureWithoutBlack);
    }

    private void ProcessDMIData() {
        using Stream dmiStream = new MemoryStream(Data);
        DMIParser.ParsedDMIDescription description = DMIParser.ParseDMI(dmiStream);

        dmiStream.Seek(0, SeekOrigin.Begin);

        // Disposed only once FindFilledPixels is done with it: the span it reads the pixels through doesn't keep the image
        // alive, and a GC in between would let the image's finalizer free them
        using Image<Rgba32> image = Image.Load<Rgba32>(dmiStream);
        foreach (ref var pixel in image.GetPixelSpan()) {
            if (pixel.A == 0)
                pixel = default; // BYOND ignores its color, but a color matrix could make it visible
        }

        OnForgotten(); // Its old texture, if it's loaded again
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
        IoCManager.Resolve<TextureMasks>().Set(Texture, FindVisiblePixels(image));
        _filledBoxes.Clear();
        _wallSides.Clear();
        _tableSides.Clear();
        _edgesFaced.Clear();
        _gaps.Clear();
        _doorTopRows.Clear();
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
        IoCManager.Resolve<TextureMasks>().Set(_textureWithoutBlack, PixelMask.OfVisible(new Vector2i(image.Width, image.Height), image.GetPixelSpan()));
        return _textureWithoutBlack;
    }

    /// <summary>
    /// The pixels of one of this icon's frames, row by row from the top. Decodes the whole icon the first time, then keeps
    /// it.
    /// </summary>
    /// <param name="frame">The frame's top-left pixel in the image</param>
    public Rgba32[] GetPixels(Vector2i frame) {
        var image = GetImagePixels();
        var pixels = new Rgba32[IconSize.X * IconSize.Y];
        for (var row = 0; row < IconSize.Y; row++)
            Array.Copy(image, (frame.Y + row) * _imageWidth + frame.X, pixels, row * IconSize.X, IconSize.X);

        return pixels;
    }

    /// <summary>
    /// A pixel of an icon state's first frame in a direction. Decodes the whole icon the first time, then keeps it.
    /// </summary>
    /// <param name="stateName">The icon state</param>
    /// <param name="direction">The direction</param>
    /// <param name="pixel">The pixel, from the frame's top-left</param>
    public Robust.Shared.Maths.Color? GetPixel(string? stateName, AtomDirection direction, Vector2i pixel) {
        if (GetFrame(stateName, direction) is not { } frame)
            return null;

        var index = (frame.Y + pixel.Y) * _imageWidth + frame.X + pixel.X;
        var image = GetImagePixels();
        if (index >= image.Length) // A frame the image doesn't have room for
            return null;

        var color = image[index];
        return new Robust.Shared.Maths.Color(color.R, color.G, color.B, color.A);
    }

    /// <summary>
    /// The average color of an icon state's first frame in a direction. The alpha is an average too, and pixels count by theirs.
    /// </summary>
    /// <returns>Null if nothing's drawn on it</returns>
    public Robust.Shared.Maths.Color? GetAverageColor(string? stateName, AtomDirection direction) {
        if (GetFrame(stateName, direction) is not { } frame)
            return null;
        if (_averageColors.TryGetValue(frame, out var average))
            return average;

        long red = 0, green = 0, blue = 0, alpha = 0;
        if (frame.X + IconSize.X <= _imageWidth && (frame.Y + IconSize.Y) * _imageWidth <= GetImagePixels().Length) {
            foreach (var pixel in GetPixels(frame)) {
                red += pixel.R * pixel.A;
                green += pixel.G * pixel.A;
                blue += pixel.B * pixel.A;
                alpha += pixel.A;
            }
        }

        average = alpha == 0
            ? null
            : new Robust.Shared.Maths.Color(red / 255f / alpha, green / 255f / alpha, blue / 255f / alpha,
                alpha / 255f / (IconSize.X * IconSize.Y));
        _averageColors.Add(frame, average);
        return average;
    }

    private Rgba32[] GetImagePixels() {
        if (_pixels == null) {
            using var dmiStream = new MemoryStream(Data);
            using var image = Image.Load<Rgba32>(dmiStream);

            _pixels = image.GetPixelSpan().ToArray();
        }

        return _pixels;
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
    /// How many rows from the top of what's drawn in a frame are filled all the way across it: a fence's top rail
    /// </summary>
    /// <returns>From 1 to <paramref name="most"/></returns>
    public int CountFullRows(AtlasTexture frame, UIBox2i drawn, int most) {
        var corner = new Vector2i((int)frame.SubRegion.Left, (int)frame.SubRegion.Top);
        for (var row = 1; row < Math.Min(most, drawn.Height); row++) {
            for (var column = drawn.Left; column < drawn.Right; column++) {
                if (!IsFilled(corner.X + column, corner.Y + drawn.Top + row))
                    return row;
            }
        }

        return Math.Min(most, drawn.Height);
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
    /// The sides of a wall, if this icon state shows what the wall joins up with (<see cref="SpriteJoins"/>)
    /// </summary>
    public WallSides? GetWallSides(string? stateName) {
        if (stateName == null)
            return null;
        if (_wallSides.TryGetValue(stateName, out var sides))
            return sides;

        if (SpriteJoins.TrySplitJunction(stateName, HasState, out var prefix, out var junction)) {
            sides = new WallSides((AtomDirection)junction, new AtlasTexture?[4]);

            for (var i = 0; i < 4; i++) {
                var side = SpriteJoins.WallSide(prefix, left: (i & 1) != 0, right: (i & 2) != 0);

                if (HasState(side) && GetState(side)?.GetFrames(AtomDirection.South) is { Length: > 0 } frames)
                    sides.Frames[i] = frames[0];
            }
        }

        _wallSides.Add(stateName, sides);
        return sides;
    }

    /// <summary>
    /// The icon state and direction whose front goes on a side of a table, see <see cref="SpriteJoins.TableSide"/>.
    /// Null if this icon doesn't have it.
    /// </summary>
    public (string IconState, AtomDirection Direction)? GetTableSide(string? stateName, bool left, bool right) {
        if (stateName == null)
            return null;

        if (!_tableSides.TryGetValue((stateName, left, right), out var side)) {
            var found = SpriteJoins.TableSide(stateName, left, right);

            side = HasState(found.IconState) ? found : null;
            _tableSides.Add((stateName, left, right), side);
        }

        return side;
    }

    /// <summary>
    /// Whether an icon state only fills a strip along the edge of its icon in its direction (1) or along the opposite edge
    /// (-1), as what's fixed to the wall on that side of its tile does. 0 if it does neither, or doesn't have all four
    /// directions.
    /// </summary>
    public int GetEdgeFaced(string? stateName) {
        stateName ??= string.Empty;
        if (_edgesFaced.TryGetValue(stateName, out var faced))
            return faced;

        var frame = new UIBox2i(Vector2i.Zero, IconSize);
        if (GetState(stateName) is { Frames.Count: >= 4 } && GetFilledPixels(stateName, AtomDirection.East, frame) is { } east &&
            GetFilledPixels(stateName, AtomDirection.West, frame) is { } west) {
            if (east.Left * 3 >= IconSize.X * 2 && west.Right * 3 <= IconSize.X)
                faced = 1;
            else if (west.Left * 3 >= IconSize.X * 2 && east.Right * 3 <= IconSize.X)
                faced = -1;
        }

        _edgesFaced.Add(stateName, faced);
        return faced;
    }

    /// <summary>
    /// The columns around the middle of one of this icon's frames that nothing's drawn in, at about half its height: the
    /// way through an open door. Null if something's drawn in the middle.
    /// </summary>
    /// <returns>The first empty column, and the first one after it that isn't</returns>
    public (int Left, int Right)? GetGap(AtlasTexture frame) {
        var corner = new Vector2i((int)frame.SubRegion.Left, (int)frame.SubRegion.Top);
        if (_gaps.TryGetValue(corner, out var gap))
            return gap;

        int left = 0, right = IconSize.X, middle = IconSize.X / 2;
        for (var row = IconSize.Y / 4; row < IconSize.Y * 3 / 4; row++) {
            for (var column = 0; column < IconSize.X; column++) {
                if (!IsFilled(corner.X + column, corner.Y + row))
                    continue;

                if (column < middle)
                    left = Math.Max(left, column + 1);
                else
                    right = Math.Min(right, column);
            }
        }

        gap = left < middle && right > middle ? (left, right) : null;
        _gaps.Add(corner, gap);
        return gap;
    }

    /// <summary>
    /// The row of one of this icon's frames to carry across the top of the door it shows: one near its bottom edge, as
    /// airlocks have lamps that glow at their top edge while they move, or the same near its top edge if the bottom one is
    /// emptier (a shutter rolling up), busier (the stripes of a firelock) or much darker
    /// </summary>
    /// <returns>The row, counted from the top of the frame</returns>
    public int GetDoorTopRow(AtlasTexture frame) {
        var corner = new Vector2i((int)frame.SubRegion.Left, (int)frame.SubRegion.Top);
        if (_doorTopRows.TryGetValue(corner, out var row))
            return row;

        int top = Math.Min(2, IconSize.Y - 1), bottom = Math.Max(0, IconSize.Y - 3); // In from the outline and the highlight
        var pixels = GetPixels(corner);
        var atTop = SpriteJoins.MeasureRow(pixels.AsSpan(top * IconSize.X, IconSize.X));
        var atBottom = SpriteJoins.MeasureRow(pixels.AsSpan(bottom * IconSize.X, IconSize.X));

        var useBottom = atBottom.Filled == atTop.Filled
            ? atBottom.Changes < atTop.Changes * 1.5f && atBottom.Light * 2 > atTop.Light
            : atBottom.Filled > atTop.Filled;

        row = useBottom ? bottom : top;
        _doorTopRows.Add(corner, row);
        return row;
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
    /// Which pixels show at all, however faint
    /// </summary>
    private PixelMask FindVisiblePixels(Image<Rgba32> image) {
        var size = new Vector2i(image.Width, image.Height);
        var pixels = image.GetPixelSpan();

        foreach (var pixel in pixels) {
            if (pixel.A is > 0 and < 128)
                return PixelMask.OfVisible(size, pixels);
        }

        return new PixelMask(size, _filled); // The same ones in most icons, so they share the bits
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

            clone.Crop(new Rectangle(frame.X, frame.Y, description.Width, description.Height));
        });

        var hotspot = state.Hotspot ?? (stateImage.Width / 2, stateImage.Height / 2); // BYOND centers it on the mouse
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

    /// <summary>
    /// The sides of a wall whose icon state shows what it joins up with
    /// </summary>
    /// <param name="Joins">The directions it joins up with something in</param>
    /// <param name="Frames">What a side shows: joined to nothing beside it, to the left, to the right, and to both. Null if
    /// the icon doesn't have that one.</param>
    public sealed record WallSides(AtomDirection Joins, AtlasTexture?[] Frames);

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
