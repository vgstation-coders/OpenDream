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
    public void CommandsFillInTheirOwnWingets() {
        // byond://winset?command=say+[[a.b]]&label.text=[[a.b]]
        var winset = ParamsHelpers.ToWinsetParams("command=say+%5B%5Ba.b%5D%5D&label.text=%5B%5Ba.b%5D%5D", expandValue: value => value.Replace("[[a.b]]", "c"));

        Assert.That(winset, Is.EqualTo("command=\"say [[a.b]]\";label.text=\"c\""));
    }

    [TestCase("btn.command", "btn.command")]
    [TestCase("%20command", "command")]
    [TestCase("window.on-close%09", "window.on-close")]
    public void CommandsOfElementsFillInTheirOwnWingets(string name, string expected) {
        var winset = ParamsHelpers.ToWinsetParams($"{name}=say+%5B%5Ba.b%5D%5D", expandValue: _ => "filled in");

        Assert.That(winset, Is.EqualTo($"{expected}=\"say [[a.b]]\""));
    }

    /// <summary>
    /// The page picks the name, but the value can be anyone's text
    /// </summary>
    [TestCase("a.b%22")]
    [TestCase("a.b%3Bcommand")]
    [TestCase("x%20command")]
    [TestCase("a.b%3Dc")]
    [TestCase("a.b%3Fcommand")]
    [TestCase("a.b%3Acommand")]
    [TestCase("%2520command")] // Would be decoded again
    [TestCase("%20")]
    public void NamesThatAreMoreThanANameAreLeftOut(string name) {
        Assert.That(ParamsHelpers.ToWinsetParams($"{name}=a&c.d=e"), Is.EqualTo("c.d=\"e\""));
    }

    [Test]
    public void ElementOfALinkIsNotAParameter() {
        // byond://winset?element=label&text=a
        Assert.That(ParamsHelpers.ToWinsetParams("element=label&text=a", except: "element"), Is.EqualTo("text=\"a\""));
    }
}
