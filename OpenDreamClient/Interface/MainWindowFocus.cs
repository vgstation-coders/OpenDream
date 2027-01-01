using System.Linq;
using OpenDreamClient.Interface.Controls;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace OpenDreamClient.Interface;

/// <summary>
/// Gives the focus to the main window when another of the game's windows closes, and to any of them when the game asks for it.
/// </summary>
/// <remarks>
/// When the window in front closes, Windows goes back to the one that had the focus before it, but remembers only one.
/// Once a prompt over a popup has closed, or the player has been in another program, it has none to go back to when the
/// popup closes. It then brings the last other program to the front, which can cover the whole game.
/// <br/>
/// The engine can't bring a window to the front. But a window without a title bar has the WS_POPUP style, and when one of
/// those is hidden, Windows goes to the window that owns it. So a tiny one of the main window's takes the focus for the
/// moment that the other window closes.
/// </remarks>
internal sealed partial class MainWindowFocus {
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IUserInterfaceManager _uiManager = default!;

    /// <summary>Whether this is needed. Elsewhere the window manager picks the next window, by other rules.</summary>
    internal bool IsWindows = Environment.NewLine == "\r\n"; // The sandbox allows no better way to tell

    private OSWindow? _steppingWindow;

    /// <summary>
    /// The windows of prompts that were shown over another of the game's windows, and whether they haven't lost the focus
    /// since they got it
    /// </summary>
    private readonly Dictionary<IClydeWindow, (IClydeWindow Below, bool GotFocus)> _prompts = new();

    /// <summary>
    /// What the game asked to have the keyboard in a window, until that window next gets the focus. Null is the map: the
    /// keys go to the macros. A request belongs to its window, so it doesn't matter why or when the window gets the focus.
    /// </summary>
    private readonly Dictionary<IClydeWindow, Control?> _requests = new();

    /// <summary>
    /// The windows this has asked the system to put in front and that the engine hasn't told of yet, in that order, once
    /// for each time. Only used to decide whether a window has to be brought forward, and whether the main window has to
    /// take over from one that's hidden. A focus event for any other window is the player's doing.
    /// </summary>
    private readonly List<IClydeWindow> _expected = new();

    /// <summary>
    /// The window that has the focus as far as the engine has told. A window can say that it has it a moment earlier.
    /// </summary>
    private IClydeWindow? _told;

    /// <summary>
    /// The window in front once the system has done all it was asked to, or null if the player is in another program
    /// </summary>
    private IClydeWindow? Front => _expected.Count > 0 ? _expected[^1] : _told ?? _clyde.AllWindows.FirstOrDefault(window => window.IsFocused);

    private bool IsFront(IClydeWindow window) => _expected.Count > 0 ? _expected[^1] == window : window == _told || window.IsFocused;

    /// <summary>
    /// Tells browsers which window gained focus and whether a map requested the keys for the macros.
    /// </summary>
    public event Action<IClydeWindow, bool>? WindowFocused;

    /// <summary>
    /// Call this once the engine's UI is initialized. It gives the keyboard back to what had it in a window that gets the
    /// focus, and this has to come after that.
    /// </summary>
    public void Initialize() {
        _clyde.OnWindowFocused += OnWindowFocused;
        _told = _clyde.MainWindow; // It starts with the focus
    }

    /// <summary>
    /// Gives the main window the focus when the player or the game closes this window while it has the focus
    /// </summary>
    public void ReturnAfterClosing(OSWindow window) {
        Prepare();
        window.Closing += args => {
            if (!args.Cancel)
                TakeFrom(window.ClydeWindow);
        };
        window.Closed += GiveToMain;
    }

    /// <summary>
    /// Shows a window, which gives it the focus
    /// </summary>
    public void Show(IClydeWindow window) {
        if (window.IsVisible)
            return;

        window.IsVisible = true;
        WasShown(window);
    }

    /// <summary>
    /// Shows a prompt's window. The prompt takes the keyboard once the window has the focus: until then the window below
    /// has it, and the engine only remembers what had the keyboard there when that window loses the focus.
    /// </summary>
    /// <param name="prompt">The prompt's window</param>
    /// <param name="typing">What in the prompt gets the keyboard, if anything</param>
    public void Show(OSWindow prompt, Control? typing) {
        var window = prompt.Create();
        _prompts.Remove(window);
        if (Front is { } below && below != _clyde.MainWindow && below != window)
            _prompts[window] = (below, false);

        prompt.Show();
        WasShown(window);
        _requests[window] = typing;
    }

    /// <summary>
    /// Call this after showing a window in another way than with <see cref="Show(IClydeWindow)"/>
    /// </summary>
    public void WasShown(IClydeWindow? window) {
        if (window == null)
            return;

        if (Front != null) // Not from another program
            _expected.Add(window);
    }

    /// <summary>
    /// Hides a window, and gives the main window the focus if the hidden one had it
    /// </summary>
    public void Hide(IClydeWindow window) {
        TakeFrom(window);
        window.IsVisible = false;
        GiveToMain();
    }

    /// <summary>
    /// Hides a prompt's window. If it opened over a popup or another prompt, the player may be typing there, and goes
    /// on there. That's where Windows goes by itself, unless the prompt has lost the focus in the meantime.
    /// </summary>
    public void HidePrompt(OSWindow prompt) {
        if (prompt.ClydeWindow is not { } window)
            return;

        var remembers = _prompts.Remove(window, out var state) &&
                        state is { GotFocus: true, Below: { IsDisposed: false, IsVisible: true } };
        if (remembers && window.IsFocused && _expected.All(expected => expected == window))
            _expected.Add(state.Below); // So the main window doesn't take over

        Hide(window);
    }

