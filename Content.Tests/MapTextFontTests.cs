using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using NUnit.Framework;
using OpenDreamClient.Interface.Html;
using OpenDreamClient.Rendering;
using Robust.Client.Graphics;
using Robust.Shared.Maths;

namespace Content.Tests;

/// <summary>
/// Maptext fonts: CSS and tags to fonts (<see cref="MapTextStyle"/>, <see cref="MapTextFonts"/>),
/// and the layout that both drawing and client.MeasureText() use (<see cref="MapTextRenderer"/>)
/// </summary>
[TestFixture]
public sealed class MapTextFontTests {
    // vgstation13's map style, which its runechat uses
    private const string MapStyle =
        ".center { text-align: center; } .black_outline { -dm-text-outline: 1px black } .boldtext { font-weight: bold; } " +
        ".maptext { font-family: 'Small Fonts'; font-size: 7px; color: white; line-height: 1.1; } " +
        ".command_headset { font-weight: bold;	font-size: 8px; } .small { font-size: 6px; } .very_small { font-size: 5px;} " +
        ".big { font-size: 8px; } .yell { font-weight: bold; } .italics { font-size: 7px; font-style: italic; }";

    // vgstation13's map control: font-family = "Arial", font-size = 7
    private static readonly MapTextDefaults VgMap = new(MapStyle, "Arial", 7, "");

    /// <summary>
    /// A font with simple metrics: ascent is the em size, descent a quarter of it (rounded up), natural line spacing 1.5 em,
    /// and every glyph half an em wide (rounded down)
    /// </summary>
    private sealed class FakeFont(int em) : Font {
        public override int GetAscent(float scale) => em;
        public override int GetHeight(float scale) => em + GetDescent(scale);
        public override int GetDescent(float scale) => (em + 3) / 4;
        public override int GetLineHeight(float scale) => em * 3 / 2;

        public override float DrawChar(DrawingHandleBase handle, Rune rune, Vector2 baseline, float scale, Color color, bool fallback = true) =>
            Advance;

        public override float DrawCharOutline(DrawingHandleBase handle, Rune rune, Vector2 baseline, float scale, TextOutline outline, bool fallback = true) =>
            Advance;

        public override CharMetrics? GetCharMetrics(Rune rune, float scale, bool fallback = true) =>
            new CharMetrics(0, em * 3 / 4, Advance, Advance, em);

        private int Advance => System.Math.Max(em / 2, 1);
    }

    private static MapTextRenderer NewRenderer() {
        return new MapTextRenderer(spec => new FakeFont(spec.EmPx));
    }

    private static List<(string Text, MapTextFontSpec Font, int Line)> Runs(string maptext, MapTextDefaults defaults, int width = 0) {
        var renderer = NewRenderer();
        renderer.Measure(maptext, width, defaults);
        return renderer.LastLayoutRuns().ToList();
    }

    [Test]
    public void PixelSizesAreBYONDPoints() {
        // BYOND draws font-size: 7px like 7pt, which is 9 pixels to the em at 96 DPI
        Assert.That(MapTextStyle.TryParseFontSize("7px", 12, out var px), Is.True);
        Assert.That(new MapTextStyle { SizePx = px }.EmPx, Is.EqualTo(9));
        Assert.That(MapTextStyle.TryParseFontSize("7pt", 12, out var pt), Is.True);
        Assert.That(pt, Is.EqualTo(px));

        Assert.That(MapTextStyle.TryParseFontSize("6px", 12, out var small), Is.True);
        Assert.That(new MapTextStyle { SizePx = small }.EmPx, Is.EqualTo(8));
        Assert.That(MapTextStyle.TryParseFontSize("5px", 12, out var verySmall), Is.True);
        Assert.That(new MapTextStyle { SizePx = verySmall }.EmPx, Is.EqualTo(7));
        Assert.That(MapTextStyle.TryParseFontSize("8px", 12, out var big), Is.True);
        Assert.That(new MapTextStyle { SizePx = big }.EmPx, Is.EqualTo(11));
    }

