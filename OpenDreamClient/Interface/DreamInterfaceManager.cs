using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Globalization;
using OpenDreamShared;
using OpenDreamShared.Network.Messages;
using OpenDreamClient.Input;
using OpenDreamClient.Interface.Controls;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using OpenDreamClient.Interface.Prompts;
using OpenDreamClient.Resources;
using OpenDreamClient.Rendering;
using OpenDreamClient.Rendering.View3D;
using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamClient.States;
using OpenDreamShared.Dream;
using Robust.Client;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.WebView;
using Robust.Shared.Configuration;
using Robust.Shared.Input.Binding;
using Robust.Shared.ContentPack;
using Robust.Shared.Network;
using Robust.Shared.Random;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using System.Linq;
using System.Web;

namespace OpenDreamClient.Interface;

internal sealed partial class DreamInterfaceManager : IDreamInterfaceManager {
    private static readonly ResPath DefaultInterfaceFile = new("/OpenDream/DefaultInterface.dmf");

    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IBaseClient _client = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IClientNetManager _netManager = default!;
    [Dependency] private IDreamResourceManager _dreamResource = default!;
    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private IFileDialogManager _fileDialogManager = default!;
    [Dependency] private FileUploadManager _uploadManager = default!;
    [Dependency] private ISerializationManager _serializationManager = default!;
    [Dependency] private IEntitySystemManager _entitySystemManager = default!;
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IUserInterfaceManager _uiManager = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ITimerManager _timerManager = default!;
    [Dependency] private IUriOpener _uriOpener = default!;
    [Dependency] private IGameController _gameController = default!;
    [Dependency] private DreamUserInterfaceStateManager _stateManager = default!;
    [Dependency] private IResourceCache _resourceCache = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private ClientView3DRulesManager _view3DRules = default!;

    private readonly ISawmill _sawmill = Logger.GetSawmill("opendream.interface");

    // Measures text for client.MeasureText(), created on first use
    private MapTextRenderer? _mapTextMeasurer;

    public InterfaceDescriptor InterfaceDescriptor { get; private set; }

    public ControlWindow? DefaultWindow { get; private set; }
    public ControlOutput? DefaultOutput { get; private set; }
    public ControlInfo? DefaultInfo { get; private set; }
    public ControlMap? DefaultMap { get; private set; }
    public ControlInput? DefaultInput { get; private set; }

    public Dictionary<string, ControlWindow> Windows { get; } = new();
    public Dictionary<string, InterfaceMenu> Menus { get; } = new();
    public Dictionary<string, InterfaceMacroSet> MacroSets { get; } = new();
    public CursorHolder Cursors { get; private set; } = default!;

    public ViewRange View {
        get => _view;
        private set {
            // Cap to a view range of 45x45
            // Any larger causes crashes with RobustToolbox's GetPixel()
            if (value.Width > 45 || value.Height > 45)
                value = new(Math.Min(value.Width, 45), Math.Min(value.Height, 45));

            _view = value;
            DefaultMap?.UpdateViewRange(_view);
        }
    }

    public bool ShowPopupMenus { get; private set; } = true;
    public int IconSize { get; private set; }

    private ViewRange _view = new(5);
    private int _cursorResource; // The last mouse_pointer_icon the server sent, which may still be downloading
    private string _worldName = string.Empty;
    private readonly List<PromptWindow> _openPrompts = new();
    private View3DMovement _view3DMovement = default!;
    private string? _commandProblem; // What the status bar was last told is wrong with a typed command
    private readonly List<PromptHostWindow> _promptHosts = new();

    public void LoadInterfaceFromSource(string source) {
        Reset();

        DMFLexer dmfLexer = new DMFLexer(source);
        DMFParser dmfParser = new DMFParser(dmfLexer, _serializationManager);
        InterfaceDescriptor interfaceDescriptor = dmfParser.Interface();

        if (dmfParser.Errors.Count > 0) {
            foreach (string error in dmfParser.Errors) {
                _sawmill.Error(error);
            }

            // Open an error message that disconnects from the server once closed
            OpenAlert(
                "Error",
                "Encountered error(s) while parsing interface source.\nCheck the console for details.",
                "Ok", null, null,
                (_, _) => _client.DisconnectFromServer("Errors while parsing interface"));

            return;
        }

        LoadInterface(interfaceDescriptor);
    }

    private void SetupBaseDreamBinds() {
        // Set up the middle-mouse button keybind
        var common = _inputManager.Contexts.GetContext("common");
        common.AddFunction(OpenDreamKeyFunctions.MouseMiddle);
        _inputManager.RegisterBinding(new KeyBindingRegistration() {
            Function = OpenDreamKeyFunctions.MouseMiddle,
            BaseKey = Keyboard.Key.MouseMiddle
        });

        // \ turns the 3D view (opendream.view3d) on and off and [ and ] turn its camera, which isn't BYOND behaviour
        common.AddFunction(OpenDreamKeyFunctions.View3DToggle);
        common.AddFunction(OpenDreamKeyFunctions.View3DTurnCounterClockwise);
        common.AddFunction(OpenDreamKeyFunctions.View3DTurnClockwise);
        _inputManager.RegisterBinding(new KeyBindingRegistration() {
            Function = OpenDreamKeyFunctions.View3DToggle,
            BaseKey = Keyboard.Key.BackSlash
        });
        _inputManager.RegisterBinding(new KeyBindingRegistration() {
            Function = OpenDreamKeyFunctions.View3DTurnCounterClockwise,
            BaseKey = Keyboard.Key.LBracket
        });
        _inputManager.RegisterBinding(new KeyBindingRegistration() {
            Function = OpenDreamKeyFunctions.View3DTurnClockwise,
            BaseKey = Keyboard.Key.RBracket
        });
    }

    private bool _numpadEnterIsReturn;

    /// <summary>
    /// Gives a browser the numpad's Enter as the main Enter key, as BYOND's browser does. RT has no browser key code
    /// for the numpad's Enter, so pages got a key they couldn't name, and it renamed nothing in a tgui window.
    /// </summary>
    private void NumpadEnterToBrowser(KeyEventArgs args, KeyEventType type) {
        if (args.Key != Keyboard.Key.NumpadEnter)
            return;

        if (type == KeyEventType.Up) {
            if (!_numpadEnterIsReturn)
                return;

            _numpadEnterIsReturn = false;
            _inputManager.KeyUp(new KeyEventArgs(Keyboard.Key.Return, false, args.Alt, args.Control, args.Shift, args.System, args.ScanCode));
            return;
        }

        if (_uiManager.KeyboardFocused is not WebViewControl)
            return;

        args.Handle();
        _numpadEnterIsReturn = true;
        _inputManager.KeyDown(new KeyEventArgs(Keyboard.Key.Return, type == KeyEventType.Repeat, args.Alt, args.Control, args.Shift, args.System, args.ScanCode));
    }

    /// <summary>
    /// Turns the 3D view on or off, if the player isn't typing
    /// </summary>
    private void ToggleView3D() {
        if (IsTypingKey() || HasPlayerMacroOn(Keyboard.Key.BackSlash))
            return;

        View3DControls.Run(_configurationManager, []);
    }

    /// <summary>
    /// Turns the 3D view's camera a quarter turn, if the 3D view is on and the player isn't typing
    /// </summary>
    private void TurnView3D(int quarterTurns) {
        if (!_configurationManager.GetCVar(OpenDreamCVars.View3D))
            return;
        if (IsTypingKey() || HasPlayerMacroOn(quarterTurns > 0 ? Keyboard.Key.RBracket : Keyboard.Key.LBracket))
            return;

        View3DControls.Turn(_configurationManager, quarterTurns);
    }

    /// <summary>
    /// Whether the key being pressed types in a text box. If it doesn't, a command bar that waits for typing won't get it.
    /// </summary>
    private bool IsTypingKey() {
        if (_uiManager.KeyboardFocused is InputLineEdit { IsWaiting: true } input) {
            input.IgnoreHeldKey();
            return false;
        }

        return _uiManager.KeyboardFocused is LineEdit or TextEdit;
    }

