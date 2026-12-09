using System.Collections.Generic;
using NUnit.Framework;
using OpenDreamClient.Interface.Html;

namespace Content.Tests;

/// <summary>
/// The CSS reader for a control's style parameter, which maptext classes use (e.g. SS13 runechat's "center black_outline")
/// </summary>
[TestFixture]
public sealed class StyleSheetTests {
    private const string MapStyle =
        ".center { text-align: center; } /* comment { color: red } */ .black_outline { -dm-text-outline: 1px black } " +
        ".maptext { font-family: 'Small Fonts'; color: white; } .redtext { color: #FF0000; } span.ignored { color: blue } .a, .b { font-weight: bold }";

    [Test]
    public void AppliesMatchingClasses() {
        var style = new Dictionary<string, string>();
        new StyleSheet(MapStyle).Apply("center maptext say black_outline", style);

        Assert.That(style["text-align"], Is.EqualTo("center"));
        Assert.That(style["-dm-text-outline"], Is.EqualTo("1px black"));
        Assert.That(style["color"], Is.EqualTo("white"));
        Assert.That(style["font-family"], Is.EqualTo("'Small Fonts'"));
    }

    [Test]
    public void LaterRuleWins() {
        // Source order decides between classes of equal specificity, not the order in the class attribute
        var style = new Dictionary<string, string>();
        new StyleSheet(MapStyle).Apply("redtext maptext", style);

        Assert.That(style["color"], Is.EqualTo("#FF0000"));
    }

    [Test]
    public void SkipsCommentsAndOtherSelectors() {
        var style = new Dictionary<string, string>();
        var sheet = new StyleSheet(MapStyle);
        sheet.Apply("comment ignored", style);
        Assert.That(style, Is.Empty);

        sheet.Apply("b", style);
        Assert.That(style["font-weight"], Is.EqualTo("bold"));
    }

    [Test]
    public void ParsesInlineDeclarations() {
        var declarations = StyleSheet.ParseDeclarations("color: #81e881; TEXT-ALIGN: right !important;; bad");

        Assert.That(declarations, Is.EqualTo(new List<(string, string)> {
            ("color", "#81e881"),
            ("text-align", "right")
        }));
    }
}
