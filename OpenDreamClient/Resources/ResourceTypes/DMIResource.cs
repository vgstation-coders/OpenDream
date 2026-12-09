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
    public Texture Texture;
    public Vector2i IconSize;
    public DMIParser.ParsedDMIDescription Description;

    private readonly Dictionary<string, State> _states;

    /// <summary>
    /// What <see cref="GetFrameShape"/> found for each frame that isn't empty, by its top-left corner in the image
    /// </summary>
    private Dictionary<Vector2i, FrameShape>? _frameShapes;

    private Texture? _textureWithoutBlack;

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

        _states.Clear();
        foreach (DMIParser.ParsedDMIState parsedState in description.States.Values) {
            State state = new State(Texture, parsedState, description.Width, description.Height);

            _states.Add(parsedState.Name, state);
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

        var pixels = image.GetPixelSpan();
        var clearest = bounds.TopLeft;
        byte clearestAlpha = byte.MaxValue;
        for (var row = bounds.Top; row < bounds.Bottom; row++) {
            for (var column = bounds.Left; column < bounds.Right; column++) {
                var alpha = pixels[(y + row) * image.Width + x + column].A;
                if (alpha == 0 || alpha >= clearestAlpha)
                    continue;

                clearest = new Vector2i(column, row);
                clearestAlpha = alpha;
            }
        }

        return new FrameShape(bounds, clearestAlpha < byte.MaxValue ? clearest : null);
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
    /// <param name="Glass">The clearest of those pixels, if any is see-through, from the frame's top-left</param>
    public readonly record struct FrameShape(UIBox2i Bounds, Vector2i? Glass);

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