    [Test]
    public void RelativeSizesFollowTheParent() {
        Assert.That(MapTextStyle.TryParseFontSize("150%", 12, out var percent), Is.True);
        Assert.That(percent, Is.EqualTo(18).Within(0.001));
        Assert.That(MapTextStyle.TryParseFontSize("2em", 9, out var em), Is.True);
        Assert.That(em, Is.EqualTo(18).Within(0.001));
        Assert.That(MapTextStyle.TryParseFontSize("larger", 10, out var larger), Is.True);
        Assert.That(larger, Is.EqualTo(12).Within(0.001));

        Assert.That(MapTextStyle.TryParseFontSize("big", 10, out _), Is.False);
        Assert.That(MapTextStyle.TryParseFontSize("-3px", 10, out _), Is.False);
    }

    [Test]
    public void FontTagSizesAreAbsolute() {
        // BYOND's <font size=1..7> are 8, 10, 12, 18, 24, 36 and 48 points
        Assert.That(MapTextStyle.FontTagSize(3), Is.EqualTo(16).Within(0.001));
        Assert.That(new MapTextStyle { SizePx = MapTextStyle.FontTagSize(1) }.EmPx, Is.EqualTo(11));
        Assert.That(MapTextStyle.FontTagSize(7), Is.EqualTo(64).Within(0.001));
        Assert.That(MapTextStyle.FontTagSize(9), Is.EqualTo(MapTextStyle.FontTagSize(7)));
        Assert.That(MapTextStyle.FontTagSize(0), Is.EqualTo(MapTextStyle.FontTagSize(1)));
    }

    [Test]
    public void FamiliesMapToBundledFonts() {
        var style = MapTextStyle.FromMapFont("Arial", 7, "");

        Assert.That(MapTextFonts.Select(style with { Family = "'Small Fonts'" }), Is.EqualTo(new MapTextFontSpec(MapTextFonts.SansRegular, 9, false)));
        Assert.That(MapTextFonts.Select(style with { Bold = true, SizePx = 16 }).Path, Is.EqualTo(MapTextFonts.SansBold));
        Assert.That(MapTextFonts.Select(style with { Italic = true }).Path, Is.EqualTo(MapTextFonts.SansItalic));
        Assert.That(MapTextFonts.Select(style with { Bold = true, Italic = true, SizePx = 16 }).Path, Is.EqualTo(MapTextFonts.SansBoldItalic));
        Assert.That(MapTextFonts.Select(style with { Family = "serif" }).Path, Is.EqualTo(MapTextFonts.SansRegular));

        // Monospace has no bold face, so bold is drawn twice a pixel apart
        Assert.That(MapTextFonts.Select(style with { Family = "Courier New" }), Is.EqualTo(new MapTextFontSpec(MapTextFonts.MonoRegular, 9, false)));
        Assert.That(MapTextFonts.Select(style with { Family = "monospace", Bold = true }), Is.EqualTo(new MapTextFontSpec(MapTextFonts.MonoRegular, 9, true)));

        // Unknown families are skipped, as in CSS
        Assert.That(MapTextFonts.Select(style with { Family = "Bloody" }).Path, Is.EqualTo(MapTextFonts.SansRegular));
        Assert.That(MapTextFonts.Select(style with { Family = "Bloody, monospace" }).Path, Is.EqualTo(MapTextFonts.MonoRegular));
        Assert.That(MapTextFonts.Select(style with { Family = "Fixedsys, monospace" }).Path, Is.EqualTo(MapTextFonts.MonoRegular));
    }

    [Test]
    public void MapFontParametersAreTheDefault() {
        var style = MapTextStyle.FromMapFont("Arial", 7, "bold");
        Assert.That(MapTextFonts.Select(style), Is.EqualTo(new MapTextFontSpec(MapTextFonts.SansRegular, 9, true)));

        // A map without a font gets 8pt sans-serif
        var unset = MapTextStyle.FromMapFont("", 0, null);
        Assert.That(MapTextFonts.Select(unset), Is.EqualTo(new MapTextFontSpec(MapTextFonts.SansRegular, 11, false)));
    }

