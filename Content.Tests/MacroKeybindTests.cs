using System;
using System.Linq;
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
    [TestCase("SHIFT", ExpectedResult = true)]
    [TestCase("CTRL+UP", ExpectedResult = true)]
    [TestCase("CTRL+A", ExpectedResult = false)]
    [TestCase("CTRL+A+UP", ExpectedResult = false)]
    [TestCase("ALT+1", ExpectedResult = false)]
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
    /// No key that types a character may run macros while the player types
    /// </summary>
    [Test]
    public void PunctuationTypesInInput() {
        Assert.Multiple(() => {
            foreach (string name in new[] { ";", ",", ".", "`", "/", "\\", "[", "]", "'", "=", "-" })
                Assert.That(ParsedKeybind.Parse(name).TypesInInput, Is.True, name);
        });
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

    /// <summary>
    /// winset(src, "id", "parent=macro;name=Any+UP") gives the macro the name "Any UP", as an unquoted + is a space
    /// </summary>
    [Test]
    [TestCase("Any UP", "ANY+UP")]
    [TestCase("SHIFT F2", "SHIFT+F2")]
    [TestCase("CTRL SHIFT F1 REP", "CTRL+SHIFT+F1+REP")]
    public void SpacesSeparateLikePlus(string spaced, string written) {
        Assert.That(ParsedKeybind.Parse(spaced), Is.EqualTo(ParsedKeybind.Parse(written)));
    }

    [Test]
    [TestCase("")]
    [TestCase("+")]
    [TestCase("NOTAKEY")]
    public void InvalidNamesThrow(string name) {
        Assert.That(() => ParsedKeybind.Parse(name), Throws.Exception.With.Message.StartsWith("Invalid keybind"));
    }

    /// <summary>
    /// The names BYOND puts in place of an ANY macro's [[*]]. The server compares them case-sensitively, while a
    /// skin can write them in any case.
    /// </summary>
    [Test]
    public void KeyNamesMatchByond() {
        string[] names = [
            "A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M",
            "N", "O", "P", "Q", "R", "S", "T", "U", "V", "W", "X", "Y", "Z",
            "0", "1", "2", "3", "4", "5", "6", "7", "8", "9",
            "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12", "F13", "F14", "F15",
            "F16", "F17", "F18", "F19", "F20", "F21", "F22", "F23", "F24",
            "Numpad0", "Numpad1", "Numpad2", "Numpad3", "Numpad4", "Numpad5", "Numpad6", "Numpad7", "Numpad8", "Numpad9",
            "North", "South", "East", "West", "Northwest", "Southwest", "Northeast", "Southeast",
            "Return", "Escape", "Tab", "Space", "Back", "Insert", "Delete", "Pause", "LWin", "RWin", "Apps", "Capslock", "Scroll", "Help",
            "Multiply", "Add", "Subtract", "Divide", "Decimal", "Shift", "Ctrl", "Alt",
            ";", ",", ".", "`", "/", "\\", "[", "]", "'", "=", "-"
        ];

        Assert.Multiple(() => {
            foreach (string name in names) {
                foreach (string written in new[] { name, name.ToUpperInvariant(), name.ToLowerInvariant() }) {
                    var key = ParsedKeybind.Parse(written).Key;

                    Assert.That(key, Is.Not.Null, written);
                    Assert.That(ParsedKeybind.KeyToKeyName(key!.Value), Is.EqualTo(name), written);
                }
            }

            // No key has a name that isn't listed above
            Assert.That(Enum.GetValues<Keyboard.Key>().Distinct().Select(ParsedKeybind.KeyToKeyName).OfType<string>(),
                Is.EquivalentTo(names));
        });
    }

    /// <summary>
    /// The macro is logged and skipped then
    /// </summary>
    [TestCase("ANY+REP")]
    [TestCase("CTRL ANY")]
    [TestCase("B+REP+UP")]
    [TestCase("REP UP B")]
    public void InvalidCombinationIsRejected(string name) {
        Assert.Throws<Exception>(() => ParsedKeybind.Parse(name));
    }
}
