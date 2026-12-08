using System.Diagnostics.Contracts;
using System.Text;
using OpenDreamClient.Interface.Html;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface.RichText;
using Robust.Shared.Utility;

namespace OpenDreamClient.Rendering;

/// <summary>
/// Helper for rendering maptext to a render target.
/// Adapted from RobustToolbox's RichTextEntry.
/// </summary>
public sealed class MapTextRenderer(IResourceCache resourceCache, MarkupTagManager tagManager) {
    private const float Scale = 1f;

    private readonly VectorFont _defaultFont =
        new(resourceCache.GetResource<FontResource>("/Fonts/NotoSans-Regular.ttf"), 8);

    private readonly Color _defaultColor = Color.White;

    // The map style the cached stylesheet was read from
    private string? _styleSheetCss;
    private StyleSheet? _styleSheet;

    // Reused by every render
    private readonly List<Glyph> _glyphs = new();
    private readonly List<Line> _lines = new();
    private readonly Stack<TextStyle> _styleStack = new();

    /// <summary>The CSS of the tags around a glyph that isn't a font or color</summary>
    private readonly record struct TextStyle(string? Align, int OutlineWidth, Color OutlineColor);

    private readonly record struct Glyph(Rune Rune, Font Font, Color Color, TextStyle Style, int Line, float X, float OffsetY);

    private readonly record struct Line(bool HasGlyph, string? Align, float Width);

    /// <summary>
    /// The size maptext takes up when drawn, for client.MeasureText()
    /// </summary>
    /// <param name="maxWidth">Width to wrap the text at, or 0 for no wrapping</param>
    public (int Width, int Height) Measure(string maptext, int maxWidth) {
        var message = new FormattedMessage();
        HtmlParser.Parse(StringFormatDecoder.RemoveFormatting(maptext), message);

        var (height, lineBreaks) = ProcessWordWrap(message, maxWidth > 0 ? maxWidth : float.PositiveInfinity);

        // The width is the widest line, walking the runes the same way RenderToTarget() does
        var context = new MarkupDrawingContext();
        context.Font.Push(_defaultFont);
        float lineWidth = 0, widest = 0;
        int lineBreakIndex = 0, globalBreakCounter = 0;
        foreach (var node in message) {
            var text = ProcessNode(node, context);
            if (!context.Font.TryPeek(out var font))
                font = _defaultFont;

            foreach (var rune in text.EnumerateRunes()) {
                if (lineBreakIndex < lineBreaks.Count && lineBreaks[lineBreakIndex] == globalBreakCounter) {
                    widest = Math.Max(widest, lineWidth);
                    lineWidth = 0;
                    lineBreakIndex += 1;
                }

                if (font.TryGetCharMetrics(rune, Scale, out var metrics))
                    lineWidth += metrics.Advance;

                globalBreakCounter += 1;
            }
        }

        widest = Math.Max(widest, lineWidth);
        if (maxWidth > 0)
            widest = Math.Min(widest, maxWidth);

        return ((int)MathF.Ceiling(widest), height);
    }

    // TODO: This is probably unoptimal and could cache a lot of things between frames
    /// <param name="styleSheetCss">The map control's style parameter, which the maptext's classes refer to</param>
    public void RenderToTarget(DrawingHandleWorld handle, IRenderTexture texture, string maptext, string? styleSheetCss = null) {
        handle.RenderInRenderTarget(texture, () => {
            handle.SetTransform(DreamViewOverlay.CreateRenderTargetFlipMatrix(texture.Size, Vector2.Zero));

            var message = new FormattedMessage();
            HtmlParser.Parse(StringFormatDecoder.RemoveFormatting(maptext), message, GetStyleSheet(styleSheetCss));

            var (height, lineBreaks) = ProcessWordWrap(message, texture.Size.X);
            var lineHeight = _defaultFont.GetLineHeight(Scale);
            LayOut(message, lineBreaks);

            // Every outline goes under all of the text, so one glyph's outline never covers the next glyph
            foreach (var glyph in _glyphs) {
                var outlineWidth = glyph.Style.OutlineWidth;
                if (outlineWidth <= 0)
                    continue;

                var position = GlyphPosition(glyph, texture.Size.X, height, lineHeight);
                for (var x = -outlineWidth; x <= outlineWidth; x++) {
                    for (var y = -outlineWidth; y <= outlineWidth; y++) {
                        if (x != 0 || y != 0)
                            glyph.Font.DrawChar(handle, glyph.Rune, position + new Vector2(x, y), Scale, glyph.Style.OutlineColor);
                    }
                }
            }

            foreach (var glyph in _glyphs)
                glyph.Font.DrawChar(handle, glyph.Rune, GlyphPosition(glyph, texture.Size.X, height, lineHeight), Scale, glyph.Color);
        }, Color.Transparent);
    }

