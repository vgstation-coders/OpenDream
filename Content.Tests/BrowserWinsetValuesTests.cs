using System.Linq;
using NUnit.Framework;
using OpenDreamShared.Dream;
using OpenDreamShared.Interface.DMF;

namespace Content.Tests;

/// <summary>
/// What a page gives BYOND.winset(), on its way to the client's winset
/// </summary>
[TestFixture]
public sealed class BrowserWinsetValuesTests {
    [TestCase("is-visible=true&size=200x50&pos=12%2C40", "is-visible", "true", "size", "200x50", "pos", "12,40")]
    [TestCase("command=.output+browseroutput%3Aoutput+%22a%2520b%22", "command", ".output browseroutput:output \"a%20b\"")]
    [TestCase("text=a%3Bb%26c%3Dd", "text", "a;b&c=d")] // Not three params
    [TestCase("text=C%3A%5Cdir", "text", "C:\\dir")]
    [TestCase("text=", "text", "")]
    [TestCase("command=say+a&label.text=b&command=say+c", "command", "say a", "label.text", "b", "command", "say c")]
    public void KeepsWholeValues(string fromPage, params string[] expected) {
        var winset = ParamsHelpers.EnumerateWinsetParams(ParamsHelpers.ToWinsetParams(fromPage));
        var read = winset.SelectMany(pair => new[] { pair.Key, DMFParser.ElementWinSetValue(pair.Value) });

        Assert.That(read, Is.EqualTo(expected));
    }

    [Test]
    public void ElementOfALinkIsNotAParameter() {
        // byond://winset?element=label&text=a
        Assert.That(ParamsHelpers.ToWinsetParams("element=label&text=a", except: "element"), Is.EqualTo("text=\"a\""));
    }
}