    [Test]
    public void FontShorthandExpands() {
        var style = new Dictionary<string, string> { ["font-weight"] = "bold", ["line-height"] = "2" };
        StyleSheet.ExpandFontShorthand("italic 9px/1.2 Verdana, sans-serif", style);

        Assert.That(style["font-style"], Is.EqualTo("italic"));
        Assert.That(style["font-weight"], Is.EqualTo("normal")); // The shorthand resets what it leaves out
        Assert.That(style["font-size"], Is.EqualTo("9px"));
        Assert.That(style["line-height"], Is.EqualTo("1.2"));
        Assert.That(style["font-family"], Is.EqualTo("Verdana, sans-serif"));

        var spaced = new Dictionary<string, string>();
        StyleSheet.ExpandFontShorthand("bold 12pt / 2 'Small Fonts'", spaced);
        Assert.That(spaced["font-weight"], Is.EqualTo("bold"));
        Assert.That(spaced["font-size"], Is.EqualTo("12pt"));
        Assert.That(spaced["line-height"], Is.EqualTo("2"));
        Assert.That(spaced["font-family"], Is.EqualTo("'Small Fonts'"));

        // Not a font shorthand without a family
        var invalid = new Dictionary<string, string>();
        StyleSheet.ExpandFontShorthand("bold 12px", invalid);
        Assert.That(invalid, Is.Empty);
    }

    [Test]
    public void RunechatClassesPickFonts() {
        var runs = Runs("<span class='center maptext' style='color: #a0e0ff;'>Hey <b>Bob</b>, over here!</span>", VgMap);
        Assert.That(runs.Select(r => (r.Text, r.Font)), Is.EqualTo(new[] {
            ("Hey ", new MapTextFontSpec(MapTextFonts.SansRegular, 9, false)),
            ("Bob", new MapTextFontSpec(MapTextFonts.SansRegular, 9, true)),
            (", over here!", new MapTextFontSpec(MapTextFonts.SansRegular, 9, false))
        }));

        Assert.That(Runs("<span class='center maptext small'>psst</span>", VgMap).Single().Font.EmPx, Is.EqualTo(8));
        Assert.That(Runs("<span class='center maptext very_small'>far</span>", VgMap).Single().Font.EmPx, Is.EqualTo(7));
        Assert.That(Runs("<span class='center maptext yell'>HEY</span>", VgMap).Single().Font,
            Is.EqualTo(new MapTextFontSpec(MapTextFonts.SansRegular, 9, true)));
        Assert.That(Runs("<span class='center maptext italics'>waves</span>", VgMap).Single().Font,
            Is.EqualTo(new MapTextFontSpec(MapTextFonts.SansItalic, 9, false)));
        Assert.That(Runs("<span class='center maptext command_headset'>Radio</span>", VgMap).Single().Font,
            Is.EqualTo(new MapTextFontSpec(MapTextFonts.SansRegular, 11, true)));

        // .italics comes after .small in the style sheet, so its size wins
        Assert.That(Runs("<span class='maptext small italics'>both</span>", VgMap).Single().Font.EmPx, Is.EqualTo(9));
    }

