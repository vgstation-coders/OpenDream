using Robust.Client.Graphics;

namespace OpenDreamClient.Interface.Controls.UI;

/// <summary>
/// A strip along the middle of its box, for the track of a slider, whose handle is as tall as the box
/// </summary>
public sealed class StyleBoxTrack : StyleBox {
    public Color BackgroundColor { get; set; }
    public Color BorderColor { get; set; }

    /// <summary>The width of the border in virtual pixels. 0 draws none.</summary>
    public float BorderThickness { get; set; }

    /// <summary>How tall the strip is, in virtual pixels</summary>
    public float Height { get; set; } = 6f;

    protected override void DoDraw(DrawingHandleScreen handle, UIBox2 box, float uiScale) {
        var height = MathF.Min(MathF.Round(Height * uiScale), box.Height);
        var top = MathF.Round(box.Top + (box.Height - height) / 2f);
        box = new UIBox2(box.Left, top, box.Right, top + height);

        var border = BorderThickness * uiScale;
        if (border > 0f) {
            handle.DrawRect(box, BorderColor);
            box = new UIBox2(box.Left + border, box.Top + border, box.Right - border, box.Bottom - border);
        }

        if (box.Width > 0f && box.Height > 0f)
            handle.DrawRect(box, BackgroundColor);
    }
}
