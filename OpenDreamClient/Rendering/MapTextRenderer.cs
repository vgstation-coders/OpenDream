using System.Text;
using OpenDreamClient.Interface.Html;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Configuration;
using Robust.Shared.Utility;

namespace OpenDreamClient.Rendering;

/// <summary>
/// What maptext is drawn with outside any of its own tags: the map control's style sheet (which its classes refer to) and font parameters
/// </summary>
/// <param name="StyleSheetCss">The map's style parameter</param>
/// <param name="FontSize">The map's font-size parameter, in points, or 0 for the default</param>
public readonly record struct MapTextDefaults(string? StyleSheetCss, string? FontFamily, float FontSize, string? FontStyle) {
    public MapTextStyle BaseStyle => MapTextStyle.FromMapFont(FontFamily, FontSize, FontStyle);
}

/// <summary>
/// Maptext laid out to be drawn at the resolution of the screen, see <see cref="MapTextRenderer.LayOutForScreen"/>
/// </summary>
/// <param name="glyphs">The glyphs, without spaces</param>
/// <param name="fontScale">The scale the fonts are drawn at</param>
public sealed class MapTextScreenLayout(List<MapTextScreenLayout.Glyph> glyphs, float fontScale) {
    /// <param name="Baseline">Where it goes, in screen pixels right and down from the box's top-left</param>
    /// <param name="BoldOffset">If this isn't 0, it's drawn again this many screen pixels to the right to make it bold</param>
    /// <param name="OutlineWidth">In screen pixels, or 0 for none</param>
    public readonly record struct Glyph(Font Font, Rune Rune, Vector2 Baseline, int BoldOffset, Color Color, float OutlineWidth, Color OutlineColor);

    public IReadOnlyList<Glyph> Glyphs => glyphs;

    /// <param name="handle">Draws onto the screen</param>
    /// <param name="topLeft">The top-left of the maptext's box, in whole pixels so that its glyphs stay sharp</param>
    /// <param name="color">Multiplies the text's and the outline's colors</param>
    public void Draw(DrawingHandleScreen handle, Vector2 topLeft, Color color) {
        // Every outline goes under all of the text, as they reach into the glyphs beside them
        foreach (var glyph in glyphs) {
            if (glyph.OutlineWidth <= 0)
                continue;

            var outline = new TextOutline(glyph.OutlineWidth / fontScale, glyph.OutlineColor * color);
            glyph.Font.DrawCharOutline(handle, glyph.Rune, topLeft + glyph.Baseline, fontScale, outline);
            if (glyph.BoldOffset != 0)
                glyph.Font.DrawCharOutline(handle, glyph.Rune, topLeft + glyph.Baseline + new Vector2(glyph.BoldOffset, 0), fontScale, outline);
        }

        foreach (var glyph in glyphs) {
            glyph.Font.DrawChar(handle, glyph.Rune, topLeft + glyph.Baseline, fontScale, glyph.Color * color);
            if (glyph.BoldOffset != 0)
                glyph.Font.DrawChar(handle, glyph.Rune, topLeft + glyph.Baseline + new Vector2(glyph.BoldOffset, 0), fontScale, glyph.Color * color);
        }
    }
}

/// <summary>
/// Lays out and draws maptext, and measures it for client.MeasureText(). Both go through the same layout, so a measurement always fits the text drawn.
/// Each run of text gets its font from <see cref="MapTextStyle"/> (b, i, font, classes and CSS), and each line is as tall as the fonts on it.
/// </summary>
public sealed class MapTextRenderer {
    // Color.Transparent is transparent white, which glyph edges would blend toward
    private static readonly Color TransparentBlack = new(0, 0, 0, 0);

    private readonly Func<MapTextFontSpec, Font> _fontProvider;

    /// <summary>
    /// The scale glyphs are looked up and drawn at. It turns a <see cref="VectorFont"/>'s size, normally points at the font DPI,
    /// into pixels to the em, so fonts can be any whole pixel size.
    /// </summary>
    private readonly float _scale;

    private readonly Dictionary<MapTextFontSpec, Font> _fonts = new();

