using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenDreamShared.Dream;

namespace Content.Tests;

/// <summary>
/// Decoding the parameters of a winset()
/// </summary>
[TestFixture]
public sealed class WinsetParamsTests {
    private static Dictionary<string, string> Parse(string winsetParams) {
        return ParamsHelpers.EnumerateWinsetParams(winsetParams).ToDictionary(pair => pair.Key, pair => pair.Value);
    }

    [Test]
    public void IgnoresSpacesAroundKeysAndValues() {
        // vgstation13's dark mode winsets colors this way, and BYOND accepts it
        var winsets = Parse("background-color = #282828; text-color = #a4bad6");

        Assert.That(winsets, Has.Count.EqualTo(2));
        Assert.That(winsets["background-color"], Is.EqualTo("#282828"));
        Assert.That(winsets["text-color"], Is.EqualTo("#a4bad6"));
    }

    [Test]
    public void KeepsSpacesInsideQuotesAndEncodedSpaces() {
        var winsets = Parse("text = \" padded \" ; title=a%20b%20");

        Assert.That(winsets["text"], Is.EqualTo("\" padded \""));
        Assert.That(winsets["title"], Is.EqualTo("a b "));
    }

    [Test]
    public void QuotedValuesKeepSeparators() {
        var winsets = Parse("command=\".winset \\\"a=1;b=2\\\"\";is-visible=true");

        Assert.That(winsets["command"], Is.EqualTo("\".winset \\\"a=1;b=2\\\"\""));
        Assert.That(winsets["is-visible"], Is.EqualTo("true"));
    }
}
