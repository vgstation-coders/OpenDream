using OpenDreamShared.Dream;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace OpenDreamClient.Interface.Prompts;

/// <summary>
/// What's in a prompt's window. The window itself is a <see cref="PromptHostWindow"/>.
/// </summary>
public abstract class PromptWindow : Control {
    /// <summary>
    /// How wide the message can be before it goes on to the next line.
    /// That's about 57 characters, as in BYOND's text prompt: its message is 280 pixels wide, in a smaller font.
    /// </summary>
    private const float MaxMessageWidth = 450;

    /// <summary>
    /// How high the message can be before it scrolls, so that the buttons below it stay on the screen
    /// </summary>
    private const float MaxMessageHeight = 300;

    public event Action? Closed;

    public readonly string Title;

    /// <summary>
    /// The window this is shown in, while it's open
    /// </summary>
    internal PromptHostWindow? Host;

    protected const string CancelButton = "Cancel";

    protected readonly Control InputControl;
    protected string DefaultButton;

    private readonly BoxContainer _buttonPanel;
    private bool _promptFinished;

    private readonly Action<DreamValueType, object?>? _closeAction;

    protected PromptWindow(string? title, string? message, Action<DreamValueType, object?>? onClose) {
        _closeAction = onClose;

        Title = !string.IsNullOrEmpty(title) ? title : "OpenDream";

        var messageLabel = new PromptLabel(message, MaxMessageWidth);
        messageLabel.Margin = new Thickness(5);

        var messageScroll = new MessageScrollContainer();
        messageScroll.AddChild(messageLabel);

        _buttonPanel = new BoxContainer();
        _buttonPanel.Margin = new Thickness(5);
        _buttonPanel.Orientation = BoxContainer.LayoutOrientation.Horizontal;
        _buttonPanel.HorizontalAlignment = HAlignment.Right;
        _buttonPanel.VerticalAlignment = VAlignment.Bottom;

        InputControl = new Control {
            VerticalExpand = true,
            RectClipContent = true // In a window that's too small, a list would be drawn over the rest
        };

        var dockPanel = new ButtonsFirstContainer();
        dockPanel.Orientation = BoxContainer.LayoutOrientation.Vertical;
        dockPanel.Margin = new Thickness(5);
        dockPanel.Children.Add(messageScroll);
        dockPanel.Children.Add(InputControl);
        dockPanel.Children.Add(_buttonPanel);

        MinWidth = 300;
        MinHeight = 150;

        AddChild(dockPanel);
    }

    protected void CreateButton(string text, bool isDefault) {
        Button button = new Button() {
            Margin = new Thickness(15, 0, 0, 0),
            Children = { new PromptLabel(text, MaxMessageWidth) { Margin = new Thickness(5, 2, 5, 2) } }
        };

        if (isDefault)
            DefaultButton = text;

        button.OnPressed += _ => ButtonClicked(text);
        _buttonPanel.Children.Add(button);
    }

    protected virtual void ButtonClicked(string button) {
        Close();
    }

    protected void FinishPrompt(DreamValueType responseType, object? value) {
        if (_promptFinished) return;
        _promptFinished = true;

        _closeAction?.Invoke(responseType, value);
    }

    /// <summary>
    /// Closes the prompt without an answer, when there's no longer a server to take one
    /// </summary>
    public void Dismiss() {
        _promptFinished = true;
        Close();
    }

    /// <summary>
    /// Whether this has a Cancel button. Closing the window and Escape do the same as that button, or nothing without one.
    /// </summary>
    internal virtual bool CanCancel => false;

    internal void Cancel() {
        if (CanCancel)
            ButtonClicked(CancelButton);
    }

    /// <summary>
    /// What gets the keyboard once the prompt's window has the focus, if anything
    /// </summary>
    internal virtual Control? Typing => null;

    internal void OnClosed() {
        Closed?.Invoke();
    }

    /// <summary>
    /// A vertical <see cref="BoxContainer"/> whose last child, the buttons, gets its room first, and then the one above it.
    /// The window can be smaller than it was asked to be, as the window manager has the last word. The buttons would
    /// be outside of it then, or get no room at all.
    /// </summary>
    private sealed class ButtonsFirstContainer : BoxContainer {
        protected override Vector2 MeasureOverride(Vector2 availableSize) {
            var size = Vector2.Zero;

            for (var i = ChildCount - 1; i >= 0; i--) {
                var child = GetChild(i);
                child.Measure(availableSize with { Y = Math.Max(0, availableSize.Y - size.Y) });
                size = new Vector2(Math.Max(size.X, child.DesiredSize.X), size.Y + child.DesiredSize.Y);
            }

            return size;
        }
    }

    private void Close() {
        //Don't allow closing if there hasn't been a response to the prompt
        if (_promptFinished)
            Host?.HidePrompt();
    }

    private sealed class MessageScrollContainer : ScrollContainer {
        public MessageScrollContainer() {
            HScrollEnabled = false;
            ReturnMeasure = true;
            MaxHeight = MaxMessageHeight;
        }

        protected override Vector2 MeasureOverride(Vector2 availableSize) {
            // The message wraps by itself. With a limited width, room for the scroll bar is taken from it, also without one.
            return base.MeasureOverride(availableSize with { X = float.PositiveInfinity });
        }
    }
}