    // The map style the cached stylesheet was read from
    private string? _styleSheetCss;
    private StyleSheet? _styleSheet;

    // Reused by every layout
    private readonly List<Glyph> _glyphs = new();
    private readonly List<Line> _lines = new();
    private readonly Stack<MapTextStyle> _styleStack = new();

    // The box the last Prepare() laid the text out for, and where the text's top is in it
    private Vector2i _boxSize;
    private int _top;
    private bool _fitsBox;

    private struct Glyph {
        public Rune Rune;
        public Font Font;
        public bool FakeBold;
        public MapTextStyle Style;
        public int Advance;
        public int Ascent, Descent, Pitch;
        public float OffsetY; // From the baseline to where the glyph's texture is drawn
        public bool IsNewline, IsSpace;
        public int Line;
        public int X;
    }

    private struct Line {
        public int Start, End; // Glyph indices, End exclusive
        public int Width; // Up to the last glyph that isn't a space; the width it's aligned by
        public int Ascent, Descent, Pitch;
        public int Baseline; // From the top of the text
        public string? Align; // text-align of its first glyph
    }

    /// <summary>The size of the text that the last layout made</summary>
    private readonly record struct Extent(int Width, int Height, string? VerticalAlign);

    public MapTextRenderer(IResourceCache resourceCache, IConfigurationManager configurationManager) {
        // VectorFont sizes are points at display.fontdpi; at 72 DPI a point is a pixel.
        // The extra half keeps (uint)(dpi * scale), as the font manager computes it, from rounding down to 71.
        _scale = 72.5f / Math.Max(configurationManager.GetCVar(Robust.Shared.CVars.DisplayFontDpi), 1);
        _fontProvider = spec => new VectorFont(resourceCache.GetResource<FontResource>(spec.Path), spec.EmPx);
    }

    /// <summary>For tests: fonts from somewhere else, drawn and measured at the given scale</summary>
    public MapTextRenderer(Func<MapTextFontSpec, Font> fontProvider, float scale = 1f) {
        _fontProvider = fontProvider;
        _scale = scale;
    }

    /// <summary>
    /// The size maptext takes up when drawn, for client.MeasureText().
    /// Like BYOND, a measurement with a wrap width gives that width back, and the height of the wrapped text.
    /// </summary>
    /// <param name="maxWidth">Width to wrap the text at, or 0 for no wrapping</param>
    public (int Width, int Height) Measure(string maptext, int maxWidth, MapTextDefaults defaults) {
        var extent = LayOut(maptext, maxWidth > 0 ? maxWidth : float.PositiveInfinity, defaults);

        return (maxWidth > 0 ? maxWidth : extent.Width, extent.Height);
    }

    /// <summary>
    /// The size of the lines of text that maptext makes when it's drawn in a box this wide
    /// </summary>
    public Vector2i MeasureLines(string maptext, int boxWidth, MapTextDefaults defaults) {
        var extent = LayOut(maptext, boxWidth, defaults);

        return new Vector2i(extent.Width, extent.Height);
    }

    /// <summary>
    /// Lays maptext out to be drawn in a box of the given size, for <see cref="DrawGlyphs"/>
    /// </summary>
    /// <returns>The widest outline any of the text has, or 0 if none of it is outlined</returns>
    public int Prepare(string maptext, Vector2i boxSize, MapTextDefaults defaults) {
        var extent = LayOut(maptext, boxSize.X, defaults);

        // BYOND puts maptext at the bottom of its box unless told otherwise
        _boxSize = boxSize;
        _top = extent.VerticalAlign switch {
            "top" => 0,
            "middle" or "center" => (boxSize.Y - extent.Height) / 2,
            _ => boxSize.Y - extent.Height
        };
        _fitsBox = extent.Width <= boxSize.X && extent.Height <= boxSize.Y;

        var outlineWidth = 0;
        foreach (var glyph in _glyphs)
            outlineWidth = Math.Max(outlineWidth, glyph.Style.OutlineWidth);

        return outlineWidth;
    }