    public void Initialize() {
        SetupBaseDreamBinds();
        _view3DMovement = new(_view3DRules, verb => _entitySystemManager.TryGetEntitySystem(out ClientVerbSystem? verbSystem) &&
                                      verbSystem.FindVerbWithCommandName(verb.ToLowerInvariant()) != null);
        _inputManager.SetInputCommand(OpenDreamKeyFunctions.View3DToggle,
            InputCmdHandler.FromDelegate(_ => ToggleView3D(), handle: false));
        _inputManager.SetInputCommand(OpenDreamKeyFunctions.View3DTurnClockwise,
            InputCmdHandler.FromDelegate(_ => TurnView3D(1), handle: false));
        _inputManager.SetInputCommand(OpenDreamKeyFunctions.View3DTurnCounterClockwise,
            InputCmdHandler.FromDelegate(_ => TurnView3D(-1), handle: false));
        _inputManager.FirstChanceOnKeyEvent += NumpadEnterToBrowser;

        Cursors = new(_clyde);

        _netManager.RegisterNetMessage<MsgUpdateStatPanels>(RxUpdateStatPanels);
        _netManager.RegisterNetMessage<MsgSelectStatPanel>(RxSelectStatPanel);
        _netManager.RegisterNetMessage<MsgOutput>(RxOutput);
        _netManager.RegisterNetMessage<MsgAlert>(RxAlert);
        _netManager.RegisterNetMessage<MsgPrompt>(RxPrompt);
        _netManager.RegisterNetMessage<MsgPromptList>(RxPromptList);
        _netManager.RegisterNetMessage<MsgPromptResponse>();
        _netManager.RegisterNetMessage<MsgBrowse>(RxBrowse);
        _netManager.RegisterNetMessage<MsgTopic>();
        _netManager.RegisterNetMessage<MsgWinSet>(RxWinSet);
        _netManager.RegisterNetMessage<MsgWinClone>(RxWinClone);
        _netManager.RegisterNetMessage<MsgWinExists>(RxWinExists);
        _netManager.RegisterNetMessage<MsgWinGet>(RxWinGet);
        _netManager.RegisterNetMessage<MsgMeasureText>(RxMeasureText);
        _netManager.RegisterNetMessage<MsgMeasureTextResponse>();
        _netManager.RegisterNetMessage<MsgLink>(RxLink);
        _netManager.RegisterNetMessage<MsgFtp>(RxFtp);
        _netManager.RegisterNetMessage<MsgLoadInterface>(RxLoadInterface);
        _netManager.RegisterNetMessage<MsgAckLoadInterface>();
        _netManager.RegisterNetMessage<MsgRequestSkin>();
        _netManager.RegisterNetMessage<MsgUpdateClientInfo>(RxUpdateClientInfo);
        _clyde.OnWindowFocused += OnWindowFocused;
        _client.RunLevelChanged += OnRunLevelChanged;
        InitializeSavedParams();
        InitializePlayerMacros();
    }

    private void RxUpdateStatPanels(MsgUpdateStatPanels message) {
        foreach (var info in InfoControls)
            info.UpdateStatPanels(message);
    }

    private void RxSelectStatPanel(MsgSelectStatPanel message) {
        foreach (var info in InfoControls)
            info.SelectStatPanel(message.StatPanel);
    }

    /// <summary>
    /// The info controls that show the stat or verb panels: the default one, and any other a skin gives
    /// show-stat-panels or show-verb-panels, which aren't BYOND attributes. BYOND fills only the default one.
    /// </summary>
    public IEnumerable<ControlInfo> InfoControls {
        get {
            if (DefaultInfo != null)
                yield return DefaultInfo;

            foreach (var window in Windows.Values) {
                foreach (var control in window.ChildControls) {
                    if (control is ControlInfo info && info != DefaultInfo && info.ShowsPanelsOfItsOwn)
                        yield return info;
                }
            }
        }
    }

    private void RxOutput(MsgOutput pOutput) {
        Output(pOutput.Control, pOutput.Value);
    }

    private void RxAlert(MsgAlert message) {
        OpenAlert(
            message.Title,
            message.Message,
            message.Button1, message.Button2, message.Button3,
            (responseType, response) => OnPromptFinished(message.PromptId, responseType, response));
    }

    public void OpenAlert(string title, string message, string button1, string? button2, string? button3, Action<DreamValueType, object?>? onClose) {
        var alert = new AlertWindow(
            title,
            message,
            button1, button2, button3,
            onClose);

        ShowPrompt(alert);
    }

    private void RxPrompt(MsgPrompt pPrompt) {
        if ((pPrompt.Types & ~DreamValueType.Null & ~FileUpload.Types) == 0 && (pPrompt.Types & FileUpload.Types) != 0) {
            PromptFile(pPrompt);
            return;
        }

        void OnPromptClose(DreamValueType responseType, object? response) {
            OnPromptFinished(pPrompt.PromptId, responseType, response);
        }

        Prompt(pPrompt.Types, pPrompt.Title, pPrompt.Message, pPrompt.DefaultValue, OnPromptClose);
    }

    private async void PromptFile(MsgPrompt prompt) {
        var file = await PickFile(prompt.Types);

        if (file is { } picked)
            OnPromptFinished(prompt.PromptId, DreamValueType.File, _uploadManager.Add(picked.Name, picked.Data));
        else
            OnPromptFinished(prompt.PromptId, DreamValueType.Null, null);
    }

    private void RxPromptList(MsgPromptList pPromptList) {
        PromptList(
            pPromptList.Title,
            pPromptList.Message,
            pPromptList.DefaultValue,
            pPromptList.CanCancel,
            pPromptList.Values,
            (responseType, response) => OnPromptFinished(pPromptList.PromptId, responseType, response)
        );
    }

    public void PromptList(string title, string message, string defaultValue, bool canCancel, string[] values, Action<DreamValueType, object?>? onClose) {
        ShowPrompt(new ListPrompt(title, message, defaultValue, canCancel, values, onClose));
    }

    private void RxBrowse(MsgBrowse pBrowse) {
        var referencedElement = (pBrowse.Window != null) ? FindElementWithId(pBrowse.Window) : DefaultWindow;

        if (pBrowse.HtmlSource == null && referencedElement != null) {
            // Closing the referenced window or browser

            if (referencedElement is ControlWindow window) {
                window.CloseChildWindow();
            } else if (referencedElement is ControlBrowser browser) {
                // TODO: What does "closing" the browser mean? Redirect to a blank page or remove the control entirely?
                browser.SetFileSource(null);
                browser.SetShownByGame(false);
            }
        } else if (pBrowse.HtmlSource != null) {
            ControlBrowser? outputBrowser = referencedElement as ControlBrowser;

            if (outputBrowser == null) {
                if (referencedElement is ControlWindow window) {
                    outputBrowser = null;

                    // Find a browser within this window
                    foreach (var childControl in window.ChildControls) {
                        if (childControl is not ControlBrowser browser)
                            continue;

                        outputBrowser = browser;
                        break;
                    }
                } else if (pBrowse.Window != null) {
                    // Creating a new popup
                    var popup = new BrowsePopup(pBrowse.Window, pBrowse.Size, _clyde.MainWindow);
                    popup.Closed += () => { Windows.Remove(pBrowse.Window); };

                    outputBrowser = popup.Browser;
                    Windows.Add(pBrowse.Window, popup.WindowElement);
                    popup.Open();
                }
            }

            if (outputBrowser == null) {
                _sawmill.Error($"Failed to find a browser element in window \"{pBrowse.Window}\" to browse()");
                return;
            }

            ShowPage(outputBrowser, pBrowse.Window, pBrowse.HtmlSource);
            outputBrowser.SetShownByGame(true);
        }
    }

    private void ShowPage(ControlBrowser browser, string? name, string html) {
        var fileName = $"browse_{name}_{_random.Next()}.html"; // TODO: Possible collisions and explicit file names

        browser.SetFileSource(_dreamResource.CreateCacheFile(fileName, html));
    }

    private void RxWinSet(MsgWinSet message) {
        WinSet(message.ControlId, message.Params);
    }

    private void RxWinClone(MsgWinClone message) {
        WinClone(message.ControlId, message.CloneId);
    }

    private void RxWinExists(MsgWinExists message) {
        InterfaceElement? element = FindElementWithId(message.ControlId);
        MsgPromptResponse response = new() {
            PromptId = message.PromptId,
            Type = DreamValueType.Text,
            Value = element?.Type.Value ?? string.Empty
        };

        _netManager.ClientSendMessage(response);
    }

