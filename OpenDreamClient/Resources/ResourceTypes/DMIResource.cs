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
    /// How many rows of pixels, up from the lowest one drawn, count as what an icon state stands on
    /// </summary>
    private const int FootRows = 12;

    public Texture Texture;
    public Vector2i IconSize;
    public DMIParser.ParsedDMIDescription Description;

    private readonly Dictionary<string, State> _states;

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

        _states.Clear();
        foreach (DMIParser.ParsedDMIState parsedState in description.States.Values) {
            State state = new State(Texture, parsedState, description.Width, description.Height);

            foreach (var (direction, frames) in parsedState.Directions) {
                if (frames.Length > 0 && FindFoot(image, frames[0], description.Width, description.Height) is { } foot)
                    state.Feet.Add(direction, foot);
            }

            _states.Add(parsedState.Name, state);
        }
    }

    /// <summary>
    /// The pixels a frame stands on, see <see cref="State.Feet"/>
    /// </summary>
    private static UIBox2i? FindFoot(Image<Rgba32> image, DMIParser.ParsedDMIFrame frame, int width, int height) {
        if (frame.X + width > image.Width || frame.Y + height > image.Height)
            return null;

        var pixels = image.GetPixelSpan();
        int left = int.MaxValue, right = int.MinValue, bottom = -1, top = 0;
        for (var row = height - 1; row >= top; row--) {
            var start = (frame.Y + row) * image.Width + frame.X;

            for (var column = 0; column < width; column++) {
                if (pixels[start + column].A < 128)
                    continue;

                left = Math.Min(left, column);
                right = Math.Max(right, column + 1);
                if (bottom == -1) {
                    bottom = row + 1;
                    top = Math.Max(0, bottom - FootRows);
                }
            }
        }

        return bottom == -1 ? null : new UIBox2i(left, top, right, bottom);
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

    public struct State {
        public Dictionary<AtomDirection, AtlasTexture[]> Frames;

        /// <summary>
        /// The solid pixels near the bottom of each direction's first frame, from that frame's top-left: what it stands on.
        /// Directions that are empty are left out.
        /// </summary>
        public readonly Dictionary<AtomDirection, UIBox2i> Feet = new();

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
            return Frames[GetDrawnDirection(direction)];
        }

        /// <summary>
        /// What it stands on facing a direction, see <see cref="Feet"/>
        /// </summary>
        public UIBox2i? GetFoot(AtomDirection direction) {
            return Feet.TryGetValue(GetDrawnDirection(direction), out var foot) ? foot : null;
        }

        private AtomDirection GetDrawnDirection(AtomDirection direction) {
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

            return direction;
        }
    }
}