    /// <summary>
    /// Places every glyph on its line, and finds each line's width and alignment, which is the text-align in effect at its first glyph
    /// </summary>
    private void LayOut(FormattedMessage message, List<int> lineBreaks) {
        _glyphs.Clear();
        _lines.Clear();
        _styleStack.Clear();
        _lines.Add(new Line());

        var context = new MarkupDrawingContext();
        context.Color.Push(_defaultColor);
        context.Font.Push(_defaultFont);

        var style = new TextStyle(null, 0, Color.Black);
        var lineIndex = 0;
        var lineBreakIndex = 0;
        var globalBreakCounter = 0;
        var x = 0f;

        foreach (var node in message) {
            // Every tag gets a closing node, even a self-closing one, so this stack stays balanced
            if (node.Name != null) {
                if (node.Closing) {
                    if (_styleStack.TryPop(out var outerStyle))
                        style = outerStyle;
                } else {
                    _styleStack.Push(style);
                    style = ApplyNodeStyle(node, style);
                }
            }

            var text = ProcessNode(node, context);
            if (!context.Color.TryPeek(out var color))
                color = _defaultColor;
            if (!context.Font.TryPeek(out var font))
                font = _defaultFont;

            foreach (var rune in text.EnumerateRunes()) {
                while (lineBreakIndex < lineBreaks.Count && lineBreaks[lineBreakIndex] == globalBreakCounter) {
                    _lines.Add(new Line());
                    lineIndex += 1;
                    lineBreakIndex += 1;
                    x = 0;
                }

                globalBreakCounter += 1;
                if (rune == new Rune('\n'))
                    continue;

                var line = _lines[lineIndex];
                if (!line.HasGlyph)
                    line = line with { HasGlyph = true, Align = style.Align };

                var offsetY = 0f;
                var advance = 0f;
                if (font.TryGetCharMetrics(rune, Scale, out var metrics)) {
                    offsetY = metrics.BearingY - (metrics.Height - metrics.BearingY);
                    advance = metrics.Advance;
                }

                _glyphs.Add(new Glyph(rune, font, color, style, lineIndex, x, offsetY));
                x += advance;

                // Trailing spaces don't count toward the width a line is aligned by
                if (!Rune.IsWhiteSpace(rune))
                    line = line with { Width = x };

                _lines[lineIndex] = line;
            }
        }
    }

    private Vector2 GlyphPosition(in Glyph glyph, int boxWidth, int height, int lineHeight) {
        var line = _lines[glyph.Line];
        var offsetX = line.Align switch {
            "center" => MathF.Floor((boxWidth - line.Width) / 2),
            "right" => MathF.Floor(boxWidth - line.Width),
            _ => 0f
        };

        // Y points up here, so a line's baseline sits its font's descent above the line's bottom, or the last line's descenders get cut off
        var baseline = height - lineHeight * (glyph.Line + 1) + _defaultFont.GetDescent(Scale);
        return new Vector2(glyph.X + Math.Max(offsetX, 0f), baseline + glyph.OffsetY);
    }

