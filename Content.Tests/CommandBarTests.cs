using System.Linq;
using System.Reflection;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using OpenDreamShared.Dream;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// The INPUT control that commands are typed in, at the bottom of vgstation13's window
/// </summary>
[TestFixture]
public sealed class CommandBarTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    private const string Skin = """
                                macro "letters"
                                	elem
                                		name = "B"
                                		command = "x"
                                	elem
                                		name = "SPACE"
                                		command = "x"
                                macro "others"
                                	elem
                                		name = "SPACE"
                                		command = "x"
                                	elem
                                		name = "DELETE"
                                		command = "x"
                                	elem
                                		name = "SHIFT"
                                		command = "x"
                                	elem
                                		name = ";"
                                		command = "x"
                                	elem
                                		name = "WEST"
                                		command = "x"
                                	elem
                                		name = "CTRL+A"
                                		command = "x"
                                window "main"
                                	elem "main"
                                		type = MAIN
                                		size = 640x480
                                	elem "input"
                                		type = INPUT
                                		size = 640x20
                                	elem "chat"
                                		type = INPUT
                                		size = 640x20
                                		command = "say \""
                                	elem "field"
                                		type = INPUT
                                		size = 640x20
                                		no-command = true
                                	elem "prefixed"
                                		type = INPUT
                                		size = 640x20
                                		command = "!say \""
                                """;

    private InterfaceDescriptor _skin = default!;

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real one needs a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
    }

    [OneTimeSetUp]
    public void ParseSkin() {
        // RobustUnitTest leaves it uninitialized
        IoCManager.Resolve<ISerializationManager>().Initialize();

        var parser = new DMFParser(new DMFLexer(Skin), IoCManager.Resolve<ISerializationManager>());
        _skin = parser.Interface();
        Assert.That(parser.Errors, Is.Empty);
    }

    private InputLineEdit CreateInput(string name = "input") {
        var window = new ControlWindow(_skin.WindowDescriptors.Single());
        window.CreateChildControls();
        return (InputLineEdit)window.ChildControls.Single(control => control.Id.Value == name).UIElement;
    }

    private InterfaceMacroSet CreateMacroSet(string name) {
        return new InterfaceMacroSet(_skin.MacroSetDescriptors.Single(set => set.Id.Value == name),
            IoCManager.Resolve<IInputManager>(), IoCManager.Resolve<IUserInterfaceManager>());
    }

    [Test]
    public void LettersInMacroSetKeepTypingFromInput() {
        Assert.That(CreateMacroSet("letters").LeavesTypingToInput, Is.False);
        Assert.That(CreateMacroSet("others").LeavesTypingToInput, Is.True);
    }

    /// <summary>
    /// Until the player types, the macros run as they do with the map focused
    /// </summary>
    [Test]
    public void MacrosRunWhileWaitingForTyping() {
        var input = CreateInput();
        var macros = CreateMacroSet("others").Macros.Values;

        input.WaitForTyping();
        Assert.That(macros.Where(macro => macro.WorksIn(input)).Select(macro => ((MacroDescriptor)macro.ElementDescriptor).Name.Value),
            Is.EqualTo(new[] { "SPACE", "DELETE", "SHIFT", "WEST", "CTRL+A" }));

        input.StartTyping();
        input.Text = "a";
        Assert.That(macros.Where(macro => macro.WorksIn(input)).Select(macro => ((MacroDescriptor)macro.ElementDescriptor).Name.Value),
            Is.EqualTo(new[] { "WEST", "CTRL+A" }));
    }

    /// <summary>
    /// With nothing in it there's nothing for Delete, Space or Shift to do, so BYOND runs their macros. "B" is typed.
    /// </summary>
    [Test]
    public void MacrosRunWhileEmpty() {
        var input = CreateInput();
        var macros = CreateMacroSet("letters").Macros.Values;

        input.StartTyping();
        Assert.That(macros.Where(macro => macro.WorksIn(input)).Select(macro => ((MacroDescriptor)macro.ElementDescriptor).Name.Value),
            Is.EqualTo(new[] { "SPACE" }));
    }

    /// <summary>
    /// Escape takes the focus off a text box before it closes a menu. The player doesn't know that a waiting one has it.
    /// </summary>
    [Test]
    public void EscapePassesWaitingInput() {
        var input = CreateInput();

        input.WaitForTyping();
        Assert.That(TakesEscape(input), Is.False);

        input.StartTyping();
        Assert.That(TakesEscape(input), Is.True);
    }

    private static bool TakesEscape(InputLineEdit input) {
        var args = new GUIBoundKeyEventArgs(EngineKeyFunctions.TextReleaseFocus, BoundKeyState.Down, default, false, default, default);
        typeof(InputLineEdit).GetMethod("KeyBindDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(input, new object[] { args });
        return args.Handled;
    }

    /// <summary>
    /// Vanishing without a word made it look as if the command was run
    /// </summary>
    [Test]
    public void InvalidCommandStays() {
        var interfaceManager = (DummyDreamInterfaceManager)IoCManager.Resolve<IDreamInterfaceManager>();
        var input = CreateInput();

        input.Text = "say hello";
        interfaceManager.UnderstandsCommands = false;
        input.ForceSubmitText();
        Assert.That(input.Text, Is.EqualTo("say hello"));

        input.Text = "say \"hello";
        interfaceManager.UnderstandsCommands = true;
        input.ForceSubmitText();
        Assert.That(input.Text, Is.Empty);
    }

    // ~ stands for Backspace
    [TestCase("", "say hello", "Say \"hello")]
    [TestCase("", "sa hello", "Say \"hello")]
    [TestCase("", "say ;hello", "Say \";hello")]
    [TestCase("", "say :h hello", "Say \":h hello")]
    [TestCase("", "num 5", "num 5")]
    // The quote typed from habit, which BYOND puts in the message
    [TestCase("", "say \"hello\"", "Say \"hello\"")]
    [TestCase("", "say \"", "Say \"")]
    [TestCase("", "say \"\"hi\" he said", "Say \"\"hi\" he said")]
    [TestCase("", "say ~\"hello", "Say \"hello")]
    [TestCase("", "say ~\"\"hello", "Say \"\"hello")]
    [TestCase("", "say a~\"", "Say \"\"")]
    [TestCase("", "say ~~ hello", "Say \"hello")]
    // Set by a winset or a button, where the quote is already there
    [TestCase("say \"", "hello there", "say \"hello there")]
    [TestCase("say \"", " hello", "say \" hello")]
    [TestCase("say \"", "\"hello", "say \"\"hello")]
    [TestCase("say ", "hello there", "say hello there")]
    [TestCase("say ", "\"hello there", "say \"hello there")]
    public void SpaceCompletesCommand(string before, string typed, string expected) {
        ((DummyDreamInterfaceManager)IoCManager.Resolve<IDreamInterfaceManager>()).Verbs = Verbs;
        var input = CreateInput();

        input.Text = before;
        Type(input, typed);
        Assert.That(input.Text, Is.EqualTo(expected));
        Assert.That(input.CursorPosition, Is.EqualTo(expected.Length));
    }

    [Test]
    public void SpaceInMiddleOfTextStays() {
        ((DummyDreamInterfaceManager)IoCManager.Resolve<IDreamInterfaceManager>()).Verbs = Verbs;
        var input = CreateInput();

        input.Text = "sayhello";
        input.CursorPosition = input.SelectionStart = 3;
        Type(input, " ");
        Assert.That(input.Text, Is.EqualTo("say hello"));

        input.Text = "say";
        input.CursorPosition = 3;
        input.SelectionStart = 1;
        Type(input, " ");
        Assert.That(input.Text, Is.EqualTo("s "));
    }

    /// <summary>
    /// The added quote that was sent with the last command has nothing to do with one that a button puts there
    /// </summary>
    [Test]
    public void AddedQuoteIsForgottenWhenSent() {
        ((DummyDreamInterfaceManager)IoCManager.Resolve<IDreamInterfaceManager>()).Verbs = Verbs;
        var input = CreateInput();

        Type(input, "say ");
        input.ForceSubmitText();
        input.Text = "Say \"";
        Type(input, "\"hello");
        Assert.That(input.Text, Is.EqualTo("Say \"\"hello"));
    }

    /// <summary>
    /// What is typed in these isn't the name of a command
    /// </summary>
    [TestCase("chat", "say ")]
    [TestCase("field", "say ")]
    [TestCase("prefixed", "say \"say ")]
    public void OtherInputsDoNotComplete(string name, string expected) {
        ((DummyDreamInterfaceManager)IoCManager.Resolve<IDreamInterfaceManager>()).Verbs = Verbs;
        var input = CreateInput(name);

        Type(input, "say ");
        Assert.That(input.Text, Is.EqualTo(expected));
    }

    private static VerbSystem.VerbInfo[] Verbs => [
        new() { Name = "Say", Arguments = [new() { Name = "message", Types = DreamValueType.Text }] },
        new() { Name = "num", Arguments = [new() { Name = "number", Types = DreamValueType.Num }] }
    ];

    private static void Type(InputLineEdit input, string text) {
        foreach (var character in text) {
            if (character == '~') {
                input.Text = input.Text[..^1];
                continue;
            }

            var args = new GUITextEnteredEventArgs(input, new TextEnteredEventArgs(character.ToString()));
            typeof(InputLineEdit).GetMethod("TextEntered", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(input, new object[] { args });
        }
    }
}