    private void RxMeasureText(MsgMeasureText message) {
        // Measured with the map's style sheet and font, as the maptext will be drawn
        _mapTextMeasurer ??= new MapTextRenderer(_resourceCache, _configurationManager);
        var (width, height) = _mapTextMeasurer.Measure(message.Text, message.Width, DefaultMap?.MapTextDefaults ?? default);

        _netManager.ClientSendMessage(new MsgMeasureTextResponse {
            PromptId = message.PromptId,
            Width = width,
            Height = height
        });
    }

    private void RxWinGet(MsgWinGet message) {
        // Run this later to ensure any pending UI measurements have occured
        _timerManager.AddTimer(new Timer(100, false, () => {
            MsgPromptResponse response = new() {
                PromptId = message.PromptId,
                Type = DreamValueType.Text,
                Value = WinGet(message.ControlId, message.QueryValue, forceSnowflake:true)
            };

            _netManager.ClientSendMessage(response);
        }));
    }

    private void RxLink(MsgLink message) {
        Uri uri;
        try {
            uri = new Uri(message.Url);
        } catch (Exception e) {
            _sawmill.Error($"Received link \"{message.Url}\" which failed to parse as a valid URI: {e.Message}");
            return;
        }

        // TODO: This can be a topic call

        if (uri.Scheme is "http" or "https") {
            _uriOpener.OpenUri(message.Url);
        } else if (uri.Scheme is "ss14" or "ss14s" || (uri.Scheme == "byond" && !string.IsNullOrEmpty(uri.Host))) {
            if (_gameController.LaunchState.FromLauncher)
                _stateManager.FollowServerLink(uri);
            else
                _sawmill.Warning("link() only supports connecting to other servers when utilizing the launcher. Ignoring.");
        } else {
            _sawmill.Warning($"Received link \"{message.Url}\" which is not supported. Ignoring.");
        }
    }

    private void RxFtp(MsgFtp message) {
        _dreamResource.LoadResourceAsync<DreamResource>(message.ResourceId, async resource => {
            // TODO: Default the filename to message.SuggestedName
            // RT doesn't seem to support this currently
            var tuple = await _fileDialogManager.SaveFile();
            if (tuple == null) // User cancelled
                return;

            await using var file = tuple.Value.fileStream;
            resource.WriteTo(file);
        });
    }

    private void RxLoadInterface(MsgLoadInterface message) {
        Skins = message.Skins;
        CurrentSkin = message.Skin;

        // The player may have picked another of the game's skins for this server, which the server sends instead.
        // Asked only once, so a skin that won't come can't keep the client from joining.
        if (!_skinRequested) {
            ReadSavedParams();
            if (GetSavedSkin() is { } savedSkin && savedSkin != message.Skin && message.Skins.Contains(savedSkin)) {
                _skinRequested = true;
                _netManager.ClientSendMessage(new MsgRequestSkin { Skin = savedSkin });
                return;
            }
        }

        string? interfaceText = message.InterfaceText;
        if (interfaceText == null) {
            if (!_resourceManager.TryContentFileRead(DefaultInterfaceFile.CanonPath, out var defaultInterface)) {
                // Open an error message that disconnects from the server once closed
                OpenAlert(
                    "Error",
                    "The server did not provide an interface and there is no default interface in the resources folder.",
                    "Ok", null, null,
                    (_, _) => _client.DisconnectFromServer("No interface to use"));

                return;
            }

            using var defaultInterfaceReader = new StreamReader(defaultInterface);
            interfaceText = defaultInterfaceReader.ReadToEnd();
        }

        LoadInterfaceFromSource(interfaceText);
        _netManager.ClientSendMessage(new MsgAckLoadInterface());
    }

    private void RxUpdateClientInfo(MsgUpdateClientInfo msg) {
        SetClientInfo(msg.IconSize, msg.View, msg.ShowPopupMenus, msg.CursorResource, msg.WorldName);
        _playerMacros.JoinGame(msg.Hub, msg.MsgChannel.RemoteEndPoint.ToString(), msg.AllowsPlayerMacros);
    }

    public void SetClientInfo(int iconSize, ViewRange view, bool showPopupMenus, int cursorResource, string worldName) {
        IconSize = iconSize;
        View = view;
        ShowPopupMenus = showPopupMenus;

        _worldName = worldName;
        DefaultWindow?.SetWorldName(_worldName);

        _cursorResource = cursorResource;
        if (cursorResource != 0)
            _dreamResource.LoadResourceAsync<DMIResource>(cursorResource, resource => {
                if (_cursorResource != cursorResource) // Changed again before it was downloaded
                    return;

                Cursors = new(_clyde, resource);
                OnCursorsChanged();
            });
        else {
            Cursors = new(_clyde); //reset to default
            OnCursorsChanged();
        }
    }

    private void OnRunLevelChanged(object? sender, RunLevelChangedEventArgs args) {
        if (args.NewLevel is not (ClientRunLevel.Initialize or ClientRunLevel.Error))
            return;

        // Left the server, or a replay. The next one has its own name, and is asked for the player's skin.
        _worldName = string.Empty;
        _skinRequested = false;
        _clyde.MainWindow.Title = ControlWindow.DefaultMainTitle;
    }

    private void OnCursorsChanged() {
        if (_entitySystemManager.TryGetEntitySystem(out MouseInputSystem? mouseInput))
            mouseInput.RefreshMouseCursor();
    }

    private void ShowPrompt(PromptWindow prompt) {
        _openPrompts.Add(prompt);
        prompt.Closed += () => _openPrompts.Remove(prompt);

        foreach (var outdated in _promptHosts.Where(host => host.IsFree && host.IsOutdated).ToArray()) {
            _promptHosts.Remove(outdated);
            outdated.Discard();
        }

        var host = _promptHosts.Find(host => host.IsFree && host.Fits(prompt));
        if (host == null) {
            host = new PromptHostWindow(_clyde.MainWindow);
            _promptHosts.Add(host);
        }

        host.ShowPrompt(prompt);
    }

    public void FrameUpdate(FrameEventArgs frameEventArgs) {
        if (DefaultMap != null)
            DefaultMap.Viewport.Eye = _eyeManager.CurrentEye;

        UpdatePlayerMacros();
        UpdateTypingFocus();
    }

    /// <summary>
    /// Gives the command bar the focus while nothing else has it, so what the player types goes there without clicking it
    /// first. As in BYOND, not if the active macros have letters or digits, as with vgstation13's hotkeys on.
    /// </summary>
    private void UpdateTypingFocus() {
        if (DefaultInput?.CommandTextBox is not { } textBox)
            return;

        // Not while a mouse button is held, as what was clicked gets the keys then, and the macros would stop
        var canWait = _uiManager.KeyboardFocused == null && _uiManager.ControlFocused == null &&
                      textBox is { VisibleInTree: true, Root.Window.IsFocused: true };
        var isWaiting = _uiManager.KeyboardFocused == textBox && textBox.IsWaiting;
        if (!canWait && !isWaiting)
            return;

        var leavesTyping = _client.RunLevel == ClientRunLevel.InGame && // In a replay the keys move the camera
                           MacroSets.Values.FirstOrDefault(set => set.IsActive) is { LeavesTypingToInput: true };
        if (canWait && leavesTyping)
            textBox.WaitForTyping();
        else if (isWaiting && !leavesTyping)
            textBox.ReleaseKeyboardFocus();
    }

    public InterfaceElement? FindElementWithId(string id) {
        string[] split = id.Split(".");

        if (split.Length == 2) {
            string windowId = split[0];
            string elementId = split[1];
            ControlWindow? window = null;

            if (Windows.ContainsKey(windowId)) {
                window = Windows[windowId];
            } else if (Menus.TryGetValue(windowId, out var menu)) {
                if (menu.MenuElementsById.TryGetValue(elementId, out var menuElement))
                    return menuElement;
            } else if(MacroSets.TryGetValue(windowId, out var macroSet)) {
                if (macroSet.Macros.TryGetValue(elementId, out var macroElement))
                    return macroElement;
            }

            if (window != null) {
                foreach (InterfaceControl element in window.ChildControls) {
                    if (element.Id.Value == elementId) return element;
                }
            }
        } else {
            string elementId = split[0];

            // ":[element]" returns the default element of that type
            switch (elementId) {
                case ":map":
                    return DefaultMap;
                case ":info":
                    return DefaultInfo;
                case ":window":
                    return DefaultWindow;
                case ":output":
                    return DefaultOutput;
            }

            foreach (ControlWindow window in Windows.Values) {
                if (window.Id.Value == elementId)
                    return window;

                foreach (InterfaceControl element in window.ChildControls) {
                    if (element.Id.Value == elementId) return element;
                }
            }

            foreach (InterfaceMenu menu in Menus.Values) {
                if (menu.Id.Value == elementId)
                    return menu;

                if (menu.MenuElementsById.TryGetValue(elementId, out var menuElement))
                    return menuElement;
            }

            foreach (var macroSet in MacroSets.Values) {
                if (macroSet.Id.Value == elementId)
                    return macroSet;

                if (macroSet.Macros.TryGetValue(elementId, out var macroElement))
                    return macroElement;
            }
        }

        return null;
    }