    /// <summary>
    /// Lays maptext out to be drawn at the resolution of the screen, rather than the map's. Its lines are the same ones, in the
    /// same places, but the glyphs on them are as far apart as fonts of the size they have on the screen put them.
    /// </summary>
    /// <param name="maptext">The maptext's HTML</param>
    /// <param name="boxSize">The size of its box, in icon pixels</param>
    /// <param name="defaults">What the map control sets for all maptext</param>
    /// <param name="scale">How many pixels of the screen an icon pixel takes up</param>
    /// <returns>Null if the box cuts some of the text off, or the glyphs would be too big for the font atlases</returns>
    public MapTextScreenLayout? LayOutForScreen(string maptext, Vector2i boxSize, MapTextDefaults defaults, float scale) {
        Prepare(maptext, boxSize, defaults);
        if (!_fitsBox)
            return null;

        var glyphs = new List<MapTextScreenLayout.Glyph>(_glyphs.Count);
        foreach (var line in _lines) {
            var lineStart = glyphs.Count;
            var baseline = MathF.Round((_top + line.Baseline) * scale);
            var x = 0;
            var width = 0; // Up to the last glyph that isn't a space

            for (var i = line.Start; i < line.End; i++) {
                var glyph = _glyphs[i];
                if (glyph.IsNewline)
                    continue;

                // A screenshot is drawn at the next whole scale
                var spec = MapTextFonts.SelectForScreen(glyph.Style, scale);
                if (MapTextFonts.Select(glyph.Style).EmPx * MathF.Ceiling(scale) > MapTextStyle.MaxSizePx)
                    return null;

                var font = GetFont(spec);
                if (!font.TryGetCharMetrics(glyph.Rune, _scale, out var metrics))
                    continue;

                var boldOffset = spec.FakeBold ? Math.Max(1, spec.EmPx / MapTextFonts.FakeBoldMaxEmPx) : 0;
                if (!glyph.IsSpace) {
                    // To a quarter of a pixel, as the fonts keep the outlines of every width they're asked for
                    var outlineWidth = Math.Min(glyph.Style.OutlineWidth, MapTextTextures.MaxOutlineWidth) * scale;
                    glyphs.Add(new(font, glyph.Rune, new Vector2(x, baseline), boldOffset, glyph.Style.Color,
                        MathF.Round(outlineWidth * 4) / 4, glyph.Style.OutlineColor));
                    width = x + metrics.Advance + boldOffset;
                }

                x += metrics.Advance + boldOffset;
            }

            // It can be a little wider than the box, as the line was made to fit with the map's fonts
            var offset = line.Align switch {
                "center" => MathF.Round((boxSize.X * scale - width) / 2),
                "right" => MathF.Round(boxSize.X * scale) - width,
                _ => 0
            };

            for (var i = lineStart; i < glyphs.Count; i++)
                glyphs[i] = glyphs[i] with { Baseline = glyphs[i].Baseline + new Vector2(offset, 0) };
        }

        return new MapTextScreenLayout(glyphs, _scale);
    }

    /// <summary>
    /// Draws the maptext that was last <see cref="Prepare"/>d into a render target of its box's size, clearing it first.
    /// <see cref="MapTextTextures"/> makes the outline from the outline mask, and puts the text over it.
    /// </summary>
    /// <param name="shader">Draws the glyphs</param>
    /// <param name="outlineMask">
    /// Draw only the outlined text, each glyph in its outline color, instead of all the text in its own colors
    /// </param>
    public void DrawGlyphs(DrawingHandleWorld handle, IRenderTexture target, ShaderInstance shader, bool outlineMask) {
        handle.RenderInRenderTarget(target, () => {
            handle.UseShader(shader);
            handle.SetTransform(DreamViewOverlay.CreateRenderTargetFlipMatrix(target.Size, Vector2.Zero));

            foreach (var glyph in _glyphs) {
                if (glyph.IsNewline || glyph.IsSpace)
                    continue;
                if (outlineMask && glyph.Style.OutlineWidth <= 0)
                    continue;

                DrawGlyph(handle, glyph, GlyphPosition(glyph), outlineMask ? glyph.Style.OutlineColor : glyph.Style.Color);
            }
        }, TransparentBlack);
    }

