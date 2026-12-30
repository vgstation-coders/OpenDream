using System.Linq;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace OpenDreamClient.Interface;

/// <summary>
/// Gives the focus to the main window when another of the game's windows closes.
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
internal sealed partial class MainWindowFocus : IPostInjectInit {
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IUserInterfaceManager _uiManager = default!;

    /// <summary>Whether this is needed. Elsewhere the window manager picks the next window, by other rules.</summary>
    internal bool IsWindows = Environment.NewLine == "\r\n"; // The sandbox allows no better way to tell

    private OSWindow? _steppingWindow;

    /// <summary>
    /// Prompts that were shown over another of the game's windows, and haven't lost the focus since they got it.
    /// Typing is the control in the window below that had the keyboard.
    /// </summary>
    private readonly Dictionary<OSWindow, (IClydeWindow Below, Control? Typing, bool GotFocus)> _prompts = new();

    /// <summary>The control that gets the keyboard back once its window has the focus</summary>
    private Control? _typing;

    void IPostInjectInit.PostInject() {
        _clyde.OnWindowFocused += OnWindowFocused;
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
    /// Hides a window, and gives the main window the focus if the hidden one had it
    /// </summary>
    public void Hide(IClydeWindow window) {
        TakeFrom(window);
        window.IsVisible = false;
        GiveToMain();
    }

    /// <summary>
    /// Remembers where in the game the player is typing. Call this before the prompt's window is shown.
    /// </summary>
    public void OpeningPrompt(OSWindow prompt) {
        _prompts.Remove(prompt);

        var below = _clyde.AllWindows.FirstOrDefault(window => window.IsFocused);
        if (below == null || below == _clyde.MainWindow || below == prompt.ClydeWindow)
            return;

        var typing = _uiManager.KeyboardFocused;
        _prompts[prompt] = (below, typing?.Root?.Window == below ? typing : null, false);
    }

    /// <summary>
    /// Hides a prompt's window. If it opened over a popup or another prompt, the player may be typing there, and goes
    /// on there. That's where Windows goes by itself, unless the prompt has lost the focus in the meantime.
    /// </summary>
    public void HidePrompt(OSWindow prompt) {
        var remembers = _prompts.Remove(prompt, out var state) &&
                        state is { GotFocus: true, Below: { IsDisposed: false, IsVisible: true } };
        if (prompt.ClydeWindow is not { } window)
            return;

        if (!remembers) {
            Hide(window);
            return;
        }

        // The engine would do this, but the prompt took the keyboard before it heard that the window below lost the focus
        _typing = state.Typing;
        window.IsVisible = false;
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

    private void TakeFrom(IClydeWindow? window) {
        // Not if the player is in another program: that one has to stay in front
        if (window is { IsVisible: true, IsFocused: true } && _steppingWindow?.ClydeWindow is { } steppingWindow) {
            steppingWindow.Title = _clyde.MainWindow.Title; // Screen readers may say it
            steppingWindow.IsVisible = true;
        }
    }

    private void GiveToMain() {
        if (_steppingWindow?.ClydeWindow is { IsVisible: true } steppingWindow)
            steppingWindow.IsVisible = false;
    }

    private void OnWindowFocused(WindowFocusedEventArgs args) {
        if (args.Focused) {
            // If it's another window, the player or the window manager went there instead
            if (_typing is { VisibleInTree: true } typing && typing.Root?.Window == args.Window)
                typing.GrabKeyboardFocus();
            _typing = null;
        }

        foreach (var (prompt, state) in _prompts) {
            if (prompt.ClydeWindow != args.Window)
                continue;

            if (args.Focused)
                _prompts[prompt] = state with { GotFocus = true };
            else if (state.GotFocus) // Or it's from when this window was hidden after its last prompt
                _prompts.Remove(prompt);
            return;
        }
    }
}