    public void SaveScreenshot(bool openDialog) {
        // ReSharper disable once AsyncVoidLambda
        DefaultMap?.Viewport.Screenshot(async img => {
            Stream file;
            if (openDialog) {
                var filters = new FileDialogFilters(new FileDialogFilters.Group("png"));
                var tuple = await _fileDialogManager.SaveFile(filters);
                if (tuple == null)
                    return;

                file = tuple.Value.fileStream;
            } else {
                // Like BYOND's ".screenshot auto", save straight to a screenshots folder without asking
                var directory = new ResPath("/Screenshots");
                var path = new ResPath($"/Screenshots/screenshot_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.png");

                _resourceManager.UserData.CreateDir(directory);
                file = _resourceManager.UserData.Open(path, FileMode.CreateNew);
                _sawmill.Info($"Saved screenshot {path} in {_resourceManager.UserData.RootDir ?? "user data"}");
            }

            await using (file) {
                await img.SaveAsPngAsync(file);
            }
        });
    }

    public void Prompt(DreamValueType types, string title, string message, string defaultValue, Action<DreamValueType, object?>? onClose) {
        bool canCancel = (types & DreamValueType.Null) == DreamValueType.Null;
        var prompt = CreatePrompt(types, title, message, defaultValue, canCancel, onClose);

        if (prompt != null) {
            ShowPrompt(prompt);
        } else { // TODO: input() as obj and such without a list. At least don't leave it waiting.
            onClose?.Invoke(DreamValueType.Null, null);
        }
    }

    /// <returns>The prompt that asks for one of these types, or null if there's none for them</returns>
    private static InputWindow? CreatePrompt(DreamValueType types, string title, string message, string defaultValue, bool canCancel, Action<DreamValueType, object?>? onClose) {
        if ((types & (DreamValueType.Text | DreamValueType.CommandText)) != 0)
            return new TextPrompt(title, message, defaultValue, canCancel, onClose);
        if ((types & DreamValueType.Num) != 0)
            return new NumberPrompt(title, message, defaultValue, canCancel, onClose);
        if ((types & DreamValueType.Message) != 0)
            return new MessagePrompt(title, message, defaultValue, canCancel, onClose);
        if ((types & DreamValueType.Color) != 0)
            return new ColorPrompt(title, message, defaultValue, canCancel, onClose);

        return null;
    }

    public void PromptVerbArgument(DreamValueType types, string title, string message, string[]? choices, Action<DreamValueType, object?> onClose) {
        var prompt = choices != null
            ? new ListPrompt(title, message, string.Empty, true, choices, onClose)
            : CreatePrompt(types, title, message, string.Empty, true, onClose);

        if (prompt == null) {
            onClose(DreamValueType.Null, null);
            return;
        }

        if ((types & DreamValueType.Null) != 0)
            prompt.AddNoneButton();
        ShowPrompt(prompt);
    }

    public async Task<(string Name, byte[] Data)?> PickFile(DreamValueType types) {
        var filters = FileUpload.GetExtensions(types) is { } extensions ? new FileDialogFilters(new FileDialogFilters.Group(extensions)) : null;
        var name = "The file";

        try {
            var (stream, pickedName) = await _fileDialogManager.GetFileAndName(filters, FileAccess.Read);
            if (stream == null || pickedName == null)
                return null; // They cancelled

            await using (stream) {
                name = pickedName;
                if (!FileUpload.IsOfType(name, types)) {
                    ShowCommandProblem($"{name} can't be used: it has to be a {string.Join(", ", FileUpload.GetExtensions(types)!)} file.", null, true);
                } else if (stream.Length is 0 or > FileUpload.MaxLength) {
                    ShowCommandProblem($"{name} can't be used: it's {(stream.Length == 0 ? "empty" : $"larger than {FileUpload.MaxLength / 1024 / 1024} MB")}.", null, true);
                } else {
                    var data = new byte[stream.Length];

                    await stream.ReadExactlyAsync(data);
                    return (name, data);
                }
            }
        } catch (Exception e) { // Another program may have it open, for example
            _sawmill.Error($"Couldn't read a file for the server: {e}");
            ShowCommandProblem($"{name} couldn't be read.", null, true);
        }

        return null;
    }

    /// <summary>
    /// The skins the game has, the game's own first. More than one only if it included more than one .dmf.
    /// </summary>
    public IReadOnlyList<string> Skins { get; private set; } = [];

    /// <summary>The skin that's loaded, one of <see cref="Skins"/>, or empty if the game has none</summary>
    public string CurrentSkin { get; private set; } = string.Empty;

    /// <summary>Whether the server was asked for the player's skin on this connection</summary>
    private bool _skinRequested;

    /// <summary>
    /// Remembers the skin for this server and reconnects to load it. Reconnecting has the game set up the new skin,
    /// as it does whenever a player joins.
    /// </summary>
    private void SwitchSkin(string skin) {
        if (!Skins.Contains(skin)) {
            ShowCommandProblem($"This game has no skin \"{skin}\". Its skins are {string.Join(", ", Skins)}.", null, true);
            return;
        }

        if (_savedParamsFile == null) // In a replay
            return;

        SaveSkin(skin);
        if (skin != CurrentSkin)
            _stateManager.Reconnect();
    }

    public void ShowCommandProblem(string problem, string? usage, bool inStatusBar) {
        DefaultOutput?.Output((usage == null ? problem : $"{problem}\n{usage}").Replace("&", "&amp;").Replace("<", "&lt;"), null);

        // vgstation13's skin has no output to say it in, only a chat page that the game fills
        if (inStatusBar && DefaultOutput is not { UIElement.VisibleInTree: true }) {
            _commandProblem = usage == null ? problem : $"{problem}, {usage}";
            DefaultWindow?.SetStatus(_commandProblem);
        }
    }

    public void ClearCommandProblem() {
        if (_commandProblem == null)
            return;

        DefaultWindow?.ClearStatus(_commandProblem);
        _commandProblem = null;
    }

