using System.ComponentModel;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace OpenDreamClient.Interface.Prompts;

/// <summary>
/// The window a prompt is shown in. It's hidden when the prompt closes, and on Windows the next prompt is shown in it.
/// That dates from before v300 of RobustToolbox, which never freed the graphics context of a window it destroyed.
/// </summary>
internal sealed partial class PromptHostWindow : OSWindow {
    [Dependency] private MainWindowFocus _mainWindowFocus = default!;

    private readonly IClydeWindow _owner;
    private readonly Vector2i _ownerSize;
    private readonly Vector2 _ownerScale;

    private Vector2i _centeredSize; // The size this was centered with, before scaling
    private Vector2i _firstSize;
    private PromptWindow? _prompt;
    private bool _discarding;

    /// <summary>
    /// How long after a prompt was shown the player can close it with the window's X or Escape.
    /// A double click on the X, or a key held down, would otherwise cancel the next prompt along with this one.
    /// </summary>
    private static readonly TimeSpan CancelDelay = TimeSpan.FromSeconds(0.5);

    private readonly IInputManager _inputManager = IoCManager.Resolve<IInputManager>();
    private readonly IGameTiming _timing = IoCManager.Resolve<IGameTiming>();
    private TimeSpan _shownAt;

    public PromptHostWindow(IClydeWindow owner) {
        Owner = _owner = owner;
        _ownerSize = owner.Size;
        _ownerScale = owner.ContentScale;

        SizeToContent = WindowSizeToContent.WidthAndHeight;
        StartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyles = OSWindowStyles.NoTitleOptions;
        Closing += OnClosing;
        Closed += RemovePrompt;
    }

    /// <summary>
    /// Whether there's no prompt in this window
    /// </summary>
    public bool IsFree => _prompt == null;

    /// <summary>
    /// Whether another prompt shouldn't be shown in this window
    /// </summary>
    public bool IsOutdated =>
        ClydeWindow is not { } window ||
        // On X11, a window keeps the time of the last key pressed in it, also while it's hidden. Window managers such as
        // Cinnamon's compare it with the main window's when it's shown again, and leave the focus there as that's newer.
        !_mainWindowFocus.IsWindows ||
        // A window can't be moved, so one centered on the main window before that was maximized may now be far from it
        _owner.Size != _ownerSize || _owner.ContentScale != _ownerScale ||
        // A size that changed while the window was hidden never reached what's drawn in it
        window.Size != window.RenderTarget.Size;

    /// <summary>
    /// Whether a prompt shown in this window would end inside the main window, or is no larger than the first one was.
    /// This window's top left corner stays where it was for its first prompt, so a much larger one could leave the screen.
    /// </summary>
    public bool Fits(PromptWindow prompt) {
        var size = ScaledSize(MeasurePrompt(prompt));
        var room = (_ownerSize + _centeredSize) / 2;

        return size.X <= Math.Max(_firstSize.X, room.X) && size.Y <= Math.Max(_firstSize.Y, room.Y);
    }

    public void ShowPrompt(PromptWindow prompt) {
        _prompt = prompt;
        prompt.Host = this;
        Title = prompt.Title;
        _mainWindowFocus.OpeningPrompt(this);

        if (ClydeWindow is { } window) {
            var size = MeasurePrompt(prompt);

            AddChild(prompt);
            window.Size = ScaledSize(size);
        } else {
            _centeredSize = MeasurePrompt(prompt);

            AddChild(prompt);
            Create();
            _mainWindowFocus.Prepare();
            _firstSize = ScaledSize(_centeredSize);
        }

        // It was only for deciding the window's size. If the window ends up smaller, its contents have to fit in it.
        prompt.MinSize = Vector2.Zero;

        Show();
        _shownAt = _timing.RealTime;
        _inputManager.FirstChanceOnKeyEvent += CancelOnEscape;
    }

    public void HidePrompt() {
        _mainWindowFocus.HidePrompt(this);
        RemovePrompt();
    }

    /// <summary>
    /// Destroys the window
    /// </summary>
    public void Discard() {
        _discarding = true;
        Close();
    }

    protected override void Shown() {
        base.Shown();

        _prompt?.Shown();
    }

    // As OSWindow does it for a new window: measured on its own, then scaled
    private static Vector2i MeasurePrompt(PromptWindow prompt) {
        prompt.Measure(Vector2Helpers.Infinity);
        return (Vector2i)prompt.DesiredSize;
    }

    private Vector2i ScaledSize(Vector2i size) {
        return new Vector2i((int)(size.X * UIScale), (int)(size.Y * UIScale));
    }

    private void RemovePrompt() {
        if (_prompt is not { } prompt)
            return;

        _prompt = null;
        _inputManager.FirstChanceOnKeyEvent -= CancelOnEscape;
        prompt.Host = null;
        prompt.Visible = false; // Or the window gives the next prompt's keyboard focus to this one, if it had it last
        prompt.Orphan();
        prompt.OnClosed();
    }

    private void OnClosing(CancelEventArgs e) {
        if (_discarding)
            return;

        e.Cancel = true; // The window is only hidden, and the next prompt is shown in it
        CancelPrompt();
    }

    private void CancelOnEscape(KeyEventArgs args, KeyEventType type) {
        if (args.Key != Keyboard.Key.Escape || type == KeyEventType.Up)
            return;
        if (_prompt is not { CanCancel: true } || ClydeWindow is not { IsFocused: true })
            return;

        args.Handle();
        if (type == KeyEventType.Down)
            CancelPrompt();
    }

    /// <summary>
    /// Answers the prompt as its Cancel button does. BYOND doesn't let the player close an alert() without answering it.
    /// </summary>
    private void CancelPrompt() {
        if (_timing.RealTime - _shownAt >= CancelDelay)
            _prompt?.Cancel();
    }
}
