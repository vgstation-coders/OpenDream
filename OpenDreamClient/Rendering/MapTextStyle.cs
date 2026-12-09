using System.Globalization;
using Robust.Shared.Utility;

namespace OpenDreamClient.Rendering;

/// <summary>
/// The text properties in effect for a run of maptext: its font, color, alignment and outline.
/// <see cref="Apply"/> works out an element's style from its parent's, its tag and its attributes,
/// which <see cref="Interface.Html.HtmlParser"/> fills from the element's classes and style attribute.
/// </summary>
/// <remarks>
/// Font sizes follow BYOND's maptext rather than a browser's. BYOND reads a <c>px</c> font size as points,
/// so <c>font-size: 7px</c> draws like 7pt (9 pixels to the em at 96 DPI), and <c>&lt;font size=N&gt;</c> is an absolute size.
/// </remarks>
public readonly record struct MapTextStyle {
    /// <summary>The CSS font-family list as written, e.g. <c>'Small Fonts', sans-serif</c></summary>
    public string Family { get; init; }

    /// <summary>The font size, in pixels to the em</summary>
    public float SizePx { get; init; }

    public bool Bold { get; init; }
    public bool Italic { get; init; }

    /// <summary>
    /// line-height: 0 for "normal" (the font's own line spacing), a positive multiple of the font size,
    /// or a negative number of pixels
    /// </summary>
    public float LineHeight { get; init; }

    public Color Color { get; init; }

    /// <summary>text-align: left (null), center or right</summary>
    public string? Align { get; init; }

    /// <summary>vertical-align of the whole maptext in its box: top, middle or bottom (null, BYOND's default)</summary>
    public string? VerticalAlign { get; init; }

    public int OutlineWidth { get; init; }
    public Color OutlineColor { get; init; }

    /// <summary>BYOND's sizes for &lt;font size=1&gt; to &lt;font size=7&gt;, in points</summary>
    private static readonly float[] FontTagSizesPt = [8, 10, 12, 18, 24, 36, 48];

    /// <summary>The size a map control uses when its font-size parameter is 0, in points</summary>
    public const float DefaultMapFontSizePt = 8;

    /// <summary>Glyph atlases are 256 pixels square, so keep glyphs well inside that</summary>
    private const float MaxSizePx = 128;

    /// <summary>
    /// The style of maptext outside any tag: the map control's font-family, font-size (in points) and font-style parameters
    /// </summary>
    public static MapTextStyle FromMapFont(string? fontFamily, float fontSizePt, string? fontStyle) {
        var mapStyle = fontStyle ?? "";
        return new MapTextStyle {
            Family = string.IsNullOrWhiteSpace(fontFamily) ? "sans-serif" : fontFamily,
            SizePx = PointsToPixels(fontSizePt > 0 ? fontSizePt : DefaultMapFontSizePt),
            Bold = mapStyle.Contains("bold", StringComparison.OrdinalIgnoreCase),
            Italic = mapStyle.Contains("italic", StringComparison.OrdinalIgnoreCase),
            Color = Color.White,
            OutlineColor = Color.Black
        };
    }

    /// <summary>
    /// The style inside an element: its parent's, changed by what the tag means (b, i, font, big...) and then by its attributes.
    /// CSS from classes and the style attribute was merged into the attributes by the HTML parser, so it wins over the tag's own attributes.
    /// </summary>
    public static MapTextStyle Apply(MapTextStyle parent, string tagName, IReadOnlyDictionary<string, MarkupParameter> attributes) {
        var style = parent;

        switch (tagName) {
            case "b":
            case "strong":
                style = style with { Bold = true };
                break;
            case "i":
            case "em":
            case "cite":
            case "var":
            case "dfn":
            case "address":
                style = style with { Italic = true };
                break;
            case "big":
                style = style with { SizePx = ClampSize(style.SizePx * 1.2f) };
                break;
            case "small":
                style = style with { SizePx = ClampSize(style.SizePx / 1.2f) };
                break;
            case "tt":
            case "code":
            case "kbd":
            case "samp":
            case "pre":
                style = style with { Family = "monospace" };
                break;
            case "font":
                if (attributes.TryGetValue("face", out var face) && !string.IsNullOrWhiteSpace(face.StringValue))
                    style = style with { Family = face.StringValue };
                if (attributes.TryGetValue("size", out var size) && size.LongValue is { } fontTagSize)
                    style = style with { SizePx = FontTagSize(fontTagSize) };
                break;
        }

        if (attributes.TryGetValue("color", out var color) && color.ColorValue is { } colorValue)
            style = style with { Color = colorValue };

        if (attributes.TryGetValue("align", out var align) && align.StringValue != null)
            style = style with { Align = align.StringValue };

        if (attributes.TryGetValue("valign", out var valign) && valign.StringValue != null)
            style = style with { VerticalAlign = valign.StringValue };

        if (attributes.TryGetValue("outline-width", out var outlineWidth) && outlineWidth.LongValue is { } width) {
            attributes.TryGetValue("outline-color", out var outlineColor);
            style = style with { OutlineWidth = (int)width, OutlineColor = outlineColor.ColorValue ?? Color.Black };
        }

        if (attributes.TryGetValue("font-family", out var family) && !string.IsNullOrWhiteSpace(family.StringValue))
            style = style with { Family = family.StringValue };

        // font-size first: an em line-height is relative to the element's own font size
        if (attributes.TryGetValue("font-size", out var fontSize) && TryParseFontSize(fontSize.StringValue, parent.SizePx, out var sizePx))
            style = style with { SizePx = sizePx };

        if (attributes.TryGetValue("font-weight", out var weight) && TryParseBold(weight.StringValue, parent.Bold, out var bold))
            style = style with { Bold = bold };

        if (attributes.TryGetValue("font-style", out var fontStyle) && fontStyle.StringValue is { } fontStyleText) {
            var styleText = fontStyleText.Trim().ToLowerInvariant();
            if (styleText is "italic" or "oblique")
                style = style with { Italic = true };
            else if (styleText == "normal")
                style = style with { Italic = false };
        }

        if (attributes.TryGetValue("line-height", out var lineHeight) && TryParseLineHeight(lineHeight.StringValue, style.SizePx, out var lineHeightValue))
            style = style with { LineHeight = lineHeightValue };

        return style;
    }

    /// <summary>
    /// The pixels to the em of a CSS font-size, relative to the parent's size where it's relative.
    /// px and pt are both points, as in BYOND's maptext; em, ex and % scale the parent's size.
    /// </summary>
    public static bool TryParseFontSize(string? text, float parentPx, out float sizePx) {
        sizePx = parentPx;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        text = text.Trim().ToLowerInvariant();
        switch (text) {
            // CSS's absolute sizes, in real CSS pixels (medium is 16px), as points at 96 DPI are
            case "xx-small": sizePx = 9; return true;
            case "x-small": sizePx = 10; return true;
            case "small": sizePx = 13; return true;
            case "medium": sizePx = 16; return true;
            case "large": sizePx = 18; return true;
            case "x-large": sizePx = 24; return true;
            case "xx-large": sizePx = 32; return true;
            case "xxx-large": sizePx = 48; return true;
            case "smaller": sizePx = ClampSize(parentPx / 1.2f); return true;
            case "larger": sizePx = ClampSize(parentPx * 1.2f); return true;
        }

        if (!TrySplitLength(text, out var value, out var unit) || value <= 0)
            return false;

        float? px = unit switch {
            "px" or "pt" or "" => PointsToPixels(value),
            "em" or "rem" => parentPx * value,
            "ex" => parentPx * value / 2,
            "%" => parentPx * value / 100,
            "pc" => PointsToPixels(value * 12),
            "in" => PointsToPixels(value * 72),
            _ => null
        };

        if (px == null)
            return false;

        sizePx = ClampSize(px.Value);
        return true;
    }

    /// <summary>
    /// line-height as <see cref="LineHeight"/> stores it: a plain number stays a multiple of the font size,
    /// anything else becomes negative pixels (px and pt being points, as with font-size)
    /// </summary>
    public static bool TryParseLineHeight(string? text, float fontSizePx, out float lineHeight) {
        lineHeight = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        text = text.Trim().ToLowerInvariant();
        if (text == "normal")
            return true;

        if (!TrySplitLength(text, out var value, out var unit) || value <= 0)
            return false;

        float? px = unit switch {
            "" => null,
            "px" or "pt" => PointsToPixels(value),
            "em" or "rem" => fontSizePx * value,
            "%" => fontSizePx * value / 100,
            _ => float.NaN
        };

        if (px == null) {
            lineHeight = value;
            return true;
        }

        if (float.IsNaN(px.Value))
            return false;

        lineHeight = -Math.Max(px.Value, 1);
        return true;
    }

    private static bool TryParseBold(string? text, bool parentBold, out bool bold) {
        bold = parentBold;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        text = text.Trim().ToLowerInvariant();
        switch (text) {
            case "bold":
            case "bolder":
                bold = true;
                return true;
            case "normal":
            case "lighter":
                bold = false;
                return true;
        }

        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var weight))
            return false;

        bold = weight >= 600;
        return true;
    }

    /// <summary>&lt;font size&gt;: 1 to 7, or +N/-N from 3 (the parser has already made that absolute)</summary>
    public static float FontTagSize(long size) {
        var index = (int)Math.Clamp(size, 1, FontTagSizesPt.Length) - 1;
        return PointsToPixels(FontTagSizesPt[index]);
    }

    public static float PointsToPixels(float points) {
        return ClampSize(points * 96f / 72f);
    }

    private static float ClampSize(float px) {
        return Math.Clamp(px, 1f, MaxSizePx);
    }

    /// <summary>Splits a CSS length like "7px", "1.5em", "120%" or "1.1" into its number and lowercase unit</summary>
    private static bool TrySplitLength(string text, out float value, out string unit) {
        var end = 0;
        while (end < text.Length && (char.IsDigit(text[end]) || text[end] is '.' or '-' or '+'))
            end++;

        unit = text[end..].Trim();
        return float.TryParse(text[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>The pixels to the em that glyphs are drawn at, rounded to whole pixels as Windows does</summary>
    public int EmPx => Math.Max(1, (int)MathF.Round(SizePx, MidpointRounding.AwayFromZero));

    /// <summary>
    /// The distance between this text's baseline and the next line's, given the size and line spacing of the font it's drawn with.
    /// A multiple of the font size rounds down, as BYOND's does (1.1 times a 9px font is 9px).
    /// </summary>
    /// <param name="fontEmPx">The drawn font's pixels to the em, which can be less than <see cref="EmPx"/> (see <see cref="MapTextFonts.Select"/>)</param>
    public int LinePitch(int fontEmPx, int fontLineHeight) {
        if (LineHeight > 0)
            return Math.Max(1, (int)MathF.Floor(LineHeight * fontEmPx + 0.001f));
        if (LineHeight < 0)
            return Math.Max(1, (int)MathF.Round(-LineHeight));

        return Math.Max(1, fontLineHeight);
    }
}

/// <summary>A font file to draw a run of maptext with</summary>
/// <param name="Path">The font resource</param>
/// <param name="EmPx">Pixels to the em</param>
/// <param name="FakeBold">
/// Draw each glyph twice, a pixel apart, with an advance a pixel wider, the way Windows makes bold from a font without a bold face.
/// For bold monospace (there's no bold face), and for small bold text (see <see cref="MapTextFonts.FakeBoldMaxEmPx"/>).
/// </param>
public readonly record struct MapTextFontSpec(string Path, int EmPx, bool FakeBold);

/// <summary>
/// Picks bundled fonts for CSS font families. Only free fonts ship with OpenDream, so every family maps to one of them:
/// monospace families to Noto Sans Mono, and every other family we know (sans-serif, serif, Arial, Verdana, 'Small Fonts'...) to Noto Sans.
/// As in CSS, families we don't know are skipped, and a list with none we know gets the default.
/// </summary>
public static class MapTextFonts {
    public const string SansRegular = "/Fonts/NotoSans-Regular.ttf";
    public const string SansBold = "/Fonts/NotoSans-Bold.ttf";
    public const string SansItalic = "/Fonts/NotoSans-Italic.ttf";
    public const string SansBoldItalic = "/Fonts/NotoSans-BoldItalic.ttf";
    public const string MonoRegular = "/EngineFonts/NotoSans/NotoSansMono-Regular.ttf";

    private enum Kind { Sans, Mono }

    private static readonly Dictionary<string, Kind> KnownFamilies = new() {
        // Generic families
        ["sans-serif"] = Kind.Sans,
        ["serif"] = Kind.Sans, // No serif font ships with OpenDream
        ["system-ui"] = Kind.Sans,
        ["ui-sans-serif"] = Kind.Sans,
        ["ui-serif"] = Kind.Sans,
        ["cursive"] = Kind.Sans,
        ["fantasy"] = Kind.Sans,
        ["monospace"] = Kind.Mono,
        ["ui-monospace"] = Kind.Mono,

        // Common Windows and web fonts
        ["arial"] = Kind.Sans,
        ["helvetica"] = Kind.Sans,
        ["verdana"] = Kind.Sans,
        ["tahoma"] = Kind.Sans,
        ["segoe ui"] = Kind.Sans,
        ["calibri"] = Kind.Sans,
        ["trebuchet ms"] = Kind.Sans,
        ["small fonts"] = Kind.Sans,
        ["ms sans serif"] = Kind.Sans,
        ["microsoft sans serif"] = Kind.Sans,
        ["lucida sans unicode"] = Kind.Sans,
        ["times new roman"] = Kind.Sans,
        ["times"] = Kind.Sans,
        ["georgia"] = Kind.Sans,
        ["comic sans ms"] = Kind.Sans,
        ["impact"] = Kind.Sans,
        ["noto sans"] = Kind.Sans,
        ["courier new"] = Kind.Mono,
        ["courier"] = Kind.Mono,
        ["consolas"] = Kind.Mono,
        ["lucida console"] = Kind.Mono,
        ["fixedsys"] = Kind.Mono,
        ["terminal"] = Kind.Mono,
        ["monaco"] = Kind.Mono,
        ["menlo"] = Kind.Mono,
        ["noto sans mono"] = Kind.Mono
    };

    /// <summary>
    /// Small Fonts is a bitmap font, and Windows draws every size from 8pt up with its 8pt bitmaps.
    /// BYOND's maptext does the same, so text in Small Fonts never gets bigger than this, even inside &lt;font size=7&gt;.
    /// </summary>
    private static readonly int SmallFontsMaxEmPx = (int)MathF.Round(MapTextStyle.PointsToPixels(8));

    /// <summary>
    /// Bold text up to this size (9pt) is the regular face drawn twice a pixel apart, the way Windows bolds a font with no bold face,
    /// like the Small Fonts BYOND's runechat uses. That gives the same 2px stems. Noto Sans Bold this small has blurry stems
    /// under 2px wide and reads as regular text, and drawn twice it fills the letters in.
    /// </summary>
    public const int FakeBoldMaxEmPx = 12;

    public static MapTextFontSpec Select(in MapTextStyle style) {
        var emPx = style.EmPx;
        var family = FirstKnownFamily(style.Family);
        if (family == "small fonts")
            emPx = Math.Min(emPx, SmallFontsMaxEmPx);

        if (family != null && KnownFamilies[family] == Kind.Mono)
            return new MapTextFontSpec(MonoRegular, emPx, style.Bold);

        // Small bold text is the regular face drawn twice
        var fakeBold = style.Bold && emPx <= FakeBoldMaxEmPx;
        var path = (style.Bold && !fakeBold, style.Italic) switch {
            (true, true) => SansBoldItalic,
            (true, false) => SansBold,
            (false, true) => SansItalic,
            _ => SansRegular
        };

        return new MapTextFontSpec(path, emPx, fakeBold);
    }

    /// <summary>The first family in the list that we know, lowercase, or null if there's none</summary>
    private static string? FirstKnownFamily(string familyList) {
        foreach (var family in SplitFamilies(familyList)) {
            if (KnownFamilies.ContainsKey(family))
                return family;
        }

        return null;
    }

    /// <summary>"'Small Fonts', Arial" gives "small fonts" and "arial"</summary>
    public static IEnumerable<string> SplitFamilies(string familyList) {
        foreach (var family in familyList.Split(',')) {
            var name = family.Trim().Trim('\'', '"').Trim().ToLowerInvariant();
            if (name.Length > 0)
                yield return name;
        }
    }
}