    public bool RunCommand(string fullCommand, bool repeating = false, bool typed = false) {
        if (typed)
            ClearCommandProblem();

        switch (fullCommand) {
            case not null when fullCommand.StartsWith("byond://?", StringComparison.OrdinalIgnoreCase):
                // Calls client.Topic(), as a link to it would. vgstation13's interface windows have it as their on-close.
                _netManager.ClientSendMessage(new MsgTopic { Query = fullCommand["byond://".Length..] });
                break;

            case not null when fullCommand.StartsWith(".quit"):
                _gameController.Shutdown(".quit used");
                break;

            case not null when fullCommand.StartsWith(".reconnect"):
                _stateManager.Reconnect();
                break;

            case not null when fullCommand.StartsWith(".skin"):
                // Not a BYOND command: switches to another of the game's skins, which it can have more than one of
                SwitchSkin(fullCommand[".skin".Length..].Trim().Trim('"'));
                break;

            case not null when fullCommand.StartsWith(".screenshot"):
                string[] split = fullCommand.Split(" ");
                SaveScreenshot(split.Length == 1 || split[1] != "auto");
                break;

            case not null when fullCommand.StartsWith(".pixel-shadows"):
                // Not a BYOND command: lets the server turn OpenDream's per-pixel wall shadows on or off
                string[] shadowArgs = fullCommand.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                bool enable = shadowArgs.Length < 2
                    ? !_configurationManager.GetCVar(OpenDreamCVars.PixelShadows)
                    : shadowArgs[1].ToLowerInvariant() is "on" or "1" or "true";
                _configurationManager.SetCVar(OpenDreamCVars.PixelShadows, enable);
                break;

            case not null when fullCommand.StartsWith(".light-shadows"):
                // Not a BYOND command: draws the lights made with opendream_light() with soft shadows, or each tile's light flat
                string[] lightArgs = fullCommand.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                _configurationManager.SetCVar(OpenDreamCVars.LightShadows, lightArgs.Length < 2
                    ? !_configurationManager.GetCVar(OpenDreamCVars.LightShadows)
                    : lightArgs[1].ToLowerInvariant() is "on" or "1" or "true");
                break;

            case not null when fullCommand.StartsWith(".weather-flashes"):
                // Not a BYOND command: has the lightning of opendream_lightning() flash, or only glow
                string[] flashArgs = fullCommand.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                _configurationManager.SetCVar(OpenDreamCVars.WeatherFlashes, flashArgs.Length < 2
                    ? !_configurationManager.GetCVar(OpenDreamCVars.WeatherFlashes)
                    : flashArgs[1].ToLowerInvariant() is "on" or "1" or "true");
                break;

            case not null when fullCommand.StartsWith(".glow"):
                // Not a BYOND command: has laser beams and the like light up what's around them, or not
                string[] glowArgs = fullCommand.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var glows = glowArgs.Length < 2
                    ? _configurationManager.GetCVar(OpenDreamCVars.Glow) <= 0
                    : glowArgs[1].ToLowerInvariant() is "on" or "1" or "true";
                _configurationManager.SetCVar(OpenDreamCVars.Glow, glows ? OpenDreamCVars.Glow.DefaultValue : 0f);
                break;

            case not null when fullCommand.StartsWith(".view3d"):
                // Not a BYOND command: draws the map through OpenDream's tilted 3D camera, or turns it
                string[] view3DArgs = fullCommand.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                View3DControls.Run(_configurationManager, view3DArgs[1..]);
                break;

            case not null when fullCommand.StartsWith(".macros") || fullCommand.StartsWith(".options"):
                // BYOND's .options opens a window with more in it, but the macros are the part that OpenDream has
                OpenPlayerMacros();
                break;

            case not null when fullCommand.StartsWith(".configure"):
                _sawmill.Warning(".configure command is not implemented");
                break;

            case not null when fullCommand.StartsWith(".winset"):
                // Everything after .winset, excluding the space and quotes
                string winsetParams = fullCommand.Substring(7); //clip .winset
                winsetParams = winsetParams.Trim(); //clip space
                if (winsetParams.StartsWith('"') && winsetParams.EndsWith('"'))
                    winsetParams = winsetParams.Substring(1, winsetParams.Length - 2); //clip quotes

                // Sizes go in whole, as in vgstation13's "layout_size.text=[[mainwindow.inner-size]]". BYOND gives only the width.
                WinSet(null, winsetParams, ParamsHelpers.EnumerateWinsetParams(winsetParams,
                    value => ParamsHelpers.ExpandEmbeddedWingets(value, raw: true, WinGetForWinset)));
                break;

            case not null when fullCommand.StartsWith(".output"): {
                string[] args = ExpandEmbeddedWingets(fullCommand, raw: true).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (args.Length != 3) {
                    _sawmill.Error($".output command was executed with {args.Length - 1} args instead of 2");
                    break;
                }

                Output(args[1], args[2]);
                break;
            }

            default: {
                fullCommand = _view3DMovement.Turn(fullCommand!, View3DControls.GetHeading(_configurationManager), repeating);

                int nameEnd = fullCommand.AsSpan().IndexOfAny(' ', '\t');
                string command = (nameEnd == -1 ? fullCommand : fullCommand[..nameEnd]).ToLowerInvariant(); // Case-insensitive
                string arguments = nameEnd == -1 ? string.Empty : fullCommand[(nameEnd + 1)..];

                if (!_entitySystemManager.TryGetEntitySystem(out ClientVerbSystem? verbSystem))
                    return false;
                var ret = verbSystem.FindVerbWithCommandName(command);
                if (ret is not var (verbId, verbSrc, verbInfo))
                    return false;

                if (repeating && string.IsNullOrWhiteSpace(arguments)) {
                    verbSystem.StartRepeatingVerb(verbSrc, verbId);
                } else if (CommandArguments.TryParse(ExpandEmbeddedWingets(arguments), verbInfo.Arguments, typed, out var values, out var invalid)) {
                    verbSystem.ExecuteVerb(command, values);
                } else {
                    _sawmill.Info($"Ignoring command with an invalid argument \"{invalid}\": {fullCommand}");

                    ShowCommandProblem($"Sorry, the following is not valid: {invalid}",
                        $"usage: {CommandArguments.GetUsage(verbInfo)}", typed);
                    return false;
                }

                break;
            }
        }

        return true;
    }

    public string? CompleteCommand(string command) {
        if (!_entitySystemManager.TryGetEntitySystem(out ClientVerbSystem? verbSystem))
            return null;

        return CommandArguments.Complete(command, verbSystem.GetExecutableVerbs(true).Select(verb => verb.VerbInfo));
    }

    public void StopRepeatingCommand(string command) {
        command = _view3DMovement.Release(command);

        string[] argsRaw = command.Split(' ', 2, StringSplitOptions.TrimEntries);
        string parsedCommand = argsRaw[0].ToLowerInvariant(); // Case-insensitive

        if (!_entitySystemManager.TryGetEntitySystem(out ClientVerbSystem? verbSystem))
            return;
        var ret = verbSystem.FindVerbWithCommandName(parsedCommand);
        if (ret is not var (verbId, verbSrc, _))
            return;
        verbSystem.StopRepeatingVerb(verbSrc, verbId);
    }

    /// <summary>
    /// Gives a value to put in a .winset. It ends up without the quotes and escape codes of a format such as "text as arg",
    /// as they're only there for the winset to read. BYOND's "as json-dm" leaves JSON.
    /// </summary>
    private string WinGetForWinset(string elementId, string query) {
        var format = query.IndexOf(" as ", StringComparison.Ordinal);
        if (format != -1)
            query = query[..format] + (query.EndsWith(" as json-dm") ? " as json" : "");

        return WinGet(elementId, query);
    }

    public string ExpandEmbeddedWingets(string text, bool raw = false) {
        return ParamsHelpers.ExpandEmbeddedWingets(text, raw, (elementId, query) => WinGet(elementId, query));
    }

    public void WinSet(string? controlId, string winsetParams) {
        // The server runs these through list2params first
        WinSet(controlId, winsetParams, ParamsHelpers.EnumerateWinsetParams(winsetParams));
    }

    private void WinSet(string? controlId, string winsetParams, List<WinsetParam> winsets) {
        if (string.IsNullOrEmpty(controlId)) {
            // id=abc overrides the elements of other winsets without an element
            var idWinset = winsets.FindLast(winset => winset is { Key: "id", HasEquals: true, IsCondition: false });
            string? elementOverride = idWinset.Key == null ? null : DMFParser.GlobalWinSet(idWinset.Key, idWinset.Value, _serializationManager)?.Value;

            var parsedWinsets = winsets
                .Where(winset => !winset.IsCondition && (winset.Key.Contains('.') || IsSetting(winset, elementOverride)))
                .Distinct()
                .ToDictionary(winset => winset, winset => DMFParser.GlobalWinSet(winset.Key, winset.Value, _serializationManager));
            var lastWinsets = LastOfEach(winsets.Where(parsedWinsets.ContainsKey).Select(winset => (winset.Key, parsedWinsets[winset])));

            if (!winsets.Any(winset => winset.IsCondition) && DMFParser.TryGetParentedWinSet(lastWinsets, out var parentedId, out var parentedAttributes)) {
                WinSetElement(parentedId, parentedAttributes, winsetParams);
                return;
            }

            // Every one in order, repeated ones too. Several commands all run, each with what was set before it.
            foreach (var winset in ParamsHelpers.FollowWinsetConditions(winsets, condition => IsConditionTrue(condition, elementOverride))) {
                if (winset.Key is "id" || parsedWinsets.GetValueOrDefault(winset) is not { } parsed) { // "id" is used to set the target, not an actual winset
                    continue;
                } else if (winset.Key is "command" ) {
                    RunCommand(parsed.Value);
                    continue;
                } else if (winset.Key is "browser-options" && elementOverride == null) {
                    // Client-wide browser options (devtools, find, refresh, byondstorage) don't apply to our browser
                    _sawmill.Debug($"Ignoring unsupported browser-options \"{parsed.Value}\"");
                    continue;
                }

                string? elementId = parsed.Element ?? elementOverride;

                if (elementId == null) {
                    _sawmill.Error($"Invalid global winset \"{winset.Key}={parsed.Value}\"");
                } else {
                    InterfaceElement? element = FindElementWithId(elementId);

                    if (element != null) {
                        element.SetProperty(parsed.Attribute, parsed.Value, manualWinset: true);
                    } else {
                        _sawmill.Error($"Invalid element \"{elementId}\"");
                    }
                }
            }
        } else {
            // Kept, a value's quotes broke commands: on-close="uiclose [id]" ran "uiclose,
            // so the server never heard that a tgui window was closed from its title bar
            var attributes = LastOfEach(winsets
                .Where(winset => IsSetting(winset, controlId))
                .Select(winset => (winset.Key, DMFParser.ElementWinSetValue(winset.Value))));

            WinSetElement(controlId, attributes, winsetParams);
        }
    }

