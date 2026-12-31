using NUnit.Framework;
using OpenDreamClient.Interface;
using Robust.Client.Input;

namespace Content.Tests;

[TestFixture]
public sealed class MacroKeybindTests {
    /// <summary>
    /// Which macros BYOND 516.1690 doesn't run while the player types in an INPUT control
    /// </summary>
    [Test]
    [TestCase("A", ExpectedResult = true)]
    [TestCase("A+UP", ExpectedResult = true)]
    [TestCase("SHIFT+B+UP", ExpectedResult = true)]
    [TestCase("1", ExpectedResult = true)]
    [TestCase(",+UP", ExpectedResult = true)]
    [TestCase("-", ExpectedResult = true)]
    [TestCase("=", ExpectedResult = true)]
    [TestCase("[", ExpectedResult = true)]
    [TestCase("]", ExpectedResult = true)]
    [TestCase("/", ExpectedResult = true)]
    [TestCase("\\", ExpectedResult = true)]
    [TestCase("'", ExpectedResult = true)]
    [TestCase("SHIFT", ExpectedResult = true)]
    [TestCase("CTRL+UP", ExpectedResult = true)]
    [TestCase("CTRL+A", ExpectedResult = false)]
    [TestCase("CTRL+A+UP", ExpectedResult = false)]
    [TestCase("ALT+1", ExpectedResult = false)]
    [TestCase("CTRL+-", ExpectedResult = false)]
    [TestCase("TAB", ExpectedResult = false)]
    [TestCase("NORTH", ExpectedResult = false)]
    [TestCase("F1", ExpectedResult = false)]
    // Their presses type or edit, but their releases are free
    [TestCase("SPACE", ExpectedResult = true)]
    [TestCase("SPACE+UP", ExpectedResult = false)]
    [TestCase("BACK", ExpectedResult = true)]
    [TestCase("BACK+UP", ExpectedResult = false)]
    [TestCase("DELETE", ExpectedResult = true)]
    [TestCase("DELETE+UP", ExpectedResult = false)]
    [TestCase("RETURN", ExpectedResult = true)]
    [TestCase("RETURN+UP", ExpectedResult = false)]
    // Both are on the numpad's 5, but it isn't CENTER when it types one
    [TestCase("NUMPAD5", ExpectedResult = false)]
    [TestCase("CENTER", ExpectedResult = true)]
    [TestCase("CENTER+REP", ExpectedResult = true)]
    [TestCase("CENTER+UP", ExpectedResult = true)]
    public bool KeyTypesInInput(string macroName) {
        return ParsedKeybind.Parse(macroName).TypesInInput;
    }

    /// <summary>
    /// ANY macros get both Enters as Return, so the numpad's has to go to an INPUT control wherever Return does
    /// </summary>
    [Test]
    public void NumpadEnterTypesLikeReturn([Values] bool ctrlOrAlt, [Values] bool up) {
        Assert.That(ParsedKeybind.KeyToKeyName(Keyboard.Key.NumpadEnter), Is.EqualTo("Return"));
        Assert.That(ParsedKeybind.Types(Keyboard.Key.NumpadEnter, ctrlOrAlt, up),
            Is.EqualTo(ParsedKeybind.Types(Keyboard.Key.Return, ctrlOrAlt, up)));
    }

    /// <summary>
    /// Which macros stop BYOND 516.1689 from sending what's typed on the map to the INPUT control. One in the set is enough.
    /// </summary>
    [Test]
    [TestCase("B", ExpectedResult = true)]
    [TestCase("1", ExpectedResult = true)]
    [TestCase("B+UP", ExpectedResult = true)]
    [TestCase("B+REP", ExpectedResult = true)]
    [TestCase("SHIFT+B", ExpectedResult = true)]
    [TestCase("SHIFT+1", ExpectedResult = true)]
    [TestCase("ANY", ExpectedResult = true)]
    [TestCase("ANY+UP", ExpectedResult = true)]
    [TestCase("CTRL+B", ExpectedResult = false)]
    [TestCase("CTRL+1", ExpectedResult = false)]
    [TestCase("ALT+B", ExpectedResult = false)]
    [TestCase("CTRL+SHIFT+B", ExpectedResult = false)]
    [TestCase("SPACE", ExpectedResult = false)]
    [TestCase("RETURN", ExpectedResult = false)]
    [TestCase("BACK", ExpectedResult = false)]
    [TestCase("DELETE", ExpectedResult = false)]
    [TestCase(";", ExpectedResult = false)]
    [TestCase("NUMPAD5", ExpectedResult = false)]
    [TestCase("CENTER", ExpectedResult = false)]
    [TestCase("MULTIPLY", ExpectedResult = false)]
    [TestCase("F2", ExpectedResult = false)]
    public bool KeyKeepsTypingFromInput(string macroName) {
        return ParsedKeybind.Parse(macroName).KeepsTypingFromInput;
    }
}