    private void DrawGlyph(DrawingHandleWorld handle, in Glyph glyph, Vector2 position, Color color) {
        glyph.Font.DrawChar(handle, glyph.Rune, position, _scale, color);

        // Bold the way Windows fakes it (see MapTextFontSpec.FakeBold): drawn again a pixel to the right
        if (glyph.FakeBold)
            glyph.Font.DrawChar(handle, glyph.Rune, position + new Vector2(1, 0), _scale, color);
    }

    private Vector2 GlyphPosition(in Glyph glyph) {
        var line = _lines[glyph.Line];
        var offsetX = line.Align switch {
            "center" => (_boxSize.X - line.Width) / 2,
            "right" => _boxSize.X - line.Width,
            _ => 0
        };

        // Y points up here, from the bottom of the box
        var baseline = _boxSize.Y - _top - line.Baseline;
        return new Vector2(glyph.X + Math.Max(offsetX, 0), baseline + glyph.OffsetY);
    }

    /// <summary>
    /// Fills <see cref="_glyphs"/> and <see cref="_lines"/>: every glyph with its font, wrapped into lines at maxWidth,
    /// each line as tall as the fonts on it
    /// </summary>
    private Extent LayOut(string maptext, float maxWidth, MapTextDefaults defaults) {
        _glyphs.Clear();
        _lines.Clear();
        _styleStack.Clear();

        var message = new FormattedMessage();
        HtmlParser.Parse(StringFormatDecoder.RemoveFormatting(maptext), message, GetStyleSheet(defaults.StyleSheetCss));

        var style = defaults.BaseStyle;
        foreach (var node in message) {
            if (node.Name != null) {
                // Every tag gets a closing node, even a self-closing one, so this stack stays balanced
                if (node.Closing) {
                    if (_styleStack.TryPop(out var outerStyle))
                        style = outerStyle;
                } else {
                    _styleStack.Push(style);
                    style = MapTextStyle.Apply(style, node.Name, node.Attributes);
                }

                continue;
            }

            foreach (var rune in (node.Value.StringValue ?? "").EnumerateRunes())
                AddGlyph(rune, style);
        }

        WrapLines(maxWidth);

        // Stack the lines: each line's baseline sits its tallest font's ascent below its top, and the next line starts its pitch below that top.
        // The last line is as tall as its fonts, so its descenders aren't cut off however tight the line height is.
        var lineTop = 0;
        var height = 0;
        var widest = 0;
        for (var i = 0; i < _lines.Count; i++) {
            var line = _lines[i];
            line.Baseline = lineTop + line.Ascent;
            height = line.Baseline + line.Descent;
            widest = Math.Max(widest, line.Width);
            lineTop += line.Pitch;
            _lines[i] = line;
        }

        var verticalAlign = _glyphs.Count > 0 ? _glyphs[0].Style.VerticalAlign : style.VerticalAlign;
        return new Extent(widest, height, verticalAlign);
    }

    private void AddGlyph(Rune rune, in MapTextStyle style) {
        var spec = MapTextFonts.Select(style);
        var font = GetFont(spec);
        var glyph = new Glyph {
            Rune = rune,
            Font = font,
            FakeBold = spec.FakeBold,
            Style = style,
            Ascent = font.GetAscent(_scale),
            Descent = font.GetDescent(_scale),
            Pitch = style.LinePitch(spec.EmPx, font.GetLineHeight(_scale)),
            IsNewline = rune == new Rune('\n'),
            IsSpace = Rune.IsWhiteSpace(rune) && rune != new Rune('\u00A0') // A no-break space never breaks a line
        };

        if (!glyph.IsNewline) {
            // Skip anything the font can't even give a replacement glyph for
            if (!font.TryGetCharMetrics(rune, _scale, out var metrics))
                return;

            // Windows widens every character of a font it bolds by a pixel, spaces too
            glyph.Advance = metrics.Advance + (spec.FakeBold ? 1 : 0);
            glyph.OffsetY = metrics.BearingY - (metrics.Height - metrics.BearingY);
        }

        _glyphs.Add(glyph);
    }

