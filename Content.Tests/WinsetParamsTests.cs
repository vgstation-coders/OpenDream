using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using OpenDreamShared.Dream;
using OpenDreamShared.Interface.DMF;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Serialization.Manager;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// Decoding the parameters of a winset()
/// </summary>
[TestFixture]
public sealed class WinsetParamsTests : ContentUnitTest {
    private static Dictionary<string, string> Parse(string winsetParams) {
        return ParamsHelpers.EnumerateWinsetParams(winsetParams).ToDictionary(pair => pair.Key, pair => pair.Value);
    }

    /// <returns>What winset(usr, "label", "text=[value]") sets</returns>
    private static string ReadElementValue(string value) {
        return DMFParser.ElementWinSetValue(Parse($"text={value}")["text"]);
    }

    /// <returns>What winset(usr, null, "label.text=[value]") sets</returns>
    private static string ReadGlobalValue(string value) {
        var serializationManager = IoCManager.Resolve<ISerializationManager>();
        return DMFParser.GlobalWinSet("label.text", Parse($"label.text={value}")["label.text"], serializationManager)!.Value;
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
        Assert.That(winsets["title"], Is.EqualTo("\"a b \""));
    }

    /// <summary>
    /// What BYOND 516.1689 sets for each value, with winset(usr, "label", "text=[value]") and winset(usr, null, "label.text=[value]").
    /// list2params() encodes values this way, as does a list given to winset().
    /// </summary>
    [TestCase("say+%22hi%22", "say \"hi\"")]
    [TestCase("say%20%22hi%22", "say \"hi\"")]
    [TestCase("a%3Bb%26c%3Dd", "a;b&c=d")]
    [TestCase("a%3Fb%3Ac", "a?b:c")]
    [TestCase("50%25+%2B+10", "50% + 10")]
    [TestCase(".foo.bar+x", ".foo.bar x")]
    [TestCase("%20a%20", " a ")]
    [TestCase("a%0Ab", "a\nb")]
    [TestCase("%22a+b%22", "\"a b\"")] // Quotes that were encoded are part of the value
    [TestCase("%27a+b%27", "'a b'")]
    [TestCase("a%5Cnb", "a\\nb")] // As are backslashes
    [TestCase("a%2520b", "a%20b")] // Only decoded once
    [TestCase("50%", "50%")] // Nothing to decode
    [TestCase("\"50% + 10\"", "50% + 10")] // Not decoded in quotes
    [TestCase("\"a%20b\"", "a%20b")]
    [TestCase("'a+b'", "a+b")]
    [TestCase("\"a\\nb\"", "a\nb")]
    [TestCase("\"C:\\dir\"", "C:dir")] // Not an escape code
    [TestCase("\"C:\\\\dir\"", "C:\\dir")]
    [TestCase("http://a.b/c%20d", "http")] // Ends at a ':' or a '=' that isn't encoded
    [TestCase("a+b=c", "a b")]
    public void ReadsValuesAsByondDoes(string value, string expected) {
        Assert.That(ReadElementValue(value), Is.EqualTo(expected));
        Assert.That(ReadGlobalValue(value), Is.EqualTo(expected));
    }

    /// <summary>
    /// BYOND 516.1689 allows spaces around the numbers of a size or a position
    /// </summary>
    [TestCase("100x30")]
    [TestCase("%20100x30%20")]
    [TestCase("+100,30")]
    [TestCase("100+x+30")]
    [TestCase("100%2C+30")]
    [TestCase("%0A100x30")]
    public void SizesAndPositionsCanHaveSpaces(string value) {
        foreach (var read in new[] { ReadElementValue(value), ReadGlobalValue(value) }) {
            Assert.That(new DMFPropertySize(read).Vector, Is.EqualTo(new Vector2i(100, 30)));
            Assert.That(new DMFPropertyPos(read).Vector, Is.EqualTo(new Vector2i(100, 30)));
        }
    }

    /// <summary>
    /// BYOND 516.1689 allows spaces around a 1, but not around "true"
    /// </summary>
    [TestCase("1", true)]
    [TestCase("+1", true)]
    [TestCase("1%20", true)]
    [TestCase("true", true)]
    [TestCase("+true", false)]
    [TestCase("true%20", false)]
    public void BooleansCanHaveSpacesAroundANumber(string value, bool expected) {
        Assert.That(new DMFPropertyBool(ReadElementValue(value)).Value, Is.EqualTo(expected));
        Assert.That(new DMFPropertyBool(ReadGlobalValue(value)).Value, Is.EqualTo(expected));
    }