    /// <summary>
    /// Whether a winset's parameter is something to set on that element. A word without a '=' is only when it names one
    /// of the element's settings, and then empties it. BYOND ignores others, such as the "b" of "text=a b".
    /// </summary>
    private bool IsSetting(WinsetParam winset, string? elementId) {
        if (winset.HasEquals)
            return true;

        return elementId != null
            && winset.Key is not ("id" or "parent" or "type")
            && FindElementWithId(elementId)?.TryGetProperty(winset.Key, out _) is true;
    }

    /// <summary>
    /// Whether the "element.attribute=value" or "element.attribute!=value" before a '?' in a winset is true
    /// </summary>
    private bool IsConditionTrue(WinsetParam condition, string? elementOverride) {
        var parsed = DMFParser.GlobalWinSet(condition.Key, condition.Value, _serializationManager);
        var elementId = parsed?.Element ?? elementOverride;
        var element = parsed == null || elementId == null ? null : FindElementWithId(elementId);

        if (element == null)
            _sawmill.Error($"Invalid condition \"{condition.Key}={condition.Value}\"");

        var isEqual = element != null && element.TryGetProperty(parsed!.Attribute, out var value) && value.Equals(parsed.Value);
        return isEqual != condition.IsNot;
    }

    private static Dictionary<string, T> LastOfEach<T>(IEnumerable<(string Key, T Value)> winsets) {
        var last = new Dictionary<string, T>();
        foreach (var (key, value) in winsets)
            last[key] = value;

        return last;
    }

    /// <summary>
    /// Sets an element's attributes. With a parent attribute it's also made if it isn't there yet,
    /// or taken out of its window by an empty parent.
    /// </summary>
    private void WinSetElement(string controlId, Dictionary<string, string> attributes, string winsetParams) {
        InterfaceElement? element = FindElementWithId(controlId);

        if (attributes.Remove("parent", out var parentId)) {
            if (parentId.Equals("none", StringComparison.OrdinalIgnoreCase))
                parentId = string.Empty;

            if (element is ControlWindow { IsDefault: false } deletedWindow && parentId.Length == 0) {
                RemoveWindow(deletedWindow);
                return;
            }

            if (element is InterfaceControl { Window: { } window } control) {
                var moving = parentId.Length != 0 && !window.Id.Value.Equals(parentId, StringComparison.OrdinalIgnoreCase);
                if (moving && FindElementWithId(parentId) == null) {
                    _sawmill.Error($"Attempted to move \"{controlId}\" to nonexistent parent \"{parentId}\" ({winsetParams})");
                    return;
                }

                if (parentId.Length == 0 || moving) {
                    // Out of its window, and into another one if one is given, made again there as what it was
                    if (moving)
                        attributes.TryAdd("type", control.Type.Value);

                    window.RemoveChild(control);
                    element = null;
                }
            } else if (element != null) {
                _sawmill.Warning($"Ignoring the parent of \"{controlId}\", which isn't a control ({winsetParams})");
            }

            if (element == null) {
                if (parentId.Length != 0)
                    CreateElement(controlId, parentId, attributes, winsetParams);

                // An empty parent takes away an element that isn't there, as ByondUi does when it's unmounted before
                // the server asked for anything
                return;
            }
        }

        if (element == null) {
            _sawmill.Error($"Invalid element \"{controlId}\"");
            return;
        }

        // ByondUi repeats the type with every move. An element keeps the type it was made with.
        if (attributes.Remove("type", out var type) && !element.Type.Value.Equals(type, StringComparison.OrdinalIgnoreCase))
            _sawmill.Warning($"Can't change the type of \"{controlId}\" from {element.Type.Value} to {type}");

        foreach (var attribute in attributes) {
            element.SetProperty(attribute.Key, attribute.Value, manualWinset: true);
        }
    }

    /// <summary>
    /// Deletes a window and what's in it, as winset(usr, id, "parent=none") does to a cloned one
    /// </summary>
    private void RemoveWindow(ControlWindow window) {
        window.CloseChildWindow();
        window.UIElement.Orphan();
        Windows.Remove(window.Id.Value);

        // Out of the UI by now, so a browser can close
        foreach (var control in window.ChildControls)
            control.Shutdown();
    }

    private void CreateElement(string controlId, string parentId, Dictionary<string, string> attributes, string winsetParams) {
        var parent = FindElementWithId(parentId);
        if (parent == null) {
            _sawmill.Error($"Attempted to create an element with nonexistent parent \"{parentId}\" ({winsetParams})");
            return;
        }

        var id = DMFParser.GetIdInWindow(controlId);
        attributes["id"] = id;
        var childDescriptor = parent.ElementDescriptor.CreateChildDescriptor(_serializationManager, attributes);
        if (childDescriptor == null) {
            // Otherwise a later browse() to this id quietly opens a popup window instead
            _sawmill.Error($"Could not create element \"{controlId}\" in \"{parentId}\": unknown or missing type ({winsetParams})");
            return;
        }

        parent.AddChild(childDescriptor);

        // It's placed in the window as it is now, not at its size in the skin
        if (parent is ControlWindow window && window.ChildControls.LastOrDefault(child => child.Id.Value == id) is { } control)
            window.UpdateAnchorPosition(control);
    }

    public string WinGet(string controlId, string queryValue, bool forceJson = false, bool forceSnowflake = false) {
        bool ParseAndTryGet(InterfaceElement element, string query, out string result) {
            //parse "as blah" from query if it's there
            string[] querySplit = query.Split(" as ");
            IDMFProperty propResult;
            if(querySplit.Length != 2) //must be "thing as blah" or "thing". Anything else is invalid.
                if(element.TryGetProperty(query, out propResult!)){
                    result = forceJson ? propResult.AsJson() : forceSnowflake ? propResult.AsSnowflake() : propResult.AsRaw();
                    return true;
                } else {
                    result = "";
                    return false;
                }
            else{
                if(!element.TryGetProperty(querySplit[0], out propResult!)) {
                    result = "";
                    return false;
                }

                if (forceJson) {
                    result = propResult.AsJson();
                    return true;
                } else if (forceSnowflake) {
                    result = propResult.AsSnowflake();
                    return true;
                }

                switch(querySplit[1]){
                    case "arg":
                        result = propResult.AsArg();
                        break;
                    case "escaped":
                        result = propResult.AsEscaped();
                        break;
                    case "string":
                        result = propResult.AsString();
                        break;
                    case "params":
                        result = propResult.AsParams();
                        break;
                    case "json":
                        result = propResult.AsJson();
                        break;
                    case "json-dm":
                        result = propResult.AsJsonDM();
                        break;
                    case "raw":
                        result = propResult.AsRaw();
                        break;
                    default:
                        _sawmill.Error($"Invalid winget query function \"{querySplit[1]}\" in \"{query}\"");
                        result = "";
                        return false;
                }

                return true;
            }
        }

        string GetProperty(string elementId) {
            var element = FindElementWithId(elementId);
            if (element == null) {
                _sawmill.Error($"Could not winget element {elementId} because it does not exist");
                return string.Empty;
            }

            var multiQuery = queryValue.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if(multiQuery.Length > 1) {
                var result = "";
                foreach(var query in multiQuery) {
                    if (!ParseAndTryGet(element, query, out var queryResult))
                        _sawmill.Error($"Could not winget property {query} on {element.Id}");
                    result += query+"="+queryResult + ";";
                }

                return result.TrimEnd(';');
            } else if (ParseAndTryGet(element, queryValue, out var value))
                return value;

            _sawmill.Error($"Could not winget property {queryValue} on {element.Id}");
            return string.Empty;
        }

        var hasWildcard = controlId.Contains(".*");
        var elementIds = ExpandElementIds(controlId);

        if (hasWildcard && elementIds.Length == 0) {
            return string.Empty;
        } else if (elementIds.Length == 0) {
            var queryResult = queryValue switch {
                // The server will actually never query this because it can predict the answer to be "true"
                // But also have it here in case a local winget ever wants it
                "hwmode" => "true",
                "windows" => string.Join(';',
                        Windows.Where(pair => !pair.Value.WindowDescriptor.IsPane.Value).Select(pair => pair.Key)),
                "panes" => string.Join(';',
                        Windows.Where(pair => pair.Value.WindowDescriptor.IsPane.Value).Select(pair => pair.Key)),
                "menus" => string.Join(';', Menus.Keys),
                "macros" => string.Join(';', MacroSets.Keys),
                "url" => _netManager.ServerChannel?.RemoteEndPoint.ToString() ?? string.Empty, // TODO: Port should be 0 "if connected to a local .dmb file"
                "dpi" => (_clyde.DefaultWindowScale.X.ToString(CultureInfo.InvariantCulture)),
                _ => null
            };

            if (queryResult is null) {
                _sawmill.Error($"Special winget \"{queryValue}\" is not implemented");
                return string.Empty;
            } else {
                return forceJson ? $"\"{HttpUtility.JavaScriptStringEncode(queryResult)}\"" : queryResult;
            }
        } else if (elementIds.Length == 1 && !hasWildcard) {
            return GetProperty(elementIds[0]);
        }

        var result = new StringBuilder(elementIds.Length * 6 - 1);

        for (int i = 0; i < elementIds.Length; i++) {
            var elementId = elementIds[i];

            result.Append(elementId);
            result.Append('.');
            result.Append(queryValue);
            result.Append('=');
            result.Append(GetProperty(elementId));

            if (i != elementIds.Length - 1)
                result.Append(';');
        }

        return result.ToString();
    }

