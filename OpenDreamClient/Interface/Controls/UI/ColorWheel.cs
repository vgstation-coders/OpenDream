using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Graphics;
using Robust.Shared.Input;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Color = Robust.Shared.Maths.Color;

namespace OpenDreamClient.Interface.Controls.UI;

/// <summary>
/// Picks a color with the mouse: its hue and saturation on a wheel, and its brightness on a bar next to that
/// </summary>
public sealed class ColorWheel : Control {
    private const float Radius = 88f;
    private const float BarWidth = 20f;
    private const float BarGap = 8f;
    private const float MarkerRadius = 7f;

    public event Action<Color>? OnColorChanged;

    public Color Color {
        get => _color;
        set {
            var hsv = Color.ToHsv(value);

            // Black has no hue or saturation, and grey no hue. The marker stays where it was then.
            if (hsv.Z == 0f)
                hsv.Y = _hsv.Y;
            if (hsv.Y == 0f || hsv.Z == 0f)
                hsv.X = _hsv.X;

            _color = value;
            _hsv = hsv;
        }
    }

    private Color _color = Color.White;
    private Vector4 _hsv = Color.ToHsv(Color.White);
    private Part _dragging = Part.None;

    private static Texture? _wheelTexture, _barTexture, _markerTexture;
    private static readonly Vector2 WheelCenter = new(MarkerRadius + Radius);

    private enum Part { None, Wheel, Bar }

    public ColorWheel() {
        MouseFilter = MouseFilterMode.Stop;
        DefaultCursorShape = CursorShape.Pointer;

        var wheelSize = (Radius + MarkerRadius) * 2f;
        SetSize = new Vector2(wheelSize + BarGap + BarWidth, wheelSize);
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args) {
        base.KeyBindDown(args);

        if (args.Function != EngineKeyFunctions.UIClick)
            return;

        _dragging = args.RelativePosition.X < WheelCenter.X * 2f ? Part.Wheel : Part.Bar;
        Pick(args.RelativePosition);
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args) {
        base.KeyBindUp(args);

        if (args.Function == EngineKeyFunctions.UIClick)
            _dragging = Part.None;
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args) {
        base.MouseMove(args);

        if (_dragging != Part.None)
            Pick(args.RelativePosition);
    }

    private void Pick(Vector2 position) {
        if (_dragging == Part.Bar) {
            _hsv.Z = Math.Clamp(1f - (position.Y - MarkerRadius) / (Radius * 2f), 0f, 1f);
        } else {
            var offset = (position - WheelCenter) / Radius;

            _hsv.X = GetHue(offset);
            _hsv.Y = Math.Min(offset.Length(), 1f);
            if (_hsv.Z == 0f)
                _hsv.Z = 1f; // Or every color on the wheel would be black
        }

        var color = Color.FromHsv(_hsv);
        _color = new Color(Round(color.R), Round(color.G), Round(color.B), color.A);
        OnColorChanged?.Invoke(_color);

        // A color is made of bytes, and they'd be rounded down
        static float Round(float channel) => MathF.Round(channel * byte.MaxValue) / byte.MaxValue;
    }

    protected override void Draw(DrawingHandleScreen handle) {
        base.Draw(handle);

        // The wheel is always at full brightness, so there's something to pick from while the color is black
        handle.DrawTextureRect(_wheelTexture ??= CreateWheel(), Around(WheelCenter, new Vector2(Radius)));

        var (sin, cos) = MathF.SinCos(_hsv.X * MathF.Tau);
        var marker = WheelCenter + new Vector2(cos, -sin) * _hsv.Y * Radius;
        handle.DrawTextureRect(_markerTexture ??= CreateMarker(), Around(marker, new Vector2(MarkerRadius)));

        var barCenter = new Vector2(WheelCenter.X * 2f + BarGap + BarWidth / 2f, WheelCenter.Y);
        var barSize = new Vector2(BarWidth / 2f, Radius);
        handle.DrawRect(Around(barCenter, barSize + Vector2.One), Color.Gray);
        handle.DrawTextureRect(_barTexture ??= CreateBar(), Around(barCenter, barSize),
            Color.FromHsv(new Vector4(_hsv.X, _hsv.Y, 1f, 1f)));

        var barMarker = barCenter + new Vector2(0f, Radius * (1f - 2f * _hsv.Z));
        handle.DrawRect(Around(barMarker, new Vector2(BarWidth / 2f + 3f, 3f)), Color.Black);
        handle.DrawRect(Around(barMarker, new Vector2(BarWidth / 2f + 2f, 2f)), Color.White);

        UIBox2 Around(Vector2 center, Vector2 distance) => new((center - distance) * UIScale, (center + distance) * UIScale);
    }

    private static Texture CreateWheel() {
        return CreateTexture("Color Wheel", (int)Radius * 4, (int)Radius * 4, (x, y) => {
            var offset = new Vector2(x, y) * 2f - Vector2.One;
            var distance = offset.Length();

            // The last pixel fades out, which smooths the edge
            var alpha = Math.Clamp((1f - distance) * Radius, 0f, 1f);

            return Color.FromHsv(new Vector4(GetHue(offset), Math.Min(distance, 1f), 1f, alpha));
        });
    }

    /// <summary>A white ring with a black edge on both sides, which shows on every color</summary>
    private static Texture CreateMarker() {
        return CreateTexture("Color Wheel Marker", (int)MarkerRadius * 4, (int)MarkerRadius * 4, (x, y) => {
            var distance = (new Vector2(x, y) * 2f - Vector2.One).Length() * MarkerRadius;
            var white = 1f - Math.Clamp(Math.Abs(distance - 4.5f) - 0.5f, 0f, 1f);
            var alpha = 1f - Math.Clamp(Math.Abs(distance - 4.5f) - 1.5f, 0f, 1f);

            return new Color(white, white, white, alpha);
        });
    }

    private static Texture CreateBar() {
        return CreateTexture("Color Wheel Brightness", 1, 256, (_, y) => new Color(1f - y, 1f - y, 1f - y));
    }

    /// <summary>The hue in a direction from the wheel's middle: red is on the right, and yellow is above it</summary>
    private static float GetHue(Vector2 offset) => (MathF.Atan2(-offset.Y, offset.X) / MathF.Tau + 1f) % 1f;

    /// <summary>Makes a texture from the color at each place in it, from 0 to 1</summary>
    private static Texture CreateTexture(string name, int width, int height, Func<float, float, Color> getColor) {
        using var image = new Image<Rgba32>(width, height);

        for (var y = 0; y < height; y++) {
            for (var x = 0; x < width; x++) {
                var color = getColor((x + 0.5f) / width, (y + 0.5f) / height);
                image[x, y] = new Rgba32(color.R, color.G, color.B, color.A);
            }
        }

        var parameters = TextureLoadParameters.Default;
        parameters.SampleParameters = new TextureSampleParameters { Filter = true };
        return IoCManager.Resolve<IClyde>().LoadTextureFromImage(image, name, parameters);
    }
}
