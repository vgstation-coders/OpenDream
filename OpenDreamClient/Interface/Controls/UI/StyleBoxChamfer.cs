using Robust.Client.Graphics;

namespace OpenDreamClient.Interface.Controls.UI;

/// <summary>
/// A box with its corners cut off at 45 degrees, the shape of Space Station 14's buttons and windows.
/// Drawn as polygons rather than a texture, so it stays sharp at any size and UI scale.
/// </summary>
public sealed class StyleBoxChamfer : StyleBox {
    [Flags]
    public enum Corners : byte {
        None = 0,
        TopLeft = 1,
        TopRight = 2,
        BottomLeft = 4,
        BottomRight = 8,

        /// <summary>The usual button: the top-right and bottom-left corners cut</summary>
        Diagonal = TopRight | BottomLeft
    }

    public Color BackgroundColor { get; set; }
    public Color BorderColor { get; set; }

    /// <summary>The width of the border in virtual pixels. 0 draws none.</summary>
    public float BorderThickness { get; set; }

    /// <summary>How far each cut reaches along the edges, in virtual pixels</summary>
    public float ChamferSize { get; set; } = 10f;

    public Corners CutCorners { get; set; } = Corners.Diagonal;

    /// <summary>
    /// Whether it has no border at the bottom and covers the border of the box right under it, as a tab does its panel's
    /// </summary>
    public bool OpenBottom { get; set; }

    /// <summary>The points of the shape being drawn. UI is drawn on one thread, so they can be shared.</summary>
    private static readonly Vector2[] FanPoints = new Vector2[10];

    private static readonly DrawVertexUV2DColor[] FanVertices = new DrawVertexUV2DColor[10];

    public StyleBoxChamfer() {
    }

    public StyleBoxChamfer(StyleBoxChamfer other) : base(other) {
        BackgroundColor = other.BackgroundColor;
        BorderColor = other.BorderColor;
        BorderThickness = other.BorderThickness;
        ChamferSize = other.ChamferSize;
        CutCorners = other.CutCorners;
        OpenBottom = other.OpenBottom;
    }

    protected override void DoDraw(DrawingHandleScreen handle, UIBox2 box, float uiScale) {
        var chamfer = MathF.Min(ChamferSize * uiScale, MathF.Min(box.Width, box.Height) / 2f);
        var border = BorderThickness * uiScale;

        if (border > 0f && BorderColor.A > 0f) {
            if (OpenBottom)
                box = new UIBox2(box.Left, box.Top, box.Right, box.Bottom + border);

            DrawShape(handle, box, chamfer, BorderColor);

            // The inner shape's cuts are shorter by tan(22.5°) of the border, which keeps the border even along them
            box = new UIBox2(box.Left + border, box.Top + border, box.Right - border,
                OpenBottom ? box.Bottom : box.Bottom - border);
            chamfer = MathF.Max(0f, chamfer - border * 0.4142f);
        }

        if (BackgroundColor.A > 0f && box.Width > 0f && box.Height > 0f)
            DrawShape(handle, box, chamfer, BackgroundColor);
    }

    private void DrawShape(DrawingHandleScreen handle, UIBox2 box, float chamfer, Color color) {
        if (CutCorners == Corners.None || chamfer <= 0f) {
            handle.DrawRect(box, color);
            return;
        }

        // A fan around the center, clockwise from the top-left corner, two points for each cut corner
        var points = FanPoints;
        var count = 0;

        points[count++] = box.Center;
        if ((CutCorners & Corners.TopLeft) != 0) {
            points[count++] = new(box.Left, box.Top + chamfer);
            points[count++] = new(box.Left + chamfer, box.Top);
        } else {
            points[count++] = box.TopLeft;
        }

        if ((CutCorners & Corners.TopRight) != 0) {
            points[count++] = new(box.Right - chamfer, box.Top);
            points[count++] = new(box.Right, box.Top + chamfer);
        } else {
            points[count++] = box.TopRight;
        }

        if ((CutCorners & Corners.BottomRight) != 0) {
            points[count++] = new(box.Right, box.Bottom - chamfer);
            points[count++] = new(box.Right - chamfer, box.Bottom);
        } else {
            points[count++] = box.BottomRight;
        }

        if ((CutCorners & Corners.BottomLeft) != 0) {
            points[count++] = new(box.Left + chamfer, box.Bottom);
            points[count++] = new(box.Left, box.Bottom - chamfer);
        } else {
            points[count++] = box.BottomLeft;
        }

        points[count++] = points[1]; // Closes the fan

        // Colored vertices, because the flat-color overload takes the color as sRGB and makes it linear, which is
        // right for the map but makes UI darker than DrawRect draws the same color
        var vertexColor = color * handle.Modulate;
        for (var i = 0; i < count; i++)
            FanVertices[i] = new DrawVertexUV2DColor(points[i], vertexColor);

        handle.DrawPrimitives(DrawPrimitiveTopology.TriangleFan, Texture.White, FanVertices.AsSpan(0, count));
    }
}