    /// <summary>
    /// Splits a winget() id list on ';' and expands "window.*" (also "macroset.*" and "menu.*") into the ids of its children
    /// </summary>
    public string[] ExpandElementIds(string controlId) {
        var ids = controlId.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!controlId.Contains(".*"))
            return ids;

        var expanded = new List<string>();
        foreach (var id in ids) {
            if (!id.EndsWith(".*")) {
                expanded.Add(id);
                continue;
            }

            var parentId = id[..^2];
            if (Windows.TryGetValue(parentId, out var window)) {
                expanded.AddRange(window.ChildControls.Select(control => $"{parentId}.{control.Id.Value}"));
            } else if (MacroSets.TryGetValue(parentId, out var macroSet)) {
                expanded.AddRange(macroSet.Macros.Keys.Select(macroId => $"{parentId}.{macroId}"));
            } else if (Menus.TryGetValue(parentId, out var menu)) {
                expanded.AddRange(menu.MenuElementsById.Keys.Select(menuElementId => $"{parentId}.{menuElementId}"));
            } else {
                _sawmill.Error($"Could not winget element {id} because {parentId} does not exist");
            }
        }

        return expanded.ToArray();
    }

    /// <param name="control">The control it goes to, or null for the default output</param>
    /// <param name="value">The text, or null to clear the control</param>
    public void Output(string? control, string? value) {
        InterfaceControl? interfaceElement;
        string? data = null;

        if (control != null) {
            string[] split = control.Split(":");

            interfaceElement = (InterfaceControl?)FindElementWithId(split[0]);
            if (split.Length > 1) data = split[1];
        } else {
            interfaceElement = DefaultOutput;
        }

        // Without a JavaScript function, what's sent to a browser is its new page, or clears it
        if (interfaceElement is ControlBrowser browser && data == null) {
            if (string.IsNullOrEmpty(value))
                browser.SetFileSource(null);
            else
                ShowPage(browser, browser.Id.Value, value);

            return;
        }

        if (interfaceElement is ControlOutput output && value == null)
            output.Clear();
        else
            interfaceElement?.Output(value ?? string.Empty, data);
    }

    public void WinClone(string controlId, string cloneId) {
        if (Windows.ContainsKey(cloneId) || Menus.ContainsKey(cloneId))
            return; // BYOND leaves the one there is as it was

        ElementDescriptor? elementDescriptor = InterfaceDescriptor.GetElementDescriptor(controlId);

        elementDescriptor = elementDescriptor?.CreateCopy(_serializationManager, cloneId);

        // If window_name is "window", "pane", "menu", or "macro", and the skin file does not have a control of
        // that name already, we will create a new control of that type from scratch.
        if (elementDescriptor == null) {
            switch (controlId) {
                case "window":
                    elementDescriptor = new WindowDescriptor(cloneId);
                    break;
                case "menu":
                    elementDescriptor = new MenuDescriptor(cloneId);
                    break;
                case "macro":
                    elementDescriptor = new MacroSetDescriptor(cloneId);
                    break;
                default:
                    _sawmill.Error($"Invalid element to winclone \"{controlId}\"");
                    return;
            }
        }

        if (elementDescriptor is WindowDescriptor windowDescriptor) {
            // Cloned windows start off non-visible
            elementDescriptor = windowDescriptor.WithVisible(_serializationManager, false);
        }

        LoadDescriptor(elementDescriptor);
        if (elementDescriptor is WindowDescriptor && Windows.TryGetValue(cloneId, out var window)) {
            window.CreateChildControls();
        }
    }

    /// <summary>
    /// Has every window and control follow a change to the theme's colors
    /// </summary>
    public void ApplyTheme() {
        foreach (var window in Windows.Values) {
            window.ApplyTheme();
            foreach (var control in window.ChildControls)
                control.ApplyTheme();
        }
    }

    public void ClearInterface() {
        Reset();

        foreach (var prompt in _openPrompts.ToArray())
            prompt.Dismiss();

        DefaultWindow?.UIElement.Orphan();
        DefaultWindow = null;
        DreamStylesheet.SetTheme(_uiManager, null); // The main menu has the default look
        DefaultOutput = null;
        DefaultInfo = null;
        DefaultMap = null;
        DefaultInput = null;
    }

    private void Reset() {
        _uiManager.MainViewport.Visible = false;
        //close windows if they're open, and clear all child ui elements
        foreach (var window in Windows.Values){
            window.CloseChildWindow();
            window.UIElement.RemoveAllChildren();

            // Or a browser would keep its page and process, and a map other than the default one would go on drawing
            foreach (var control in window.ChildControls)
                control.Shutdown();
        }

        foreach (var macroSet in MacroSets.Values)
            macroSet.Shutdown();

        Windows.Clear();
        Menus.Clear();
        MacroSets.Clear();

        _inputManager.ResetAllBindings();
        SetupBaseDreamBinds();
    }

    private void LoadInterface(InterfaceDescriptor descriptor) {
        InterfaceDescriptor = descriptor;

        var defaultWindow = descriptor.WindowDescriptors.FirstOrDefault(window => window.IsDefault.Value);
        DreamStylesheet.SetTheme(_uiManager, defaultWindow?.Theme.Value);
        if (defaultWindow != null) {
            DreamStylesheet.SetThemeSettings(_uiManager, DreamStylesheet.ThemeSettingsOf(defaultWindow));
        }

        foreach (MacroSetDescriptor macroSet in descriptor.MacroSetDescriptors) {
            LoadDescriptor(macroSet);
        }

        foreach (MenuDescriptor menuDescriptor in InterfaceDescriptor.MenuDescriptors) {
            LoadDescriptor(menuDescriptor);
        }

        foreach (WindowDescriptor windowDescriptor in InterfaceDescriptor.WindowDescriptors) {
            LoadDescriptor(windowDescriptor);
        }

        foreach (ControlWindow window in Windows.Values) {
            window.CreateChildControls();

            foreach (InterfaceControl control in window.ChildControls) {
                if (control.IsDefault) {
                    switch (control) {
                        case ControlOutput controlOutput: DefaultOutput = controlOutput; break;
                        case ControlInfo controlInfo: DefaultInfo = controlInfo; break;
                        case ControlMap controlMap: DefaultMap = controlMap; break;
                        case ControlInput controlInput: DefaultInput = controlInput; break;
                    }
                }
            }
        }

        if (DefaultWindow == null)
            throw new Exception("Given DMF did not have a default window");

        // Verbs that came before the interface go in its info controls now
        if (_entitySystemManager.TryGetEntitySystem(out ClientVerbSystem? verbSystem))
            verbSystem.RefreshVerbs();

        LoadSavedParams();

        DefaultWindow.SetWorldName(_worldName); // The server only sends it again when it changes
        DefaultWindow.RegisterOnClydeWindow(_clyde.MainWindow);
        DefaultWindow.UIElement.Name = "MainWindow";
        LayoutContainer.SetAnchorRight(DefaultWindow.UIElement, 1);
        LayoutContainer.SetAnchorBottom(DefaultWindow.UIElement, 1);

        _uiManager.StateRoot.AddChild(DefaultWindow.UIElement);
    }

    private void OnWindowFocused(WindowFocusedEventArgs args) {
        if (Windows.Values.FirstOrDefault(window => window.GetClydeWindow() == args.Window) is { } controlWindow) {
            _sawmill.Verbose($"window id {controlWindow.Id} was {(args.Focused ? "focused" : "defocused")}");
            WindowDescriptor descriptor = (WindowDescriptor)controlWindow.ElementDescriptor;
            descriptor.Focus = new DMFPropertyBool(args.Focused);
            if (args.Focused && MacroSets.TryGetValue(descriptor.Macro.AsRaw(), out var windowMacroSet)) {
                InterfaceMacroSet.SetActive(_inputManager, windowMacroSet);
            }
        } else {
            _sawmill.Verbose($"window id was not found (probably a modal) but was {(args.Focused ? "focused" : "defocused")}");
        }
    }

    private void LoadDescriptor(ElementDescriptor descriptor) {
        switch (descriptor) {
            case MacroSetDescriptor macroSetDescriptor:
                InterfaceMacroSet macroSet = new(macroSetDescriptor, _inputManager, _uiManager);

                MacroSets[macroSet.Id.Value] = macroSet;
                _playerMacrosChanged = true; // It has none of the player's yet
                break;
            case MenuDescriptor menuDescriptor:
                InterfaceMenu menu = new(menuDescriptor);

                Menus.Add(menu.Id.Value, menu);
                break;
            case WindowDescriptor windowDescriptor:
                ControlWindow window = new ControlWindow(windowDescriptor);

                Windows.Add(windowDescriptor.Id.Value, window);
                if (window.IsDefault) {
                    DefaultWindow = window;
                }

                break;
        }
    }

    private void OnPromptFinished(int promptId, DreamValueType responseType, object? response) {
        var msg = new MsgPromptResponse {
            PromptId = promptId,
            Type = responseType,
            Value = response
        };

        _netManager.ClientSendMessage(msg);
    }
}

