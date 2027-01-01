using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.PlayerMacros;
using OpenDreamRuntime;
using OpenDreamRuntime.Objects.Types;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Shared.ContentPack;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Utility;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// The macros that players make themselves, and the files BYOND keeps them in. What runs was measured in BYOND 516.1689.
/// </summary>
[TestFixture]
public sealed class PlayerMacroTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    private const string GameMacros = """
                                      macro "macro"
                                      	elem
                                      		name = "F5"
                                      		command = "game"
                                      	elem
                                      		name = "F6+UP"
                                      		command = "game"
                                      	elem
                                      		name = "Any"
                                      		command = "game"
                                      """;

    private readonly List<string> _ran = new();
    private InterfaceMacroSet _macroSet = default!;

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real one needs a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
    }

    [OneTimeSetUp]
    public void Setup() {
        // RobustUnitTest leaves it uninitialized
        IoCManager.Resolve<ISerializationManager>().Initialize();

        ((DummyDreamInterfaceManager)IoCManager.Resolve<IDreamInterfaceManager>()).CommandRun += _ran.Add;
    }

    [SetUp]
    public void EmptyUserData() {
        // There's none in a unit test, and only the engine can set it
        var resourceManager = IoCManager.Resolve<IResourceManager>();
        resourceManager.GetType().GetProperty(nameof(IResourceManager.UserData))!.DeclaringType!
            .GetProperty(nameof(IResourceManager.UserData))!.SetValue(resourceManager, new VirtualWritableDirProvider());
    }

    [SetUp]
    public void CreateMacroSet() {
        var parser = new DMFParser(new DMFLexer(GameMacros), IoCManager.Resolve<ISerializationManager>());

        _ran.Clear();
        _macroSet = new InterfaceMacroSet(parser.Interface().MacroSetDescriptors.Single(),
            IoCManager.Resolve<IInputManager>(), IoCManager.Resolve<IUserInterfaceManager>());
    }

    [TearDown]
    public void ShutDownMacroSet() {
        _macroSet.SetPlayerMacros([]);
        _macroSet.Shutdown();
    }

    private static PlayerMacroFile.Result Read(string text, out List<PlayerMacro> macros) {
        return PlayerMacroFile.Read(text, false, IoCManager.Resolve<ISerializationManager>(), out macros);
    }

    /// <summary>Which of the player's macros were given a key, by their commands</summary>
    private string[] GetWorking(params (string Name, string Command)[] macros) {
        _macroSet.SetPlayerMacros(macros.Select(macro => PlayerMacro.FromName(macro.Name, macro.Command, false)));

        return IoCManager.Resolve<IInputManager>().AllBindings
            .Select(binding => _macroSet.FindMacro(binding.Function))
            .Where(macro => macro != null && macro.Command != "game")
            .Select(macro => macro!.Command)
            .Order()
            .ToArray();
    }

    [Test]
    public void ReadsByondFile() {
        var result = Read("macro \r\n\telem \r\n\t\tname = \"CTRL+SHIFT+Q\"\r\n\t\tcommand = \"Rest\\nSay \\\"*spin\"\r\n" +
                          "\telem \r\n\t\tname = \"`+UP\"\r\n\t\tcommand = \"a\\\\b\"\r\n" +
                          "\telem \r\n\t\tname = \"F9+REP\"\r\n\t\tcommand = \"Me 'hi'\"\r\n" +
                          "\telem \r\n\t\tname = \"F10\"\r\n", out var macros);

        Assert.That(result, Is.EqualTo(PlayerMacroFile.Result.Ok));
        Assert.That(macros.Select(macro => (macro.Key, macro.Trigger, macro.Command)), Is.EqualTo(new[] {
            ("CTRL+SHIFT+Q", MacroTrigger.Press, "Rest\nSay \"*spin"),
            ("`", MacroTrigger.Release, "a\\b"),
            ("F9", MacroTrigger.Hold, "Me 'hi'"),
            ("F10", MacroTrigger.Press, "") // Without a command
        }));
    }

    [TestCase("macro \r\n\r\n", PlayerMacroFile.Result.Ok)] // What BYOND writes for a player without any
    [TestCase("", PlayerMacroFile.Result.Ok)]
    [TestCase("macro \"macro\"\n\telem\n\t\tname = \"A\"\n\t\tcommand = \"x\"\nwindow \"main\"\n\telem \"main\"\n\t\ttype = MAIN\n", PlayerMacroFile.Result.Skin)]
    [TestCase("macro \n\telem \n\t\tcommand = \"x\"\n", PlayerMacroFile.Result.Unreadable)]
    [TestCase("Hello there", PlayerMacroFile.Result.Unreadable)]
    [TestCase("\0\x1\x2", PlayerMacroFile.Result.Unreadable)]
    public void TellsOtherFilesApart(string text, object expected) {
        Assert.That(Read(text, out var macros), Is.EqualTo(expected));
        Assert.That(macros, Is.Empty);
    }

    [TestCase("Say \"\\o/ \"quotes\" \\n\"")]
    [TestCase("Rest\nsay \"*spin\n\tMe é")]
    [TestCase("")]
    public void WritesWhatItReads(string command) {
        var written = PlayerMacroFile.Write([PlayerMacro.FromName("CTRL+\\+REP", command, false)]);

        Assert.That(Read(written, out var macros), Is.EqualTo(PlayerMacroFile.Result.Ok));
        Assert.That(macros.Single().Name, Is.EqualTo("CTRL+\\+REP"));
        Assert.That(macros.Single().Command, Is.EqualTo(command));
    }

    /// <summary>
    /// The game's macros go before the player's on the same key. A key's press and its release are separate.
    /// </summary>
    [TestCase("F5", ExpectedResult = false)]
    [TestCase("f5", ExpectedResult = false)]
    [TestCase("F5+REP", ExpectedResult = false)]
    [TestCase("F5+UP", ExpectedResult = true)]
    [TestCase("CTRL+F5", ExpectedResult = true)]
    [TestCase("F6", ExpectedResult = true)]
    [TestCase("F6+UP", ExpectedResult = false)]
    [TestCase("F7", ExpectedResult = true)] // The game's ANY macro doesn't count
    [TestCase("NOTAKEY", ExpectedResult = false)]
    [TestCase("", ExpectedResult = false)]
    [TestCase("F7+UP+REP+CTRL+ANY", ExpectedResult = false)]
    public bool GameKeysAreTaken(string name) {
        return GetWorking((name, "mine")).Length == 1;
    }

    [Test]
    public void FirstOnKeyWorks() {
        Assert.That(GetWorking(("F8", "first"), ("F8+REP", "second"), ("F8+UP", "third")), Is.EqualTo(new[] { "first", "third" }));
    }

    /// <summary>
    /// Commands are only on a line of their own, not after a semicolon
    /// </summary>
    [Test]
    public void RunsEachLine() {
        var inputManager = IoCManager.Resolve<IInputManager>();

        _macroSet.SetPlayerMacros([PlayerMacro.FromName("F8", "one;still one\n\n  two \"2", false)]);
        var function = inputManager.AllBindings.Single(binding => _macroSet.FindMacro(binding.Function) is { Command: not "game" }).Function;
        inputManager.GetInputCommand(function)!.Enabled(null);

        Assert.That(_ran, Is.EqualTo(new[] { "one;still one", "  two \"2" }));
    }

    /// <summary>
    /// The server repeats a single verb while the key is held. Anything else runs again each time the key repeats.
    /// </summary>
    [TestCase("Rest", ExpectedResult = "Rest")]
    [TestCase("Say \"a", ExpectedResult = "Say \"a|Say \"a")]
    [TestCase("Rest\nSay \"a", ExpectedResult = "Rest|Say \"a|Rest|Say \"a")]
    [TestCase(".screenshot auto", ExpectedResult = ".screenshot auto")]
    public string HeldKeyRepeatsCommands(string command) {
        var inputManager = IoCManager.Resolve<IInputManager>();

        _macroSet.SetPlayerMacros([PlayerMacro.FromName("F8+REP", command, false)]);
        var binding = inputManager.AllBindings.Single(binding => _macroSet.FindMacro(binding.Function) is { Command: not "game" });
        var handler = inputManager.GetInputCommand(binding.Function)!;

        handler.Enabled(null);
        if (binding.CanRepeat) // Or the engine ignores the key's repeats
            handler.Enabled(null);
        handler.Disabled(null);
        return string.Join('|', _ran);
    }

    [Test]
    public void MacroWithoutCommandLeavesKeyFree() {
        Assert.That(GetWorking(("F8", ""), ("F8", "second")), Is.EqualTo(new[] { "second" }));
    }

    [Test]
    public void ChangedMacrosReplaceOldOnes() {
        Assert.That(GetWorking(("F8", "old"), ("F9", "old")), Is.EqualTo(new[] { "old", "old" }));
        Assert.That(GetWorking(("F8", "new")), Is.EqualTo(new[] { "new" }));
        Assert.That(GetWorking(), Is.Empty);
    }

    /// <summary>
    /// One that a winset() adds while playing takes its key from the player's
    /// </summary>
    [Test]
    public void NewGameMacroTakesKey() {
        GetWorking(("F8", "mine"));
        Assert.That(_macroSet.HasPlayerMacroOn(Keyboard.Key.F8), Is.True);

        _macroSet.AddChild(new MacroDescriptor("new", "F8", "game"));
        Assert.That(_macroSet.HasPlayerMacroOn(Keyboard.Key.F8), Is.False);
    }

    /// <summary>
    /// As with the game's own, one on a letter keeps what's typed on the map from the command bar
    /// </summary>
    [Test]
    public void LetterKeepsTypingFromInput() {
        var parser = new DMFParser(new DMFLexer("macro \"empty\"\n"), IoCManager.Resolve<ISerializationManager>());
        var macroSet = new InterfaceMacroSet(parser.Interface().MacroSetDescriptors.Single(),
            IoCManager.Resolve<IInputManager>(), IoCManager.Resolve<IUserInterfaceManager>());

        macroSet.SetPlayerMacros([PlayerMacro.FromName("F8", "mine", false)]);
        Assert.That(macroSet.LeavesTypingToInput, Is.True);
        macroSet.SetPlayerMacros([PlayerMacro.FromName("B", "mine", false)]);
        Assert.That(macroSet.LeavesTypingToInput, Is.False);
        macroSet.SetPlayerMacros([]);
        Assert.That(macroSet.LeavesTypingToInput, Is.True);
    }

    /// <summary>
    /// CONTROL_FREAK_ALL is 1, CONTROL_FREAK_SKIN is 2 and CONTROL_FREAK_MACROS is 4
    /// </summary>
    [TestCase(0, ExpectedResult = true)]
    [TestCase(1, ExpectedResult = false)]
    [TestCase(2, ExpectedResult = true)]
    [TestCase(3, ExpectedResult = false)]
    [TestCase(4, ExpectedResult = false)]
    [TestCase(5, ExpectedResult = true)]
    public bool ControlFreakTurnsThemOff(int controlFreak) {
        return DreamObjectClient.LetsPlayerUseMacros(new DreamValue(controlFreak));
    }

    [Test]
    public void KeepsMacrosOfEachGame() {
        var manager = IoCManager.Resolve<PlayerMacroManager>();

        manager.JoinGame("Author.one", "", true);
        manager.Add(PlayerMacro.FromName("F8", "everywhere", true));
        manager.Add(PlayerMacro.FromName("F8", "only one", false));
        // This game's go first
        Assert.That(manager.Active.Select(macro => macro.Command), Is.EqualTo(new[] { "only one", "everywhere" }));

        manager.JoinGame("Author.two", "", true);
        Assert.That(manager.Active.Select(macro => macro.Command), Is.EqualTo(new[] { "everywhere" }));

        manager.LeaveGame();
        Assert.That(manager.Macros, Is.Empty);

        manager.JoinGame("author.ONE", "", false); // client.control_freak turned them off
        Assert.That(manager.Macros, Has.Count.EqualTo(2));
        Assert.That(manager.Active, Is.Empty);
        manager.JoinGame("author.ONE", "", true);
        Assert.That(manager.Active.Select(macro => macro.Command), Is.EqualTo(new[] { "only one", "everywhere" }));
    }

    [Test]
    public void ImportsEachMacroOnce() {
        const string file = "macro \n\telem \n\t\tname = \"F8\"\n\t\tcommand = \"a\"\n\telem \n\t\tname = \"F9\"\n\t\tcommand = \"b\"\n";
        var manager = IoCManager.Resolve<PlayerMacroManager>();

        manager.JoinGame("Author.import", "", true);
        Assert.That(manager.Import(file, out var found, out var added), Is.EqualTo(PlayerMacroFile.Result.Ok));
        Assert.That((found, added), Is.EqualTo((2, 2)));

        manager.Macros[^1].ForAllGames = true; // Still the same macro
        manager.Import(file, out found, out added);
        Assert.That((found, added), Is.EqualTo((2, 0)));
    }

    /// <summary>
    /// Saving one game's macros leaves the file for all games as it is, as another client may have changed it
    /// </summary>
    [Test]
    public void OtherClientKeepsItsMacros() {
        var manager = IoCManager.Resolve<PlayerMacroManager>();
        var otherClient = new PlayerMacroManager();
        IoCManager.InjectDependencies(otherClient);

        manager.JoinGame("Author.here", "", true);
        otherClient.JoinGame("Author.there", "", true);
        otherClient.Add(PlayerMacro.FromName("F8", "theirs", true));
        manager.Add(PlayerMacro.FromName("F8", "ours", false));

        manager.JoinGame("Author.elsewhere", "", true);
        Assert.That(manager.Macros.Select(macro => macro.Command), Does.Contain("theirs"));
    }

    /// <summary>
    /// The server picks its hub, which mustn't get it to a file outside the folder
    /// </summary>
    [Test]
    public void HubIsNotAPath() {
        var manager = IoCManager.Resolve<PlayerMacroManager>();

        manager.JoinGame("../../evil/" + new string('x', 500), "", true);
        manager.Add(PlayerMacro.FromName("F8", "a", false));

        var userData = IoCManager.Resolve<IResourceManager>().UserData;
        Assert.That(userData.DirectoryEntries(new ResPath("/OpenDream/Macros/games")), Has.Some.StartsWith("game_______evil_xxx"));
    }
}