    [Test]
    public void QuotedValuesKeepSeparators() {
        var winsets = Parse("command=\".winset \\\"a=1;b=2\\\"\";is-visible=true");

        Assert.That(winsets["command"], Is.EqualTo("\".winset \\\"a=1;b=2\\\"\""));
        Assert.That(winsets["is-visible"], Is.EqualTo("true"));
    }

    [Test]
    public void SpacesSeparateParameters() {
        // vgstation13's Tab macro. Only the macro set used to change, so the command bar never got the focus.
        var winsets = Parse("mainwindow.macro=macro hotkey_toggle.is-checked=false input.focus=true");

        Assert.That(winsets, Is.EqualTo(new Dictionary<string, string> {
            ["mainwindow.macro"] = "macro",
            ["hotkey_toggle.is-checked"] = "false",
            ["input.focus"] = "true"
        }));

        winsets = Parse("a.text=\"foo bar\" a.is-checked = true;b.text=c%20d+e b.image='my icon.png' b.size=1x1");

        Assert.That(winsets, Is.EqualTo(new Dictionary<string, string> {
            ["a.text"] = "\"foo bar\"",
            ["a.is-checked"] = "true",
            ["b.text"] = "\"c d e\"",
            ["b.image"] = "'my icon.png'",
            ["b.size"] = "1x1"
        }));
    }

    [Test]
    public void SpacesEndUnquotedValues() {
        var winsets = Parse("text=foo bar;is-checked=true");

        Assert.That(winsets["text"], Is.EqualTo("foo"));
        Assert.That(winsets["is-checked"], Is.EqualTo("true"));
    }

    [Test]
    public void LineBreaksSeparateParameters() {
        var winsets = Parse("a.text=foo\n\tb.text=c%20d\r\nc.text=\"e\"");

        Assert.That(winsets, Is.EqualTo(new Dictionary<string, string> {
            ["a.text"] = "foo",
            ["b.text"] = "\"c d\"",
            ["c.text"] = "\"e\""
        }));
    }

    /// <summary>
    /// What BYOND 516.1689 sets with .winset "[winset]", when its first condition is true and when it's false. The others are false.
    /// </summary>
    [TestCase("a.a=b?a.b=c:a.d=e", "a.b=c", "a.d=e")]
    [TestCase("a.a=b ? a.b=c a.d=\"e f\" : a.g=h a.i=j", "a.b=c, a.d=e f", "a.g=h, a.i=j")]
    [TestCase("a.a!=b ? a.b=\"c d\" a.e=f : a.g=\"h i\" a.j=k", "a.b=c d, a.e=f", "a.g=h i, a.j=k")]
    [TestCase("a.a=\"b\"?a.b='c+d':a.d=\"\"", "a.b=c+d", "a.d=")] // Quotes in the condition too
    [TestCase("a.a=b?a.b=c+d a.e=%22f+g%22:a.h=i%3Bj%3Fk%3Al", "a.b=c d, a.e=\"f g\"", "a.h=i;j?k:l")]
    [TestCase("a.a=b?command=\"say \\\"a b\\\"\" a.c=d:command=me+e", "command=say \"a b\", a.c=d", "command=me e")]
    [TestCase("a.a=b?a.b=c", "a.b=c", "")]
    [TestCase("a.b=c a.a=b?a.d=e;a.f=g", "a.b=c, a.d=e, a.f=g", "a.b=c, a.f=g")] // A ';' ends a condition
    [TestCase("a.a=b?a.b=c;a.d=e:a.f=g", "a.b=c, a.d=e, a.f=g", "a.d=e, a.f=g")]
    [TestCase("a.a=b?a.b=c:a.d=e:a.f=g:a.h=i", "a.b=c, a.f=g, a.h=i", "a.d=e, a.f=g, a.h=i")]
    [TestCase("a.a=b?a.b=c a.z=y?a.d=e:a.f=g:a.h=i", "a.b=c, a.f=g, a.h=i", "a.d=e, a.f=g, a.h=i")]
    [TestCase("a.a=b?a.b=c:a.d=e a.z=y?a.f=g:a.h=i", "a.b=c, a.f=g, a.h=i", "a.d=e, a.h=i")]
    [TestCase("a.a=b?a.b=\"c d\"a.e=f:a.g=\"h\"a.i=j a.k=l", "a.b=c d, a.g=h", "a.g=h")] // Text straight after quotes is skipped, and that ends the condition
    [TestCase("a.a=b?a.b=c x:a.d=e", "a.b=c, x=, a.d=e", "a.d=e")] // Without a value before it, a ':' is as good as a ';'
    [TestCase("a.a=b?a.b=:a.c=d=e:a.f=g", "a.b=, a.c=d, a.f=g", "a.c=d, a.f=g")]
    // The OOC button of vgstation13's skin
    [TestCase("ooc.is-checked=true?input.command=\"!ooc \\\"\" macro.is-checked=false:input.command=\"\"ooc.is-checked=true?me.is-checked=false\"\"ooc.is-checked=true?say.is-checked=false",
        "input.command=!ooc \", macro.is-checked=false, me.is-checked=false\"\"ooc.is-checked, say.is-checked=false",
        "input.command=, me.is-checked=false\"\"ooc.is-checked, say.is-checked=false")]
    public void Conditions(string winset, string ifTrue, string ifFalse) {
        Assert.That(Follow(true), Is.EqualTo(ifTrue));
        Assert.That(Follow(false), Is.EqualTo(ifFalse));

        string Follow(bool isTrue) {
            var parameters = ParamsHelpers.EnumerateWinsetParams(winset);
            var first = parameters.First(parameter => parameter.IsCondition);

            return string.Join(", ", ParamsHelpers.FollowWinsetConditions(parameters, condition => isTrue && condition == first)
                .Select(parameter => $"{parameter.Key}={DMFParser.ElementWinSetValue(parameter.Value)}"));
        }
    }