    /// <summary>
    /// Does what a control's focus=true does: it gets the keyboard, and its window the focus. As in BYOND, that's so with
    /// another of the game's windows in front, but not with another program. BYOND also gives the keys to a control in a
    /// hidden window, where nobody can see what they do. This leaves them where they are.
    /// </summary>
    /// <param name="control">The control</param>
    /// <param name="typing">What in it gets the keyboard, or null if the keys go to the macros</param>
    public void GiveKeyboard(Control control, Control? typing) {
        if (!control.VisibleInTree || control.Root?.Window is not { IsVisible: true } window)
            return;

        if (window == _told || window.IsFocused)
            Give(typing);
        if (!IsFront(window) && Front != null && BringForward(window)) // Not from another program
            _expected.Add(window);

        // The engine gives a window that gets the focus what had the keyboard there before, so the rest waits for that.
        // What has it in the window the engine knows to be in front is what it will remember, but not that nothing had it.
        if (window == _told && (typing != null || _expected.Count == 0))
            _requests.Remove(window);
        else
            _requests[window] = typing;

        if (typing != null || IsFront(window))
            return;

        // It stays behind. Typing has to wait until the player turns to it, but the macros get the keys with any of the
        // game's windows in front, also the ones on their way.
        _uiManager.ReleaseKeyboardFocus();
        foreach (var coming in _expected)
            _requests[coming] = null;
    }

    private void Give(Control? typing) {
        if (typing == null)
            _uiManager.ReleaseKeyboardFocus();
        else if (typing is InputLineEdit input)
            input.StartTyping();
        else if (typing.VisibleInTree)
            typing.GrabKeyboardFocus();
    }

    /// <summary>
    /// Brings one of the game's windows in front of another, if it can: that takes Windows
    /// </summary>
    private bool BringForward(IClydeWindow window) {
        if (window == _clyde.MainWindow) {
            var steps = ShowSteppingWindow();
            GiveToMain();
            return steps;
        }

        // Windows brings a window that's shown to the front. It has no time to disappear from the screen. The main
        // window can't do this, as every other window is one of its own and would go with it.
        if (IsWindows) {
            window.IsVisible = false;
            window.IsVisible = true;
        }

        return IsWindows;
    }

    /// <summary>
    /// Creates the window this needs. Best done along with another window, as it takes a moment.
    /// </summary>
    public void Prepare() {
        if (!IsWindows || _steppingWindow is { ClydeWindow: not null })
            return;

        // An OSWindow, though there's nothing in it: the engine has errors each frame that it shows a window it never drew to
        _steppingWindow = new OSWindow {
            SetWidth = 2, // So it's still a pixel at half UI scale
            SetHeight = 2,
            Owner = _clyde.MainWindow,
            StartupLocation = WindowStartupLocation.CenterOwner,
            WindowStyles = OSWindowStyles.NoTitleBar
        };
        _steppingWindow.Create();
    }

    /// <summary>
    /// Call this before a window is hidden or closed, and <see cref="GiveToMain"/> after
    /// </summary>
    private void TakeFrom(IClydeWindow? window) {
        if (window == null)
            return;

        _requests.Remove(window);
        _expected.RemoveAll(expected => expected == window);

        // Not if the player is in another program: that one has to stay in front. Nor if a window that was just shown is
        // already in front of this one, as far as Windows is concerned. Without the stepping window the system picks
        // the next window, and until that's told, this one stands for it.
        if (_expected.Count == 0 && window is { IsVisible: true, IsFocused: true })
            _expected.Add(ShowSteppingWindow() ? _clyde.MainWindow : window);
    }

    private bool ShowSteppingWindow() {
        if (_steppingWindow?.ClydeWindow is not { } steppingWindow)
            return false;

        steppingWindow.Title = _clyde.MainWindow.Title; // Screen readers may say it
        steppingWindow.IsVisible = true;
        return true;
    }

    private void GiveToMain() {
        if (_steppingWindow?.ClydeWindow is { IsVisible: true } steppingWindow)
            steppingWindow.IsVisible = false;
    }

    private void OnWindowFocused(WindowFocusedEventArgs args) {
        var window = args.Window;
        if (window == _steppingWindow?.ClydeWindow) // It passes the focus on
            return;

        if (args.Focused)
            _told = window;
        else if (_told == window)
            _told = null;

        if (_prompts.TryGetValue(window, out var prompt)) {
            if (args.Focused)
                _prompts[window] = prompt with { GotFocus = true };
            else if (prompt.GotFocus) // Or it's from when this window was hidden after its last prompt
                _prompts.Remove(window);
        }

        if (!args.Focused || window is not { IsVisible: true, IsDisposed: false }) // Or it was taken away in the meantime
            return;

        // The ones before it won't get it anymore. If it's none of them, the player went somewhere.
        var index = _expected.IndexOf(window);
        _expected.RemoveRange(0, index < 0 ? _expected.Count : index + 1);

        var wasAsked = _requests.TryGetValue(window, out var typing);
        if (wasAsked) {
            Give(typing);
            if (!_expected.Contains(window)) // Or it loses the focus and gets it again
                _requests.Remove(window);
        }

        WindowFocused?.Invoke(window, wasAsked && typing == null);
    }
}