    /// <summary>
    /// Breaks the glyphs into lines: at newlines, and where the next glyph would pass maxWidth, after the last space or hyphen on the line,
    /// or before that glyph if the line has no such place. Spaces can hang past the end of a line.
    /// </summary>
    private void WrapLines(float maxWidth) {
        var lineStart = 0;
        var x = 0;
        var breakAfter = -1; // The last space or hyphen on this line, which it may end after

        for (var i = 0; i < _glyphs.Count; i++) {
            var glyph = _glyphs[i];

            if (glyph.IsNewline) {
                EndLine(lineStart, i + 1);
                lineStart = i + 1;
                x = 0;
                breakAfter = -1;
                continue;
            }

            if (glyph.IsSpace) {
                x += glyph.Advance;
                breakAfter = i;
                continue;
            }

            if (x + glyph.Advance > maxWidth && i > lineStart) {
                if (breakAfter >= lineStart) {
                    EndLine(lineStart, breakAfter + 1);
                    lineStart = breakAfter + 1;
                    x = 0;
                    for (var j = lineStart; j < i; j++)
                        x += _glyphs[j].Advance;
                } else {
                    EndLine(lineStart, i);
                    lineStart = i;
                    x = 0;
                }

                breakAfter = -1;

                // The word carried over can be too long for a line of its own
                if (x + glyph.Advance > maxWidth && i > lineStart) {
                    EndLine(lineStart, i);
                    lineStart = i;
                    x = 0;
                }
            }

            x += glyph.Advance;
            if (glyph.Rune == new Rune('-'))
                breakAfter = i;
        }

        // A last newline doesn't start another line
        if (lineStart < _glyphs.Count)
            EndLine(lineStart, _glyphs.Count);
    }

    private void EndLine(int start, int end) {
        var line = new Line { Start = start, End = end };
        var lineIndex = _lines.Count;
        var x = 0;
        var hasText = false;

        for (var i = start; i < end; i++) {
            var glyph = _glyphs[i];
            glyph.Line = lineIndex;
            glyph.X = x;
            x += glyph.Advance;
            _glyphs[i] = glyph;

            // A newline only ends a line, so it only counts toward an empty line, which is as tall as the font at its newline
            if (glyph.IsNewline && hasText)
                continue;

            if (!glyph.IsNewline && !hasText) {
                hasText = true;
                line.Align = glyph.Style.Align;
            }

            line.Ascent = Math.Max(line.Ascent, glyph.Ascent);
            line.Descent = Math.Max(line.Descent, glyph.Descent);
            line.Pitch = Math.Max(line.Pitch, glyph.Pitch);
            if (!glyph.IsSpace && !glyph.IsNewline)
                line.Width = x;
        }

        _lines.Add(line);
    }

    private Font GetFont(in MapTextFontSpec spec) {
        if (!_fonts.TryGetValue(spec, out var font)) {
            font = _fontProvider(spec);
            _fonts.Add(spec, font);
        }

        return font;
    }

    private StyleSheet? GetStyleSheet(string? css) {
        if (string.IsNullOrWhiteSpace(css))
            return null;

        if (css != _styleSheetCss) {
            _styleSheet = new StyleSheet(css);
            _styleSheetCss = css;
        }

        return _styleSheet;
    }

    /// <summary>For tests: the font each glyph of the last layout was drawn with, and its line</summary>
    public IEnumerable<(string Text, MapTextFontSpec Font, int Line)> LastLayoutRuns() {
        var builder = new StringBuilder();
        MapTextFontSpec? runFont = null;
        var runLine = -1;

        foreach (var glyph in _glyphs) {
            if (glyph.IsNewline)
                continue;

            var spec = MapTextFonts.Select(glyph.Style);
            if (runFont != spec || runLine != glyph.Line) {
                if (runFont != null)
                    yield return (builder.ToString(), runFont.Value, runLine);

                builder.Clear();
                runFont = spec;
                runLine = glyph.Line;
            }

            builder.Append(glyph.Rune.ToString());
        }

        if (runFont != null)
            yield return (builder.ToString(), runFont.Value, runLine);
    }
}