    /// <summary>
    /// BYOND 516.1689 sets a.b with these, instead of asking whether it's true. The first is for winset(), where BYOND has
    /// no conditions. A .winset that's only "a.b=c?" does nothing there.
    /// </summary>
    [TestCase("a.b=Really?", "a.b=Really")]
    [TestCase("a.b=c?;a.d=e", "a.b=c, a.d=e")]
    [TestCase("a.b= ? a.d=e : a.f=g", "a.b=, a.d=e, a.f=g")]
    public void NotACondition(string winset, string expected) {
        var set = ParamsHelpers.FollowWinsetConditions(ParamsHelpers.EnumerateWinsetParams(winset), _ => throw new AssertionException("Not a condition"))
            .Select(parameter => $"{parameter.Key}={DMFParser.ElementWinSetValue(parameter.Value)}");

        Assert.That(string.Join(", ", set), Is.EqualTo(expected));
    }

    [TestCase("a.b=c?a.d=e", false)]
    [TestCase("a.b==c?a.d=e", false)]
    [TestCase("a.b!=c?a.d=e", true)]
    [TestCase("a.b ! = c ? a.d=e", true)]
    public void ConditionOperators(string winset, bool isNot) {
        var condition = ParamsHelpers.EnumerateWinsetParams(winset)[0];

        Assert.That(condition, Is.EqualTo(new WinsetParam("a.b", "c") { IsNot = isNot, HasEquals = true, Separator = '?' }));
    }

    /// <summary>
    /// list("input.command" = "!say") gets here like this. BYOND encodes that '!', and would skip one that isn't encoded.
    /// </summary>
    [TestCase("a.b=!c+d", "!c d")]
    [TestCase("a.b=!c", "!c")]
    [TestCase("a.b==!c", "!c")]
    public void ValuesCanStartWithAnExclamationMark(string winset, string expected) {
        var parameter = ParamsHelpers.EnumerateWinsetParams(winset).Single();

        Assert.That(DMFParser.ElementWinSetValue(parameter.Value), Is.EqualTo(expected));
        Assert.That(parameter.IsNot, Is.False);
    }

    /// <summary>
    /// A word after an unquoted value doesn't stop the rest of the winset, whatever is in it
    /// </summary>
    [TestCase("a.b=HP [100/100];a.c=x", "a.b=HP, .[100/100]=, a.c=x")]
    [TestCase("a.b=HP [[100;a.c=x", "a.b=HP, .[[100=, a.c=x")]
    [TestCase("a.b=HP [[;a.c=x", "a.b=HP, .[[=, a.c=x")]
    [TestCase("a.b=[Captain] Bob", "a.b=[Captain], .Bob=")]
    [TestCase("a.b=[[Captain Bob", "a.b=[[Captain, .Bob=")]
    [TestCase("a.b=c d a.e=f", "a.b=c, .d=a.e")] // The word after one is its value
    [TestCase("a.b=c d;a.e=f", "a.b=c, .d=, a.e=f")]
    [TestCase("a.b=c a.d", "a.b=c, a.d=")]
    public void LeftoverWords(string winset, string expected) {
        var set = ParamsHelpers.FollowWinsetConditions(ParamsHelpers.EnumerateWinsetParams(winset), _ => throw new AssertionException("Not a condition"))
            .Select(parameter => DMFParser.GlobalWinSet(parameter.Key, parameter.Value, IoCManager.Resolve<ISerializationManager>())!)
            .Select(parsed => $"{parsed.Element}.{parsed.Attribute}={parsed.Value}");

        Assert.That(string.Join(", ", set), Is.EqualTo(expected));
    }

