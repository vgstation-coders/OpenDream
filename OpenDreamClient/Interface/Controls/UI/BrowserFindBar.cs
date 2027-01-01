using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace OpenDreamClient.Interface.Controls.UI;

/// <summary>
/// The bar that Ctrl+F opens over a browser's page, to search its text
/// </summary>
internal sealed partial class BrowserFindBar : PanelContainer {
    [Dependency] private IInputManager _inputManager = default!;

    /// <summary>
    /// The player looks for this text: for the next match with a 1, the one before with a -1, or from the current one on
    /// with a 0
    /// </summary>
    public event Action<string, int>? Searching;

    public event Action? Closed;

    public readonly LineEdit Input = new() {
        SetWidth = 150,
        PlaceHolder = "Find",
        SelectAllOnFocus = true
    };

    public readonly Label Count = new() { MinWidth = 70, Align = Label.AlignMode.Center };
    public readonly Button Previous;
    public readonly Button Next;

    public BrowserFindBar() {
        IoCManager.InjectDependencies(this);

        Previous = CreateButton("▲");
        Next = CreateButton("▼");
        var close = CreateButton("×");
        close.ToolTip = "Close (Escape)";
        close.OnPressed += _ => Close();
        Previous.OnPressed += _ => Step(-1);
        Next.OnPressed += _ => Step(1);

        Input.OnTextChanged += _ => Search();
        Input.OnFocusEnter += _ => _inputManager.FirstChanceOnKeyEvent += OnKey;
        Input.OnFocusExit += _ => _inputManager.FirstChanceOnKeyEvent -= OnKey;

        Visible = false;
        HorizontalAlignment = HAlignment.Right;
        VerticalAlignment = VAlignment.Top;
        MouseFilter = MouseFilterMode.Stop;
        StyleClasses.Add("ContextMenuBackground");
        AddChild(new BoxContainer {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 2,
            Margin = new Thickness(4),
            Children = { Input, Count, Previous, Next, close }
        });

        ShowCount(0, 0);
    }

    public void Open() {
        if (!Visible) {
            Visible = true;
            Search();
        }

        Input.ReleaseKeyboardFocus(); // So that the text is selected again if it has the focus already
        Input.GrabKeyboardFocus();
    }

    /// <summary>
    /// Looks for the text again, as in a new page
    /// </summary>
    public void Search() {
        if (!Visible)
            return;

        if (Input.Text.Length == 0)
            ShowCount(0, 0);
        Searching?.Invoke(Input.Text, 0);
    }

    /// <param name="index">Which match is the current one, from 1 on</param>
    public void ShowCount(int index, int count) {
        var hasText = Input.Text.Length > 0;
        if (!hasText)
            count = 0; // Said before the player removed the text

        Count.Text = hasText ? $"{index}/{count}" : string.Empty;
        Count.FontColorOverride = hasText && count == 0 ? Color.Red : null;
        Previous.Disabled = Next.Disabled = count == 0;
        Previous.ToolTip = !hasText ? "Nothing to find" : count == 0 ? "No matches" : "Previous match (Shift+Enter)";
        Next.ToolTip = !hasText ? "Nothing to find" : count == 0 ? "No matches" : "Next match (Enter)";
    }

    private Button CreateButton(string text) {
        var button = new Button { Text = text, TextAlign = Label.AlignMode.Center, MinWidth = 24 };

        // OpenDream's stylesheet has no tooltip style, and the engine would put it on top of the bar
        button.TooltipSupplier = _ => new PanelContainer {
            StyleClasses = { "ContextMenuBackground" },
            Children = { new Label { Text = button.ToolTip, Margin = new Thickness(4, 0) } }
        };
        button.OnShowTooltip += (_, _) => {
            if (button.SuppliedTooltip is { } tooltip)
                LayoutContainer.SetPosition(tooltip, GlobalPosition + new Vector2(Math.Max(Width - tooltip.DesiredSize.X, -GlobalPosition.X), Height));
        };
        return button;
    }

    private void Close() {
        Visible = false;
        Closed?.Invoke();
    }

    private void Step(int by) {
        Input.GrabKeyboardFocus(); // The button took it
        if (Input.Text.Length > 0)
            Searching?.Invoke(Input.Text, by);
    }

    // Before the text box gets the key, which has no use for most of these
    private void OnKey(KeyEventArgs args, KeyEventType type) {
        if (type == KeyEventType.Up || args.Alt)
            return;

        switch (args.Key) {
            case Keyboard.Key.Return or Keyboard.Key.NumpadEnter or Keyboard.Key.F3 when !args.Control:
                Step(args.Shift ? -1 : 1);
                break;
            case Keyboard.Key.Escape:
                Close();
                break;
            case Keyboard.Key.F when args.Control:
                Open();
                break;
            default:
                return;
        }

        args.Handle();
    }
}
