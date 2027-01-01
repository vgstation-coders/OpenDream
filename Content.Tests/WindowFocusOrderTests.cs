using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Moq;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using OpenDreamClient.Interface.Prompts;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.WebView;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Serialization.Manager;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// Where the keyboard ends up after the game and the player did something with the windows, against a made-up window system.
/// The engine tells of a window's focus later than it changes, so each case runs with three timings: the system does what
/// it's asked at once and tells later, does all of it before the next frame, or does one thing a frame.
/// </summary>
/// <remarks>
/// Lower case is what the game does, all in one go. Upper case is the player, who acts once that has settled.
/// The result is the window in front and what has the keyboard, or - if the keys go to the macros.
/// </remarks>
[TestFixture, TestOf(typeof(MainWindowFocus))]
public sealed class WindowFocusOrderTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private sealed class Window {
        public string Name = "";
        public bool Visible, Disposed;
        public IClydeWindow ClydeWindow = default!;
        public LineEdit? Field;
        public Control? Map;
        public ControlBrowser? Page;
    }

    private IUserInterfaceManager _uiManager = default!;
    private MainWindowFocus _focus = default!;
    private IClyde _realClyde = default!;
    private bool _wasWindows;
    private int _lastId = 9000;

    // The made-up window system. Requests are what the client asked of it, and events what it's yet to tell the client.
    private readonly List<Window> _windows = new();
    private readonly List<Window> _recent = new(); // The last one had the focus last
    private readonly HashSet<Window> _shown = new();
    private readonly Queue<Action> _requests = new();
    private readonly Queue<(bool Focused, Window Window)> _events = new();
    private Window? _front;
    private int _timing;
    private bool _leavesBehind, _isAway; // New windows don't get the focus; the player is in another program
    private Window _main = default!, _popup1 = default!, _popup2 = default!, _skin = default!;
    private readonly List<(PromptWindow Prompt, Window Window)> _prompts = new();

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real one needs a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
    }

    [OneTimeSetUp]
    public void Initialize() {
        IoCManager.Resolve<ISerializationManager>().Initialize();
        _uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        _uiManager.GetType().GetMethod("InitializeTesting")!.Invoke(_uiManager, null);

        // The engine only makes this for a whole client. Headless, its browsers show nothing and run no scripts.
        var webViewManager = Activator.CreateInstance(typeof(WebViewControl).Assembly.GetType("Robust.Client.WebView.WebViewManager")!)!;
        var preInitialize = webViewManager.GetType().GetMethod("PreInitialize")!;
        preInitialize.Invoke(webViewManager, [IoCManager.Instance, Enum.Parse(preInitialize.GetParameters()[1].ParameterType, "Headless")]);
        IoCManager.BuildGraph();

        _focus = IoCManager.Resolve<MainWindowFocus>();
        _realClyde = (IClyde)GetField("_clyde")!;
        _wasWindows = _focus.IsWindows;
    }

    [OneTimeTearDown]
    public void UseRealWindows() {
        SetField("_clyde", _realClyde);
        SetField("_steppingWindow", null);
        _focus.IsWindows = _wasWindows;
    }

    // BYOND 516.1689 ends up the same with each of these: the last request wins
    [TestCase("main", "browse1 main.map", "main:-")]
    [TestCase("main", "browse1 main.field", "main:main.field")]
    [TestCase("main", "browse1 browse2 main.map", "main:-")]
    [TestCase("main", "browse1 browse2 main.field", "main:main.field")]
    [TestCase("main", "browse1 browse2 p1.page", "p1:p1.page")]
    [TestCase("main", "browse1 main.map close1", "main:-")]
    [TestCase("main", "browse1 input", "prompt0:prompt0.text")]
    [TestCase("main", "browse1 p1.page input", "prompt0:prompt0.text")]
    [TestCase("main", "input main.map", "main:-")]
    [TestCase("main", "showskin main.map", "main:-")]
    [TestCase("main", "showskin skin.field main.map skin.field", "skin:skin.field")]
    [TestCase("p1", "main.map browse2", "p2:p2.page")]
    [TestCase("p1", "main.map p1.page", "p1:p1.page")]
    [TestCase("p1", "p1.page main.map", "main:-")]
    [TestCase("p1", "main.map p1.page main.map", "main:-")]
    [TestCase("p1", "browse2 main.map p2.page", "p2:p2.page")]
    [TestCase("p1", "browse2 close1", "p2:p2.page")]
    [TestCase("p1", "close1 browse2", "p2:p2.page")]
    [TestCase("p1", "main.map input", "prompt0:prompt0.text")]
    [TestCase("p1", "main.map browse2 input", "prompt0:prompt0.text")]
    [TestCase("main", "input ANSWER", "main:-")]
    [TestCase("main.field", "input ANSWER", "main:main.field")]
    // BYOND goes to the main window after each of these, where the player may type into the macros
    [TestCase("p1", "input ANSWER", "p1:p1.page")]
    [TestCase("p1.field", "input ANSWER", "p1:p1.field")]
    [TestCase("p1.field", "input input ANSWER", "prompt0:prompt0.text")]
    // What's asked for during a prompt
    [TestCase("p1.field", "input PROMPT main.map", "main:-")]
    [TestCase("p1.field", "input main.map main.field ANSWER", "main:main.field")]
    // The player's own choice stands
    [TestCase("p1.field", "MAIN P1", "p1:p1.field")]
    [TestCase("main", "browse1 main.map P1", "p1:p1.page")]
    [TestCase("main.field", "browse1 MAIN", "main:main.field")]
    [TestCase("main", "AWAY browse1", "away:-")]
    [TestCase("main", "AWAY browse1 P1", "p1:p1.page")]
    [TestCase("main", "AWAY browse1 browse2 P1", "p1:p1.page")]
    [TestCase("p1", "AWAY main.map", "away:-")]
    [TestCase("main", "AWAY input PROMPT", "prompt0:prompt0.text")]
    [TestCase("main", "AWAY browse1 main.map P1 main.map", "main:-")]
    // A window that gets the focus twice
    [TestCase("p1", "browse2 p2.map p1.map p2.map", "p2:-")]
    [TestCase("p1", "main.map showskin P1 input p1.map", "p1:-")]
    public void KeyboardGoesWhereItWasAskedTo(string state, string actions, string result) => Check(true, false, state, actions, result);

    /// <summary>
    /// Elsewhere the client can't bring a window forward. The macros get the keys anyway, and typing waits for the player.
    /// </summary>
    [TestCase("main", "browse1 main.map", "p1:-")]
    [TestCase("main", "browse1 main.field", "p1:p1.page")]
    [TestCase("main", "browse1 main.field MAIN", "main:main.field")]
    [TestCase("p1", "main.map", "p1:-")]
    [TestCase("p1.field", "main.field", "p1:p1.field")]
    [TestCase("p1.field", "main.field MAIN", "main:main.field")]
    [TestCase("main", "browse1 input", "prompt0:prompt0.text")]
    [TestCase("p1", "main.map browse2 input", "prompt0:prompt0.text")]
    [TestCase("main.field", "input ANSWER", "main:main.field")]
    [TestCase("p1.field", "input ANSWER", "p1:p1.field")]
    [TestCase("p1", "input main.field", "prompt0:prompt0.text")]
    [TestCase("main", "browse1 browse2 close1", "p2:p2.page")]
    public void KeyboardStaysInFrontOnLinux(string state, string actions, string result) => Check(false, false, state, actions, result);

    /// <summary>
    /// Some window managers don't give new windows the focus
    /// </summary>
    [TestCase("main", "browse1 main.field", "main:main.field")]
    [TestCase("main", "browse1 P1", "p1:p1.page")]
    [TestCase("main", "input", "main:-")]
    [TestCase("main.field", "input", "main:main.field")]
    [TestCase("main.field", "input PROMPT", "prompt0:prompt0.text")]
    public void WindowLeftBehindTakesNothing(string state, string actions, string result) => Check(false, true, state, actions, result);

    /// <summary>
    /// Hiding and showing a window could make it flash in the taskbar, or take the focus from the other program
    /// </summary>
    [TestCase("main.map")]
    [TestCase("p1.field")]
    [TestCase("skin.page")]
    public void NoWindowMovesWhileThePlayerIsInAnotherProgram(string request) {
        Start(true, "p1");
        try {
            _focus.Show(_skin.ClydeWindow);
            Activate(_popup1);
            Act("AWAY");
            Settle();
            _timing = 1;
            Act(request);
            Assert.That(_requests, Is.Empty);
        } finally {
            Stop();
        }
    }

    private void Check(bool isWindows, bool leavesBehind, string state, string actions, string result) {
        for (var timing = 0; timing < 3; timing++) {
            Start(isWindows, state);
            _timing = timing;
            _leavesBehind = leavesBehind;
            string end;
            try {
                foreach (var action in actions.Split(' ')) {
                    var isPlayer = char.IsUpper(action[0]);
                    if (isPlayer)
                        Settle();
                    Act(action);
                    if (isPlayer)
                        Settle();
                }

                Settle();
                end = $"{_front?.Name ?? "away"}:{Keyboard()}";
            } finally {
                Stop();
            }

            Assert.That(end, Is.EqualTo(result), $"With timing {timing}");
        }
    }

    private void Act(string action) {
        switch (action) {
            case "browse1": Browse(_popup1); break;
            case "browse2": Browse(_popup2); break;
            case "close1": CloseWindow(_popup1); break;
            case "showskin": _focus.Show(_skin.ClydeWindow); break;
            case "input": OpenPrompt(); break;
            case "ANSWER": AnswerPrompt(); break;
            case "AWAY": _isAway = true; SetFront(null); break;
            case "MAIN": Activate(_main); break;
            case "P1": Activate(_popup1); break;
            case "PROMPT": Activate(_prompts[^1].Window); break;
            default:
                var parts = action.Split('.');
                var window = _windows.Single(window => window.Name == parts[0]);
                if (parts[1] == "page")
                    window.Page!.SetProperty("focus", "true");
                else
                    _focus.GiveKeyboard(parts[1] == "map" ? window.Map! : window.Field!, parts[1] == "map" ? null : window.Field);
                break;
        }
    }

    private void Activate(Window window) {
        _isAway = false;
        SetFront(window);
    }

    private void Browse(Window window) { // As BrowsePopup does
        window.ClydeWindow.IsVisible = true;
        _focus.WasShown(window.ClydeWindow);
    }

    private void OpenPrompt() {
        var window = Make($"prompt{_prompts.Count}", false);
        var host = new PromptHostWindow(_main.ClydeWindow);
        UseWindow(host, window);
        var prompt = new TextPrompt("Title", "Message", "", false, null);
        host.ShowPrompt(prompt);
        _prompts.Add((prompt, window));
    }

    private void AnswerPrompt() {
        var prompt = _prompts[^1].Prompt;
        _prompts.RemoveAt(_prompts.Count - 1);
        prompt.Dismiss();
    }

    private void CloseWindow(Window window) { // As an OSWindow does it, see MainWindowFocus.ReturnAfterClosing
        typeof(MainWindowFocus).GetMethod("TakeFrom", Members)!.Invoke(_focus, [window.ClydeWindow]);
        window.Page!.Shutdown();
        window.Disposed = true;
        Request(() => {
            _shown.Remove(window);
            _recent.Remove(window);
            if (_front == window)
                SetFront(_recent.LastOrDefault(_shown.Contains) ?? _main);
        });
        _uiManager.DestroyWindowRoot(window.ClydeWindow);
        window.Visible = false;
        typeof(MainWindowFocus).GetMethod("GiveToMain", Members)!.Invoke(_focus, []);
    }

    private string Keyboard() {
        if (_uiManager.KeyboardFocused is not { } focused)
            return "-";

        var window = _windows.FirstOrDefault(window => window.ClydeWindow == focused.Root?.Window);
        return $"{window?.Name}.{(focused is WebViewControl ? "page" : focused == window?.Field ? "field" : "text")}";
    }

    private void SetFront(Window? window) {
        if (_front == window)
            return;

        if (_front != null)
            _events.Enqueue((false, _front));
        _front = window;
        if (window == null)
            return;

        _events.Enqueue((true, window));
        _recent.Remove(window);
        _recent.Add(window);
    }

    private void SetVisible(Window window, bool visible) {
        if (window.Visible == visible)
            return;

        window.Visible = visible;
        Request(() => {
            if (visible) {
                _shown.Add(window);
                if (!_isAway && !_leavesBehind)
                    SetFront(window);
                return;
            }

            _shown.Remove(window);
            _recent.Remove(window);
            if (_front == window) // The stepping window's owner is the main window
                SetFront(window.Name == "step" ? _main : _recent.LastOrDefault(_shown.Contains) ?? _main);
        });
    }

    private void Request(Action request) {
        if (_timing == 0)
            request();
        else
            _requests.Enqueue(request);
    }

    private void Settle() {
        do {
            if (_timing == 1) {
                while (_requests.TryDequeue(out var request))
                    request();
            } else if (_requests.TryDequeue(out var request)) {
                request();
            }

            while (_events.TryDequeue(out var next)) {
                var args = new WindowFocusedEventArgs(next.Focused, next.Window.ClydeWindow);
                _uiManager.GetType().GetMethod("ClydeOnWindowFocused", Members)!.Invoke(_uiManager, [args]); // The engine hears of it first
                typeof(MainWindowFocus).GetMethod("OnWindowFocused", Members)!.Invoke(_focus, [args]);
            }
        } while (_requests.Count > 0 || _events.Count > 0);
    }

    /// <param name="isWindows">Whether the client can bring windows forward</param>
    /// <param name="state">What had the keyboard before: main (the macros), main.field, p1 (its page) or p1.field</param>
    private void Start(bool isWindows, string state) {
        _timing = 0;
        _leavesBehind = _isAway = false;
        _front = null;
        _uiManager.ReleaseKeyboardFocus();

        _main = Make("main");
        _popup1 = MakePopup("p1");
        _popup2 = MakePopup("p2");
        _skin = MakePopup("skin");
        var clyde = new Mock<IClyde>();
        clyde.SetupGet(mock => mock.MainWindow).Returns(_main.ClydeWindow);
        clyde.SetupGet(mock => mock.AllWindows).Returns(() => _windows.Where(window => !window.Disposed).Select(window => window.ClydeWindow).ToArray());
        SetField("_clyde", clyde.Object);

        _focus.IsWindows = isWindows;
        OSWindow? steppingWindow = null;
        if (isWindows) {
            steppingWindow = new OSWindow();
            UseWindow(steppingWindow, Make("step", false));
            steppingWindow.Create();
        }

        SetField("_steppingWindow", steppingWindow);
        _main.ClydeWindow.IsVisible = true;
        Settle();
        if (state.StartsWith("p1"))
            Browse(_popup1);
        Settle();
        if (state.EndsWith(".field"))
            (state == "p1.field" ? _popup1 : _main).Field!.GrabKeyboardFocus();
    }

    private void Stop() {
        _timing = 0;
        _requests.Clear();
        while (_prompts.Count > 0)
            AnswerPrompt();
        _requests.Clear();
        _events.Clear();
        _uiManager.ReleaseKeyboardFocus();
        foreach (var window in _windows) {
            window.Page?.Shutdown();
            _uiManager.DestroyWindowRoot(window.ClydeWindow);
        }

        _windows.Clear();
        _recent.Clear();
        _shown.Clear();
        SetField("_told", null);
        ((IList)GetField("_expected")!).Clear();
        ((IDictionary)GetField("_requests")!).Clear();
        ((IDictionary)GetField("_prompts")!).Clear();
    }

    private Window Make(string name, bool hasContents = true) {
        var window = new Window { Name = name };
        var mock = new Mock<IClydeWindow>();
        mock.SetupGet(clydeWindow => clydeWindow.Id).Returns(new WindowId(_lastId++));
        mock.SetupGet(clydeWindow => clydeWindow.Title).Returns(name);
        mock.SetupGet(clydeWindow => clydeWindow.Size).Returns(new Vector2i(1000, 1000));
        mock.SetupGet(clydeWindow => clydeWindow.RenderTarget.Size).Returns(new Vector2i(1000, 1000));
        mock.SetupGet(clydeWindow => clydeWindow.ContentScale).Returns(Vector2.One);
        mock.SetupGet(clydeWindow => clydeWindow.IsFocused).Returns(() => _front == window);
        mock.SetupGet(clydeWindow => clydeWindow.IsDisposed).Returns(() => window.Disposed);
        mock.SetupGet(clydeWindow => clydeWindow.IsVisible).Returns(() => window.Visible);
        mock.SetupSet(clydeWindow => clydeWindow.IsVisible = It.IsAny<bool>()).Callback((bool visible) => SetVisible(window, visible));
        window.ClydeWindow = mock.Object;
        _windows.Add(window);

        if (hasContents) {
            var root = _uiManager.CreateWindowRoot(window.ClydeWindow);
            root.AddChild(window.Field = new LineEdit());
            root.AddChild(window.Map = new Control());
        }

        return window;
    }

    private Window MakePopup(string name) {
        var window = Make(name);
        var element = new ControlWindow(new WindowDescriptor(name, [
            new ControlDescriptorBrowser {
                Id = new DMFPropertyString("browser"),
                Type = new DMFPropertyString("BROWSER"),
                Size = new DMFPropertySize(100, 100)
            }
        ]));
        element.CreateChildControls();
        element.UIElement.Orphan();
        _uiManager.GetWindowRoot(window.ClydeWindow)!.AddChild(element.UIElement);
        window.Page = (ControlBrowser)element.ChildControls.Single();
        return window;
    }

    private static void UseWindow(OSWindow osWindow, Window window) {
        var clyde = new Mock<IClyde>();
        clyde.Setup(mock => mock.CreateWindow(It.IsAny<WindowCreateParameters>())).Returns(window.ClydeWindow);
        typeof(OSWindow).GetField("_clyde", Members)!.SetValue(osWindow, clyde.Object);
    }

    private object? GetField(string name) => typeof(MainWindowFocus).GetField(name, Members)!.GetValue(_focus);

    private void SetField(string name, object? value) => typeof(MainWindowFocus).GetField(name, Members)!.SetValue(_focus, value);
}