    [Test]
    public void TagsAndInlineStylePickFonts() {
        // Without a class, the map's own font (Arial 7pt here)
        Assert.That(Runs("plain", VgMap).Single().Font, Is.EqualTo(new MapTextFontSpec(MapTextFonts.SansRegular, 9, false)));

        // Unquoted and spaced attributes, as BYOND allows
        Assert.That(Runs("<font size=3>big</font>", VgMap).Single().Font.EmPx, Is.EqualTo(16));
        Assert.That(Runs("<font size = 1>small</font>", VgMap).Single().Font.EmPx, Is.EqualTo(11));
        Assert.That(Runs("<font size='+1'>larger</font>", VgMap).Single().Font.EmPx, Is.EqualTo(24));
        Assert.That(Runs("<font face='Courier New'>code</font>", VgMap).Single().Font.Path, Is.EqualTo(MapTextFonts.MonoRegular));

        Assert.That(Runs("<i>a</i>", VgMap).Single().Font.Path, Is.EqualTo(MapTextFonts.SansItalic));
        Assert.That(Runs("<b><i>a</i></b>", VgMap).Single().Font, Is.EqualTo(new MapTextFontSpec(MapTextFonts.SansItalic, 9, true)));
        Assert.That(Runs("<font size=3><b><i>a</i></b></font>", VgMap).Single().Font.Path, Is.EqualTo(MapTextFonts.SansBoldItalic));
        Assert.That(Runs("<span style='font-weight: 700'>a</span>", VgMap).Single().Font.FakeBold, Is.True);
        Assert.That(Runs("<b><span style='font-weight: normal'>a</span></b>", VgMap).Single().Font,
            Is.EqualTo(new MapTextFontSpec(MapTextFonts.SansRegular, 9, false)));
        Assert.That(Runs("<span style=\"font: italic bold 9px Verdana\">a</span>", VgMap).Single().Font,
            Is.EqualTo(new MapTextFontSpec(MapTextFonts.SansItalic, 12, true)));

        // CSS beats the font tag's own size, and em sizes follow the parent
        Assert.That(Runs("<font size=7 style='font-size: 7px'>a</font>", VgMap).Single().Font.EmPx, Is.EqualTo(9));
        Assert.That(Runs("<span style='font-size: 7px'><span style='font-size: 2em'>a</span></span>", VgMap).Single().Font.EmPx, Is.EqualTo(19));
    }

    [Test]
    public void SmallBoldIsDrawnTwice() {
        var bold = MapTextStyle.FromMapFont("Arial", 7, "bold");

        // Up to 9pt (12px), bold is the regular face drawn twice a pixel apart, as Windows bolds Small Fonts
        Assert.That(MapTextFonts.Select(bold with { SizePx = 12 }), Is.EqualTo(new MapTextFontSpec(MapTextFonts.SansRegular, 12, true)));
        Assert.That(MapTextFonts.Select(bold with { SizePx = 13 }), Is.EqualTo(new MapTextFontSpec(MapTextFonts.SansBold, 13, false)));
        Assert.That(MapTextFonts.Select(bold with { Bold = false }).FakeBold, Is.False);
        Assert.That(Runs("<font size=3><b>big</b></font>", VgMap).Single().Font, Is.EqualTo(new MapTextFontSpec(MapTextFonts.SansBold, 16, false)));

        // Each glyph drawn twice is a pixel wider, spaces too, in measurements as in drawing: the fake glyphs are 4px at 9px, so 5px bold
        var renderer = NewRenderer();
        Assert.That(renderer.Measure("<span class='maptext'>ab <b>c d</b></span>", 0, VgMap).Width, Is.EqualTo(4 * 3 + 5 * 3));
    }

    [Test]
    public void OutlinesTakeInThePixelsAround() {
        Assert.That(MapTextTextures.OutlineOffsets(0), Is.EqualTo(new[] { Vector2.Zero }));

        // 1px: the pixel itself, then the 8 around it
        var one = MapTextTextures.OutlineOffsets(1);
        Assert.That(one, Has.Length.EqualTo(9));
        Assert.That(one[0], Is.EqualTo(Vector2.Zero));
        Assert.That(one, Does.Contain(new Vector2(1, 1)));
        Assert.That(one, Does.Contain(new Vector2(-1, 0)));

        // Wider outlines are rounded at the corners
        var two = MapTextTextures.OutlineOffsets(2);
        Assert.That(two, Has.Length.EqualTo(21));
        Assert.That(two, Does.Contain(new Vector2(2, -1)));
        Assert.That(two, Does.Not.Contain(new Vector2(2, 2)));

        // The shader has room for 48 offsets, which a 3px outline fits in; wider ones are drawn 3px wide
        Assert.That(MapTextTextures.OutlineOffsets(3), Has.Length.EqualTo(37));
        Assert.That(MapTextTextures.OutlineOffsets(9), Is.EqualTo(MapTextTextures.OutlineOffsets(MapTextTextures.MaxOutlineWidth)));
        Assert.That(MapTextTextures.OutlineOffsets(-1), Is.EqualTo(new[] { Vector2.Zero }));
    }