public sealed class CursorHolder(IClyde clyde) {
    public readonly ICursor? BaseCursor;
    public readonly ICursor? DragCursor = clyde.GetStandardCursor(StandardCursorShape.Crosshair);
    public readonly ICursor? OverCursor;
    public readonly ICursor? DropCursor = clyde.GetStandardCursor(StandardCursorShape.Hand);
    public readonly bool AllStateSet;

    public CursorHolder(IClyde clyde, DMIResource resource) : this(clyde) {
        if (resource.Description.States.ContainsKey("all")) { //all overrides all possible states
            BaseCursor = resource.GetStateAsImage(clyde, "all");
            DragCursor = BaseCursor;
            DropCursor = BaseCursor;
            OverCursor = BaseCursor;
            AllStateSet = true;
        } else {
            BaseCursor = resource.GetStateAsImage(clyde, "");
            OverCursor = resource.GetStateAsImage(clyde, "over");
            DragCursor = resource.GetStateAsImage(clyde, "drag");
            DropCursor = resource.GetStateAsImage(clyde, "drop");
        }
    }
}

public interface IDreamInterfaceManager {
    Dictionary<string, ControlWindow> Windows { get; }
    Dictionary<string, InterfaceMenu> Menus { get; }
    Dictionary<string, InterfaceMacroSet> MacroSets { get; }
    public ControlWindow? DefaultWindow { get; }
    public ControlOutput? DefaultOutput { get; }
    public ControlInfo? DefaultInfo { get; }
    public IEnumerable<ControlInfo> InfoControls { get; }
    public ControlMap? DefaultMap { get; }
    public ViewRange View { get; }
    public bool ShowPopupMenus { get; }
    public int IconSize { get; }
    public CursorHolder Cursors { get; }

    void Initialize();
    void FrameUpdate(FrameEventArgs frameEventArgs);
    InterfaceElement? FindElementWithId(string id);
    void SaveScreenshot(bool openDialog);
    void LoadInterfaceFromSource(string source);

    /// <summary>
    /// Removes the interface, as when leaving a replay
    /// </summary>
    void ClearInterface();

    /// <summary>
    /// Has every window and control follow a change to the theme's colors
    /// </summary>
    void ApplyTheme();

    /// <summary>
    /// What <c>MsgUpdateClientInfo</c> sets: the icon size, view, whether popup menus show, the cursor icon, and world.name
    /// </summary>
    void SetClientInfo(int iconSize, ViewRange view, bool showPopupMenus, int cursorResource, string worldName);

    public void OpenAlert(string title, string message, string button1, string? button2, string? button3, Action<DreamValueType, object?>? onClose);
    public void Prompt(DreamValueType types, string title, string message, string defaultValue, Action<DreamValueType, object?>? onClose);

    /// <summary>
    /// Asks the user to choose one of the values
    /// </summary>
    /// <param name="onClose">Gets the number of the one they chose, counting from 0, or null if they cancelled</param>
    public void PromptList(string title, string message, string defaultValue, bool canCancel, string[] values, Action<DreamValueType, object?>? onClose);

    /// <summary>
    /// Asks the user for an argument of a verb. Unlike the other prompts this one can always be cancelled, and then the verb isn't run.
    /// </summary>
    /// <param name="types">What to ask for. With <see cref="DreamValueType.Null"/> there's a button to leave it out.</param>
    /// <param name="title">The prompt's title</param>
    /// <param name="message">The text above the input</param>
    /// <param name="choices">What to choose from, or null to let the user enter a value</param>
    /// <param name="onClose">Gets <see cref="DreamValueType.Null"/> if they cancelled, <see cref="DreamValueType.Anything"/> and null
    /// if they left it out, the number of the choice counting from 0, or the value they entered</param>
    public void PromptVerbArgument(DreamValueType types, string title, string message, string[]? choices, Action<DreamValueType, object?> onClose);

    /// <summary>
    /// Lets the user pick one of their files
    /// </summary>
    /// <param name="types">What the file is for, any of <see cref="FileUpload.Types"/></param>
    /// <returns>The file's name and contents, or null if they cancelled or it can't be used</returns>
    public Task<(string Name, byte[] Data)?> PickFile(DreamValueType types);

    /// <summary>
    /// Tells the user what's wrong with a command or verb they ran
    /// </summary>
    /// <param name="problem">What's wrong</param>
    /// <param name="usage">How to write the command, or null</param>
    /// <param name="inStatusBar">Whether to show it in the status bar if there's no output to see it in</param>
    public void ShowCommandProblem(string problem, string? usage, bool inStatusBar);

    /// <summary>Clears what <see cref="ShowCommandProblem"/> put in the status bar</summary>
    public void ClearCommandProblem();

    /// <summary>
    /// Runs a client command, or a verb with the arguments after its name
    /// </summary>
    /// <param name="fullCommand">The command and its arguments</param>
    /// <param name="isRepeating">Whether to run it every tick, until the key is let go of</param>
    /// <param name="typed">Whether the player wrote all of it. A text argument then has to start with a quote.</param>
    /// <returns>False if there's no such command, or its arguments aren't valid</returns>
    public bool RunCommand(string fullCommand, bool isRepeating = false, bool typed = false);

    /// <inheritdoc cref="CommandArguments.Complete"/>
    public string? CompleteCommand(string command);

    public void StopRepeatingCommand(string command);
    public void WinSet(string? controlId, string winsetParams);
    public string WinGet(string controlId, string queryValue, bool forceJson = false, bool forceSnowflake = false);

    /// <inheritdoc cref="ParamsHelpers.ExpandEmbeddedWingets"/>
    public string ExpandEmbeddedWingets(string text, bool raw = false);

    public string[] ExpandElementIds(string controlId);

    /// <summary>
    /// Saves the current values of the element's saved-params, so they're restored the next time this server is joined
    /// </summary>
    public void SaveParams(InterfaceElement element);

    /// <summary>
    /// Saves the current values of every element's saved-params, so they're restored the next time this server is joined
    /// </summary>
    public void SaveAllParams();
}
