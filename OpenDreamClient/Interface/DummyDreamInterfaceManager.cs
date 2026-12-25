using System.Threading.Tasks;
using OpenDreamClient.Interface.Controls;
using OpenDreamShared.Dream;
using OpenDreamShared.Network.Messages;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace OpenDreamClient.Interface;

/// <summary>
/// Used in unit testing to run a headless client.
/// </summary>
public sealed partial class DummyDreamInterfaceManager : IDreamInterfaceManager {
    public Dictionary<string, ControlWindow> Windows { get; } = new();
    public Dictionary<string, InterfaceMenu> Menus { get; } = new();
    public Dictionary<string, InterfaceMacroSet> MacroSets { get; } = new();
    public ControlWindow? DefaultWindow => null;
    public ControlOutput? DefaultOutput => null;
    public ControlInfo? DefaultInfo => null;
    public IEnumerable<ControlInfo> InfoControls => [];
    public ControlMap? DefaultMap => null;
    public ViewRange View => new(5);
    public bool ShowPopupMenus => true;
    public int IconSize => 32;
    public CursorHolder Cursors => null!;

    [Dependency] private IClientNetManager _netManager = default!;

    public void Initialize() {
        _netManager.RegisterNetMessage<MsgLoadInterface>(_ => _netManager.ClientSendMessage(new MsgAckLoadInterface()));
        _netManager.RegisterNetMessage<MsgPrompt>(prompt => PromptReceived?.Invoke(prompt));
        _netManager.RegisterNetMessage<MsgPromptResponse>();
    }

    public void FrameUpdate(FrameEventArgs frameEventArgs) {
    }

    public InterfaceElement? FindElementWithId(string id) {
        return null;
    }

    public void SaveScreenshot(bool openDialog) {
    }

    public void LoadInterfaceFromSource(string source) {
    }

    public void ApplyTheme() {
    }

    public void ClearInterface() {
    }

    public void SetClientInfo(int iconSize, ViewRange view, bool showPopupMenus, int cursorResource, string worldName) {
    }

    public void WinSet(string? controlId, string winsetParams) {
    }

    public string WinGet(string controlId, string queryValue, bool forceJson = false, bool forceSnowflake = false) {
        return string.Empty;
    }

    public string ExpandEmbeddedWingets(string text, bool raw = false) {
        return text;
    }

    public string[] ExpandElementIds(string controlId) {
        return [];
    }

    public void OpenAlert(string title, string message, string button1, string? button2, string? button3, Action<DreamValueType, object?>? onClose) {
    }

    public void Prompt(DreamValueType types, string title, string message, string defaultValue, Action<DreamValueType, object?>? onClose) {
    }

    public void PromptList(string title, string message, string defaultValue, bool canCancel, string[] values, Action<DreamValueType, object?>? onClose) {
    }

    public void PromptVerbArgument(DreamValueType types, string title, string message, string[]? choices, Action<DreamValueType, object?> onClose) {
        VerbArgumentPrompted?.Invoke(types, message, choices, onClose);
    }

    public Task<(string Name, byte[] Data)?> PickFile(DreamValueType types) {
        return Task.FromResult(PickedFile);
    }

    /// <summary>The file that tests pick when asked for one, or null to cancel</summary>
    public (string Name, byte[] Data)? PickedFile { get; set; }

    public void ShowCommandProblem(string problem, string? usage, bool inStatusBar) {
        CommandProblems.Add(problem);
    }

    public void ClearCommandProblem() {
    }

    /// <summary>What <see cref="ShowCommandProblem"/> was told, so tests can see it</summary>
    public List<string> CommandProblems { get; } = new();

    /// <summary>
    /// Raised with the types, message, choices and answer callback of each verb argument asked for, so tests can see and answer them
    /// </summary>
    public event Action<DreamValueType, string, string[]?, Action<DreamValueType, object?>>? VerbArgumentPrompted;

    /// <summary>
    /// Raised with each prompt the server asks for, so tests can see and answer them
    /// </summary>
    public event Action<MsgPrompt>? PromptReceived;

    /// <summary>
    /// Raised with each command run, so tests can see what the interface ran
    /// </summary>
    public event Action<string>? CommandRun;

    /// <summary>What <see cref="RunCommand"/> returns</summary>
    public bool UnderstandsCommands { get; set; } = true;

    public bool RunCommand(string fullCommand, bool repeating = false, bool typed = false) {
        CommandRun?.Invoke(fullCommand);
        return UnderstandsCommands;
    }

    /// <summary>The verbs that <see cref="CompleteCommand"/> knows</summary>
    public VerbSystem.VerbInfo[] Verbs { get; set; } = [];

    public string? CompleteCommand(string command) {
        return CommandArguments.Complete(command, Verbs);
    }

    public void SaveParams(InterfaceElement element) {
    }

    public void SaveAllParams() {
    }

    public void StopRepeatingCommand(string command) {
    }
}