    [Test]
    public void SmallFontsStopsAt8Points() {
        // Small Fonts is a bitmap font with nothing bigger than 8pt, so BYOND draws bigger sizes at 8pt
        Assert.That(Runs("<span class='maptext'>a <font size=4>BIG</font> b</span>", VgMap).Select(r => r.Font.EmPx), Is.EqualTo(new[] { 9, 11, 9 }));
        Assert.That(Runs("<span class='maptext'><span style='font-size: 2em'>a</span></span>", VgMap).Single().Font.EmPx, Is.EqualTo(11));
        Assert.That(Runs("<span class='maptext' style='font-family: Arial'><font size=4>BIG</font></span>", VgMap).Single().Font.EmPx, Is.EqualTo(24));

        // Lines are spaced by the size drawn, not the size asked for: 9px from the 7pt line (1.1 of 9px),
        // 12px from the capped one (1.1 of 11px, not of 24px), then the last line's ascent and descent
        var renderer = NewRenderer();
        Assert.That(renderer.Measure("<span class='maptext'>a<br><span style='font-size: 18px'>BIG</span><br>c</span>", 0, VgMap).Height,
            Is.EqualTo(9 + 12 + 12));
    }

    [Test]
    public void MeasureUsesTheMapStyleSheet() {
        var renderer = NewRenderer();

        // .small is 8px to the em: ascent 8 and descent 2 with the fake font
        Assert.That(renderer.Measure("<span class='maptext small'>psst</span>", 0, VgMap), Is.EqualTo((16, 10)));

        // Without the map's style sheet the class means nothing, and the map's Arial 7pt is used
        Assert.That(renderer.Measure("<span class='maptext small'>psst</span>", 0, VgMap with { StyleSheetCss = null }), Is.EqualTo((16, 12)));
    }

    [Test]
    public void MeasureWrapsAndGivesBackTheWidth() {
        var renderer = NewRenderer();

        // 9px fake glyphs are 4 wide. Wrapped at 20 the space hangs off the first line.
        Assert.That(renderer.Measure("<span class='maptext'>aaaa bbbb</span>", 0, VgMap), Is.EqualTo((36, 12)));
        Assert.That(renderer.Measure("<span class='maptext'>aaaa bbbb</span>", 20, VgMap), Is.EqualTo((20, 9 + 12)));
        Assert.That(renderer.LastLayoutRuns().Select(r => (r.Text, r.Line)), Is.EqualTo(new[] { ("aaaa ", 0), ("bbbb", 1) }));

        // A word longer than the line is split
        Assert.That(renderer.Measure("<span class='maptext'>aaaaaaaa</span>", 20, VgMap).Height, Is.EqualTo(9 + 12));
        Assert.That(renderer.LastLayoutRuns().Select(r => r.Text), Is.EqualTo(new[] { "aaaaa", "aaa" }));
    }

    [Test]
    public void LinesFollowTheirFonts() {
        var renderer = NewRenderer();

        // Line height 1.1 of a 9px font is 9px between baselines (rounded down, as BYOND does),
        // and the last line is as tall as its font so its descenders fit
        Assert.That(renderer.Measure("<span class='maptext'>a<br>b<br>c</span>", 0, VgMap).Height, Is.EqualTo(9 + 9 + 12));

        // A line with a bigger font is as far from the next as that font's line height (1.1 of 24px), and as tall as its ascent
        Assert.That(renderer.Measure("<span class='maptext' style='font-family: Arial'>a<br>b<font size=4>B</font><br>c</span>", 0, VgMap).Height,
            Is.EqualTo(9 + 26 + 12));
        Assert.That(renderer.Measure("<span class='maptext' style='font-family: Arial'>a<br>b<br><font size=4>B</font></span>", 0, VgMap).Height,
            Is.EqualTo(9 + 9 + 24 + 6));

        // An empty line is as tall as the font where it is
        Assert.That(renderer.Measure("<span class='maptext'>a<br><br>c</span>", 0, VgMap).Height, Is.EqualTo(9 + 9 + 12));

        // Without a line-height, the font's own line spacing (1.5em with the fake font)
        Assert.That(renderer.Measure("a<br>b", 0, VgMap).Height, Is.EqualTo(13 + 12));
    }
}