    private static TextStyle ApplyNodeStyle(MarkupNode node, TextStyle style) {
        if (node.Attributes.TryGetValue("align", out var align) && align.StringValue != null)
            style = style with { Align = align.StringValue };

        if (node.Attributes.TryGetValue("outline-width", out var outlineWidth) && outlineWidth.LongValue is { } width) {
            node.Attributes.TryGetValue("outline-color", out var outlineColor);
            style = style with { OutlineWidth = (int)width, OutlineColor = outlineColor.ColorValue ?? Color.Black };
        }

        return style;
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

    private string ProcessNode(MarkupNode node, MarkupDrawingContext context) {
        // If a nodes name is null it's a text node.
        if (node.Name == null)
            return node.Value.StringValue ?? "";

        //Skip the node if there is no markup tag for it.
        //Look up handlers, not only legacy IMarkupTags, or OpenDream's own tags (font, span) are skipped.
        if (!tagManager.TryGetMarkupTagHandler(node.Name, null, out var tag))
            return "";

        if (!node.Closing) {
            tag.PushDrawContext(node, context);
            return tag.TextBefore(node);
        }

        tag.PopDrawContext(node, context);
        return tag.TextAfter(node);
    }

    private (int, List<int>) ProcessWordWrap(FormattedMessage message, float maxSizeX) {
        // This method is gonna suck due to complexity.
        // Bear with me here.
        // I am so deeply sorry for the person adding stuff to this in the future.

        var lineBreaks = new List<int>();
        var height = _defaultFont.GetLineHeight(Scale);

        int? breakLine;
        var wordWrap = new WordWrap(maxSizeX);
        var context = new MarkupDrawingContext();
        context.Font.Push(_defaultFont);
        context.Color.Push(_defaultColor);

        // Go over every node.
        // Nodes can change the markup drawing context and return additional text.
        // It's also possible for nodes to return inline controls. They get treated as one large rune.
        foreach (var node in message) {
            var text = ProcessNode(node, context);

            if (!context.Font.TryPeek(out var font))
                font = _defaultFont;

            // And go over every character.
            foreach (var rune in text.EnumerateRunes()) {
                if (ProcessRune(rune, out breakLine))
                    continue;

                // Uh just skip unknown characters I guess.
                if (!font.TryGetCharMetrics(rune, Scale, out var metrics))
                    continue;

                if (ProcessMetric(metrics, out breakLine))
                    return (height, lineBreaks);
            }
        }

        breakLine = wordWrap.FinalizeText();
        CheckLineBreak(breakLine);
        return (height, lineBreaks);

        bool ProcessRune(Rune rune, out int? outBreakLine) {
            wordWrap.NextRune(rune, out breakLine, out var breakNewLine, out var skip);
            CheckLineBreak(breakLine);
            CheckLineBreak(breakNewLine);
            outBreakLine = breakLine;
            return skip;
        }

        bool ProcessMetric(CharMetrics metrics, out int? outBreakLine) {
            wordWrap.NextMetrics(metrics, out breakLine, out var abort);
            CheckLineBreak(breakLine);
            outBreakLine = breakLine;
            return abort;
        }

        void CheckLineBreak(int? line) {
            if (line is { } l) {
                lineBreaks.Add(l);
                if (!context.Font.TryPeek(out var font))
                    font = _defaultFont;

                height += font.GetLineHeight(Scale);
            }
        }
    }

    /// <summary>
    /// Helper utility struct for word-wrapping calculations.
    /// </summary>
    private struct WordWrap {
        private readonly float _maxSizeX;

        private float _maxUsedWidth;
        private Rune _lastRune;

        // Index we put into the LineBreaks list when a line break should occur.
        private int _breakIndexCounter;

        private int _nextBreakIndexCounter;

        // If the CURRENT processing word ends up too long, this is the index to put a line break.
        private (int index, float lineSize)? _wordStartBreakIndex;

        // Word size in pixels.
        private int _wordSizePixels;

        // The horizontal position of the text cursor.
        private int _posX;

        // If a word is larger than maxSizeX, we split it.
        // We need to keep track of some data to split it into two words.
        private (int breakIndex, int wordSizePixels)? _forceSplitData = null;

        public WordWrap(float maxSizeX) {
            this = default;
            _maxSizeX = maxSizeX;
            _lastRune = new Rune('A');
        }

        public void NextRune(Rune rune, out int? breakLine, out int? breakNewLine, out bool skip) {
            _breakIndexCounter = _nextBreakIndexCounter;
            _nextBreakIndexCounter += rune.Utf16SequenceLength;

            breakLine = null;
            breakNewLine = null;
            skip = false;

            if (IsWordBoundary(_lastRune, rune) || rune == new Rune('\n')) {
                // Word boundary means we know where the word ends.
                if (_posX > _maxSizeX && _lastRune != new Rune(' ')) {
                    DebugTools.Assert(_wordStartBreakIndex.HasValue,
                        "wordStartBreakIndex can only be null if the word begins at a new line, in which case this branch shouldn't be reached as the word would be split due to being longer than a single line.");
                    //Ensure the assert had a chance to run and then just return
                    if (!_wordStartBreakIndex.HasValue)
                        return;

                    // We ran into a word boundary and the word is too big to fit the previous line.
                    // So we insert the line break BEFORE the last word.
                    breakLine = _wordStartBreakIndex!.Value.index;
                    _maxUsedWidth = Math.Max(_maxUsedWidth, _wordStartBreakIndex.Value.lineSize);
                    _posX = _wordSizePixels;
                }

                // Start a new word since we hit a word boundary.
                //wordSize = 0;
                _wordSizePixels = 0;
                _wordStartBreakIndex = (_breakIndexCounter, _posX);
                _forceSplitData = null;

                // Just manually handle newlines.
                if (rune == new Rune('\n')) {
                    _maxUsedWidth = Math.Max(_maxUsedWidth, _posX);
                    _posX = 0;
                    _wordStartBreakIndex = null;
                    skip = true;
                    breakNewLine = _breakIndexCounter;
                }
            }

            _lastRune = rune;
        }

        public void NextMetrics(in CharMetrics metrics, out int? breakLine, out bool abort) {
            abort = false;
            breakLine = null;

            // Increase word size and such with the current character.
            var oldWordSizePixels = _wordSizePixels;
            _wordSizePixels += metrics.Advance;
            // TODO: Theoretically, does it make sense to break after the glyph's width instead of its advance?
            //   It might result in some more tight packing but I doubt it'd be noticeable.
            //   Also definitely even more complex to implement.
            _posX += metrics.Advance;

            if (_posX <= _maxSizeX)
                return;

            _forceSplitData ??= (_breakIndexCounter, oldWordSizePixels);

            // Oh hey we get to break a word that doesn't fit on a single line.
            if (_wordSizePixels > _maxSizeX) {
                var (breakIndex, splitWordSize) = _forceSplitData.Value;
                if (splitWordSize == 0) {
                    // Happens if there's literally not enough space for a single character so uh...
                    // Yeah just don't.
                    abort = true;
                    return;
                }

                // Reset forceSplitData so that we can split again if necessary.
                _forceSplitData = null;
                breakLine = breakIndex;
                _wordSizePixels -= splitWordSize;
                _wordStartBreakIndex = null;
                _maxUsedWidth = Math.Max(_maxUsedWidth, _maxSizeX);
                _posX = _wordSizePixels;
            }
        }

        public int? FinalizeText() {
            // This needs to happen because word wrapping doesn't get checked for the last word.
            if (_posX > _maxSizeX) {
                if (!_wordStartBreakIndex.HasValue) {
                    throw new Exception(
                        "wordStartBreakIndex can only be null if the word begins at a new line," +
                        "in which case this branch shouldn't be reached as" +
                        "the word would be split due to being longer than a single line.");
                }

                return _wordStartBreakIndex.Value.index;
            } else {
                return null;
            }
        }

        [Pure]
        private static bool IsWordBoundary(Rune a, Rune b) {
            return a == new Rune(' ') || b == new Rune(' ') || a == new Rune('-') || b == new Rune('-');
        }
    }
}