    [Test]
    public void ManySeparatorsAreReadQuickly() {
        var many = new string(';', 400_000);
        var watch = Stopwatch.StartNew();

        Assert.That(ParamsHelpers.EnumerateWinsetParams($"a.b=c{many}a.d=e"), Has.Count.EqualTo(2));
        Assert.That(watch.Elapsed.TotalSeconds, Is.LessThan(1));
    }

    [TestCase("a.b={0}")]
    [TestCase("a.b=\"{0}\"")]
    public void ManyUnclosedLookupsAreReadQuickly(string winset) {
        var many = string.Concat(Enumerable.Repeat("[[", 400_000));
        var watch = Stopwatch.StartNew();

        ParamsHelpers.EnumerateWinsetParams(string.Format(winset, many), value => ParamsHelpers.ExpandEmbeddedWingets(value, raw: true, (_, _) => "x"));
        Assert.That(watch.Elapsed.TotalSeconds, Is.LessThan(1));
    }

    [Test]
    public void ConditionSeesWhatCameBefore() {
        var applied = new List<string>();
        var parameters = ParamsHelpers.EnumerateWinsetParams("a.b=c a.b=c?a.d=e");

        foreach (var parameter in ParamsHelpers.FollowWinsetConditions(parameters, condition => applied.Contains(condition.Key)))
            applied.Add(parameter.Key);

        Assert.That(applied, Is.EqualTo(new[] { "a.b", "a.d" }));
    }

    [TestCase("command=say+a;label.text=b;command=say+c;label.text=d")]
    [TestCase("command=\"say a\" label.text=b command=\"say c\" label.text=d")]
    public void RepeatedParametersStayInOrder(string winset) {
        // BYOND runs both commands, and the second one sees what was set before it
        var read = ParamsHelpers.EnumerateWinsetParams(winset)
            .Select(pair => $"{pair.Key}: {DMFParser.ElementWinSetValue(pair.Value)}");

        Assert.That(read, Is.EqualTo(new[] { "command: say a", "label.text: b", "command: say c", "label.text: d" }));
    }

    /// <summary>
    /// What BYOND 516.1689 makes of these in a command. The label's text is: x "[[map.size]]"
    /// </summary>
    [TestCase("say [[window.label.text]]", "say \"x \\\"[[map.size]]\\\"\"")]
    [TestCase("say \"[[window.label.text]]\"", "say \"x \\\"[[map.size]]\\\"\"")]
    [TestCase("zoom [[map.size]]", "zoom 10 20")]
    [TestCase("say [[text]]", "say ")]
    [TestCase("say [[window.label.text", "say [[window.label.text")]
    public void EmbeddedWingets(string command, string expected) {
        var expanded = ParamsHelpers.ExpandEmbeddedWingets(command, false, (elementId, query) => (elementId, query) switch {
            ("window.label", "text as arg") => new DMFPropertyString("x \"[[map.size]]\"").AsArg(),
            ("window.label", "text as escaped") => new DMFPropertyString("x \"[[map.size]]\"").AsEscaped(),
            ("map", "size as arg") => new DMFPropertySize(10, 20).AsArg(),
            _ => throw new AssertionException($"Asked for {query} of {elementId}")
        });

        Assert.That(expanded, Is.EqualTo(expected));
    }

    [Test]
    public void ElementValuesLoseTheirQuotes() {
        // tgui tells the server its window closed with winset(client, id, "on-close=\"uiclose [id]\"")
        var winsets = Parse("on-close=\"uiclose tgui-window-1\";title=\"say \\\"hi\\\"\";size=480x480");

        Assert.That(DMFParser.ElementWinSetValue(winsets["on-close"]), Is.EqualTo("uiclose tgui-window-1"));
        Assert.That(DMFParser.ElementWinSetValue(winsets["title"]), Is.EqualTo("say \"hi\""));
        Assert.That(DMFParser.ElementWinSetValue(winsets["size"]), Is.EqualTo("480x480"));
        Assert.That(DMFParser.ElementWinSetValue("\"a\" \"b\""), Is.EqualTo("\"a\" \"b\""));
    }
}
