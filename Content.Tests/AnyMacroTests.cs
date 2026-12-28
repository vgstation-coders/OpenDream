using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Moq;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using OpenDreamShared.Dream;
using OpenDreamShared.Interface.DMF;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Serialization.Manager;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// The ANY and ANY+UP macros that games with keybindings of their own get every key from
/// </summary>
[TestFixture]
public sealed class AnyMacroTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    private static readonly (string Name, string Command) Any = ("Any", "down [[*]]");
    private static readonly (string Name, string Command) AnyUp = ("Any+UP", "up [[*]]");

    private readonly List<string> _commands = new();
    private Action<string>? _onCommand;
    private int _macroSetCount;
#pragma warning disable NUnit1032 // Disposing controls is obsolete
    private LineEdit _textBox = default!;
    private InputLineEdit _input = default!;
#pragma warning restore NUnit1032

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real one needs a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
    }

    [OneTimeSetUp]
    public void CreateTextBoxes() {
        // RobustUnitTest leaves it uninitialized
        IoCManager.Resolve<ISerializationManager>().Initialize();

        IoCManager.Resolve<KeyPresses>().Initialize();
        ((DummyDreamInterfaceManager)IoCManager.Resolve<IDreamInterfaceManager>()).CommandRun += command => {
            _commands.Add(WhatVerbGets(command));
            _onCommand?.Invoke(command);
        };

        var window = new Mock<IClydeWindow>();
        window.SetupGet(mock => mock.Size).Returns(new Vector2i(640, 480));
        window.SetupGet(mock => mock.RenderTarget.Size).Returns(new Vector2i(640, 480));
        window.SetupGet(mock => mock.ContentScale).Returns(Vector2.One);
        _textBox = new LineEdit();
        _input = new InputLineEdit(IoCManager.Resolve<IDreamInterfaceManager>());
        var root = IoCManager.Resolve<IUserInterfaceManager>().CreateWindowRoot(window.Object);
        root.AddChild(_textBox);
        root.AddChild(_input);
    }

    [SetUp]
    public void Reset() {
        _onCommand = null;
        Activate(CreateMacroSet(Any, AnyUp));
        IoCManager.Resolve<IUserInterfaceManager>().ReleaseKeyboardFocus();
        _input.Text = "";
        _commands.Clear();
    }

    [Test]
    public void SendsKeys() {
        Down(Keyboard.Key.Up);
        Down(Keyboard.Key.Up, isRepeat: true);
        Up(Keyboard.Key.Up);

        Assert.That(_commands, Is.EqualTo(new[] { "down North", "up North" }));
    }

    /// <summary>
    /// A player who walks while a prompt opens would keep walking if the game didn't hear of the release
    /// </summary>
    [Test]
    public void ReleaseFollowsPressIntoTextBox() {
        Down(Keyboard.Key.W);
        _textBox.GrabKeyboardFocus();
        Up(Keyboard.Key.W);

        Assert.That(_commands, Is.EqualTo(new[] { "down W", "up W" }));
    }

    /// <summary>
    /// The Enter that closes a prompt is let go after the prompt is gone
    /// </summary>
    [Test]
    public void ReleaseOfTypedKeyIsNotSent() {
        _textBox.GrabKeyboardFocus();
        Down(Keyboard.Key.Return);
        IoCManager.Resolve<IUserInterfaceManager>().ReleaseKeyboardFocus();
        Up(Keyboard.Key.Return);
        Assert.That(_commands, Is.Empty);

        Down(Keyboard.Key.Return);
        Up(Keyboard.Key.Return);
        Assert.That(_commands, Is.EqualTo(new[] { "down Return", "up Return" }));
    }

    /// <summary>
    /// What BYOND 516.1689 sends while an INPUT control has the focus. Until something is typed, keys like Shift are free.
    /// </summary>
    [TestCase(Keyboard.Key.Control, "Ctrl", false)]
    [TestCase(Keyboard.Key.Shift, "Shift", false)]
    [TestCase(Keyboard.Key.Alt, "Alt", false)]
    [TestCase(Keyboard.Key.Delete, "Delete", false)]
    [TestCase(Keyboard.Key.BackSpace, "Back", false)]
    [TestCase(Keyboard.Key.Return, "Return", false)]
    [TestCase(Keyboard.Key.Space, "Space", false)]
    [TestCase(Keyboard.Key.NumpadNum8, "Numpad8", true)]
    [TestCase(Keyboard.Key.Tab, "Tab", true)]
    public void EmptyInputLeavesKeys(Keyboard.Key key, string name, bool alsoWithText) {
        var sent = new[] { "down " + name, "up " + name };

        _input.GrabKeyboardFocus();
        Down(key);
        Up(key);
        Assert.That(_commands, Is.EqualTo(sent));

        _commands.Clear();
        _input.Text = "a";
        _input.GrabKeyboardFocus();
        Down(key);
        Up(key);
        Assert.That(_commands, Is.EqualTo(alsoWithText ? sent : []));
    }

    [Test]
    public void EmptyInputTakesLetters() {
        _input.GrabKeyboardFocus();
        Down(Keyboard.Key.R);
        Up(Keyboard.Key.R);
        Assert.That(_commands, Is.Empty);
    }

    /// <summary>
    /// The Shift of a capital is pressed in an empty control and let go in one with text
    /// </summary>
    [Test]
    public void ReleaseFollowsPressIntoTypedText() {
        _input.GrabKeyboardFocus();
        Down(Keyboard.Key.Shift);
        Type("R");
        Up(Keyboard.Key.Shift);
        Assert.That(_commands, Is.EqualTo(new[] { "down Shift", "up Shift" }));

        _commands.Clear();
        Down(Keyboard.Key.Shift);
        _input.Text = "";
        Up(Keyboard.Key.Shift);
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public void SentSpaceIsNotTyped() {
        _input.GrabKeyboardFocus();
        Down(Keyboard.Key.Space);
        Type(" ");
        Down(Keyboard.Key.Space, isRepeat: true);
        Type(" ");
        Up(Keyboard.Key.Space);
        Assert.That(_input.Text, Is.Empty);

        Type("a");
        Down(Keyboard.Key.Space);
        Type(" ");
        Up(Keyboard.Key.Space);
        Assert.That(_input.Text, Is.EqualTo("a "));
        Assert.That(_commands, Is.EqualTo(new[] { "down Space", "up Space" }));
    }

    /// <summary>
    /// Alt+Numpad4 is the code of a diamond on Windows, which comes once Alt is let go
    /// </summary>
    [TestCase("")]
    [TestCase("a")]
    public void SentAltCodeIsNotTyped(string text) {
        _input.Text = text;
        _input.GrabKeyboardFocus();
        Down(Keyboard.Key.Alt);
        Down(Keyboard.Key.NumpadNum4, alt: true);
        Up(Keyboard.Key.NumpadNum4);
        Up(Keyboard.Key.Alt);
        Type("♦");
        Assert.That(_input.Text, Is.EqualTo(text));

        _input.CursorPosition = _input.Text.Length;
        Down(Keyboard.Key.R);
        Type("r");
        Assert.That(_input.Text, Is.EqualTo(text + "r"));
    }

    /// <summary>
    /// The macro runs instead. The number row still types.
    /// </summary>
    [TestCase(Keyboard.Key.NumpadNum8, "Numpad8", "8", "")]
    [TestCase(Keyboard.Key.NumpadNum8, "Numpad8", "8", "a")]
    [TestCase(Keyboard.Key.NumpadDecimal, "Decimal", ".", "a")]
    [TestCase(Keyboard.Key.NumpadAdd, "Add", "+", "a")]
    [TestCase(Keyboard.Key.NumpadSubtract, "Subtract", "-", "a")]
    [TestCase(Keyboard.Key.NumpadMultiply, "Multiply", "*", "a")]
    [TestCase(Keyboard.Key.NumpadDivide, "Divide", "/", "a")]
    public void SentNumpadKeyIsNotTyped(Keyboard.Key key, string name, string character, string text) {
        Focus(text);
        Down(key);
        Type(character);
        Up(key);
        Assert.That(_input.Text, Is.EqualTo(text));
        Assert.That(_commands, Is.EqualTo(new[] { "down " + name, "up " + name }));

        Down(Keyboard.Key.Num8);
        Type("8");
        Assert.That(_input.Text, Is.EqualTo(text + "8"));
    }

    [TestCase("NUMPAD8", "")]
    [TestCase("NUMPAD8+UP", "8")]
    [TestCase("Any+UP", "8")]
    public void NumpadKeyIsTypedUnlessMacroRunsOnPress(string macroName, string expected) {
        var macros = CreateMacroSet((macroName, "x"));
        Activate(macros);
        Focus("");
        Down(Keyboard.Key.NumpadNum8);

        // Tests have no window that tells the text box of the bindings on a key
        if (macros.Macros.Values.Single().Binding is { } binding) {
            var macroSets = IoCManager.Resolve<IDreamInterfaceManager>().MacroSets;
            var args = new GUIBoundKeyEventArgs(binding.Function, BoundKeyState.Down, default, false, default, default);
            macroSets["test"] = macros;
            typeof(InputLineEdit).GetMethod("KeyBindDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_input, [args]);
            macroSets.Clear();
        }

        Type("8");
        Up(Keyboard.Key.NumpadNum8);
        Assert.That(_input.Text, Is.EqualTo(expected));
    }

    /// <summary>
    /// The expected values are what BYOND 516.1689 gives. The name is put in with quotes around it, unless it has some.
    /// </summary>
    [TestCase("[[*]]", Keyboard.Key.BackSlash, "\\")]
    [TestCase("\"[[*]]\"", Keyboard.Key.BackSlash, "\\")]
    [TestCase("\"[[*]]\"", Keyboard.Key.Apostrophe, "'")]
    [TestCase("\"[[*]]\"", Keyboard.Key.W, "W")]
    [TestCase("\"key:[[*]]\"", Keyboard.Key.W, "key:\"W\"\"")]
    [TestCase("\"key:[[*]]\"", Keyboard.Key.BackSlash, "key:\"\\\"\"")]
    [TestCase("\"[[*]]:key\"", Keyboard.Key.BackSlash, "\"\\\":key\"")]
    [TestCase("\"a [[*]] b\"", Keyboard.Key.BackSlash, "a \"\\\" b")]
    [TestCase("key:[[*]]", Keyboard.Key.BackSlash, "key:\"\\\"")]
    public void VerbGetsKey(string argument, Keyboard.Key key, string expected) {
        Activate(CreateMacroSet(("Any", $"down {argument}")));
        Down(key);
        Up(key);

        Assert.That(_commands, Is.EqualTo(new[] { "down " + expected }));
    }

    /// <summary>
    /// A macro can move the focus before the other macros on its key hear of the press
    /// </summary>
    [Test]
    public void ReleaseIsSentAfterMacroMovesFocus([Values] bool anyFirst, [Values] bool changesMacroSet) {
        var explicitUp = ("W+UP", "up explicit-W");
        Activate(anyFirst ? CreateMacroSet(Any, AnyUp, explicitUp) : CreateMacroSet(explicitUp, AnyUp, Any));
        var otherMacroSet = CreateMacroSet(AnyUp, explicitUp);
        _onCommand = command => {
            if (!command.StartsWith("down"))
                return;

            _input.GrabKeyboardFocus();
            if (changesMacroSet)
                Activate(otherMacroSet);
        };

        Down(Keyboard.Key.W);
        Up(Keyboard.Key.W);
        Assert.That(_commands, Is.EquivalentTo(new[] { "down W", "up W", "up explicit-W" }));
    }

    [Test]
    public void CenterLeavesNumpadFiveToInput([Values] bool waiting) {
        // The default skin has Center+REP, not Numpad5. NumLock on produces a text event.
        var macros = CreateMacroSet(("Center+REP", ".center"));
        Activate(macros);
        if (waiting)
            _input.WaitForTyping();
        else
            _input.StartTyping();

        var sets = IoCManager.Resolve<IDreamInterfaceManager>().MacroSets;
        sets["test"] = macros;
        try {
            Down(Keyboard.Key.NumpadNum5);
            var binding = macros.Macros.Values.Single().Binding!;
            var args = new GUIBoundKeyEventArgs(binding.Function, BoundKeyState.Down, default, false, default, default);
            typeof(InputLineEdit).GetMethod("KeyBindDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_input, [args]);
            Type("5");
            Up(Keyboard.Key.NumpadNum5);
            Assert.That(_input.Text, Is.EqualTo("5"));
        } finally {
            sets.Remove("test");
        }
    }

    [Test]
    public void SecondShiftWhileTypingDoesNotLoseFirstShiftRelease() {
        var input = IoCManager.Resolve<IInputManager>();
        const int leftShift = 225, rightShift = 229; // SDL scancodes
        Focus("");
        input.KeyDown(new KeyEventArgs(Keyboard.Key.Shift, false, false, false, true, false, leftShift));
        Down(Keyboard.Key.A);
        Type("A");
        Up(Keyboard.Key.A);
        input.KeyDown(new KeyEventArgs(Keyboard.Key.Shift, false, false, false, true, false, rightShift));
        input.KeyUp(new KeyEventArgs(Keyboard.Key.Shift, false, false, false, true, false, leftShift));
        input.KeyUp(new KeyEventArgs(Keyboard.Key.Shift, false, false, false, false, false, rightShift));

        Assert.That(_commands, Is.EqualTo(new[] { "down Shift", "up Shift" }));
    }

    /// <summary>
    /// Both keys with one name held at once, as BYOND 516.1689 has it: the macros hear of one press. The release comes with the
    /// last Shift or Ctrl, but with the first Enter.
    /// </summary>
    [TestCase(Keyboard.Key.Shift, 225, 229, "down Shift, first, up Shift, last")]
    [TestCase(Keyboard.Key.Control, 224, 228, "down Ctrl, first, up Ctrl, last")]
    [TestCase(Keyboard.Key.Return, 40, 88, "down Return, up Return, first, last")]
    public void KeysThatShareANameAreOne(Keyboard.Key key, int scanCode, int otherScanCode, string expected) {
        foreach (var releases in new[] { new[] { scanCode, otherScanCode }, [otherScanCode, scanCode] }) {
            _commands.Clear();
            Press(key, scanCode);
            Press(key, otherScanCode);
            Release(key, releases[0]);
            _commands.Add("first");
            Release(key, releases[1]);
            _commands.Add("last");
            Assert.That(string.Join(", ", _commands), Is.EqualTo(expected));
        }
    }

    [Test]
    public void ExplicitReleaseComesWithTheLastShift() {
        Activate(CreateMacroSet(("Shift+UP", "up explicit")));
        Press(Keyboard.Key.Shift, 225);
        Press(Keyboard.Key.Shift, 229);
        Release(Keyboard.Key.Shift, 225);
        Assert.That(_commands, Is.Empty);

        Release(Keyboard.Key.Shift, 229);
        Assert.That(_commands, Is.EqualTo(new[] { "up explicit" }));
    }

    /// <summary>
    /// Enter opens or closes a prompt while the numpad's one is held as well
    /// </summary>
    [TestCase(true, false, "down Return, up Return")]
    [TestCase(false, true, "down Return, up Return")]
    [TestCase(true, true, "")]
    public void EnterThatIsHeldAcrossAPromptIsLetGoOfOnce(bool firstIsTyped, bool secondIsTyped, string expected) {
        MoveFocus(firstIsTyped);
        Press(Keyboard.Key.Return, 40);
        MoveFocus(secondIsTyped);
        Press(Keyboard.Key.Return, 88);
        Release(Keyboard.Key.Return, 40);
        Release(Keyboard.Key.Return, 88);
        Assert.That(string.Join(", ", _commands), Is.EqualTo(expected));

        // Neither is held anymore
        _commands.Clear();
        MoveFocus(false);
        Down(Keyboard.Key.Return);
        Up(Keyboard.Key.Return);
        Assert.That(_commands, Is.EqualTo(new[] { "down Return", "up Return" }));

        void MoveFocus(bool typing) {
            if (typing)
                _textBox.GrabKeyboardFocus();
            else
                IoCManager.Resolve<IUserInterfaceManager>().ReleaseKeyboardFocus();
        }
    }

    [TestCase("CTRL+ANY")]
    [TestCase("ANY+REP")]
    [TestCase("B+REP+UP")]
    public void InvalidWinsetMacroDoesNotAbortMacroSet(string name) {
        var param = ParamsHelpers.EnumerateWinsetParams($"name={name}").Single();
        string key = DMFParser.ElementWinSetValue(param.Value);
        Assert.That(key, Is.EqualTo(name.Replace('+', ' ')));
        Assert.DoesNotThrow(() => Activate(CreateMacroSet((key, "invalid"), Any)));

        Down(Keyboard.Key.B);
        Up(Keyboard.Key.B);
        Assert.That(_commands, Is.EqualTo(new[] { "down B" }));
    }

    [Test]
    public void SentSpaceStaysSuppressedAcrossModifier() {
        Focus("");
        Down(Keyboard.Key.Space);
        Type(" ");
        Down(Keyboard.Key.Shift);
        Up(Keyboard.Key.Shift);
        Down(Keyboard.Key.Space, isRepeat: true);
        Type(" ");
        Up(Keyboard.Key.Space);

        Assert.That(_input.Text, Is.Empty);

        // The next key types as usual, also while the last one is still held
        Down(Keyboard.Key.Space);
        Type(" ");
        Down(Keyboard.Key.R);
        Type("r");
        Up(Keyboard.Key.Space);
        Up(Keyboard.Key.R);
        Assert.That(_input.Text, Is.EqualTo("r"));
    }

    private InterfaceMacroSet CreateMacroSet(params (string Name, string Command)[] macros) {
        // Macros stay bound, so those of each test go by another name
        var skin = $"macro \"test{_macroSetCount++}\"\n" + string.Concat(macros.Select(macro =>
            $"\telem\n\t\tname = \"{macro.Name}\"\n\t\tcommand = \"{macro.Command.Replace("\"", "\\\"")}\"\n"));
        var parser = new DMFParser(new DMFLexer(skin), IoCManager.Resolve<ISerializationManager>());
        var descriptor = parser.Interface().MacroSetDescriptors.Single();
        Assert.That(parser.Errors, Is.Empty);

        return new InterfaceMacroSet(descriptor, IoCManager.Resolve<IInputManager>(), IoCManager.Resolve<IUserInterfaceManager>());
    }

    /// <summary>
    /// The command with its argument as the verb gets it, without the quotes it's written in
    /// </summary>
    private static string WhatVerbGets(string command) {
        if (command.Split(' ', 2) is not [var verb, var argument])
            return command;

        VerbSystem.VerbArg[] arguments = [new() { Name = "key", Types = DreamValueType.Text }];
        Assert.That(CommandArguments.TryParse(argument, arguments, false, out var values, out _), command);
        return $"{verb} {values.Single()}";
    }

    private static void Activate(InterfaceMacroSet macros) => InterfaceMacroSet.SetActive(IoCManager.Resolve<IInputManager>(), macros);

    private void Focus(string text) {
        _input.Text = text;
        _input.GrabKeyboardFocus();
        _input.CursorPosition = text.Length;
    }

    private void Type(string text) {
        var args = new GUITextEnteredEventArgs(_input, new TextEnteredEventArgs(text));
        typeof(InputLineEdit).GetMethod("TextEntered", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_input, [args]);
    }

    private static void Press(Keyboard.Key key, int scanCode) {
        IoCManager.Resolve<IInputManager>().KeyDown(new KeyEventArgs(key, false, false, false, false, false, scanCode));
    }

    private static void Release(Keyboard.Key key, int scanCode) {
        IoCManager.Resolve<IInputManager>().KeyUp(new KeyEventArgs(key, false, false, false, false, false, scanCode));
    }

    private static void Down(Keyboard.Key key, bool isRepeat = false, bool alt = false) {
        IoCManager.Resolve<IInputManager>().KeyDown(new KeyEventArgs(key, isRepeat, alt, false, false, false, 0));
    }

    private static void Up(Keyboard.Key key) {
        IoCManager.Resolve<IInputManager>().KeyUp(new KeyEventArgs(key, false, false, false, false, false, 0));
    }
}
