using System.Diagnostics.CodeAnalysis;
using System.Linq;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Utility;

namespace OpenDreamClient.Interface.Controls;

internal sealed class ControlInput(ControlDescriptor controlDescriptor, ControlWindow window) : InterfaceControl(controlDescriptor, window) {
    private InputLineEdit _textBox = default!;

    /// <summary>
    /// Takes the place of <see cref="_textBox"/> if this is a multi-line input. It never runs a command, as Enter starts a new line.
    /// </summary>
    private TextEdit? _multiLineBox;

    /// <summary>The text box that commands are typed in, if this isn't a multi-line input</summary>
    public InputLineEdit? CommandTextBox => _multiLineBox == null ? _textBox : null;

    private ControlDescriptorInput InputDescriptor => (ControlDescriptorInput)ControlDescriptor;

    protected override Control CreateUIElement() {
        if (InputDescriptor.MultiLine.Value) { // Can't be changed afterwards
            _multiLineBox = new TextEdit { TextRope = new Rope.Leaf(InputDescriptor.Text.Value) };

            return new PanelContainer { Children = { _multiLineBox } };
        }

        _textBox = new InputLineEdit(InterfaceManager);
        _textBox.OnTextEntered += TextBox_OnSubmit;
        _textBox.CompleteCommand = CompleteCommand;

        return _textBox;
    }

    private void TextBox_OnSubmit(LineEdit.LineEditEventArgs lineEditEventArgs) {
        if (InputDescriptor.NoCommand.Value)
            return;

        var text = lineEditEventArgs.Text;
        ResetText();

        var command = InputDescriptor.Command.Value;
        var understood = command.StartsWith('!')
            ? InterfaceManager.RunCommand(text, typed: true)
            : InterfaceManager.RunCommand(command + text, typed: command.Length == 0);

        // Left for the player to correct, as in BYOND
        if (!understood)
            _textBox.Text = text;
    }

    private string? CompleteCommand(string text) {
        var command = InputDescriptor.Command.Value;
        if (InputDescriptor.NoCommand.Value || (command.Length > 0 && !command.StartsWith('!')))
            return null; // What is typed isn't a command, or only its arguments

        return InterfaceManager.CompleteCommand(text);
    }

    protected override void UpdateElementDescriptor() {
        base.UpdateElementDescriptor();

        if (_multiLineBox != null) {
            UpdateMultiLineStyle();
            return;
        }

        ResetText();
    }

    public override bool TryGetProperty(string property, [NotNullWhen(true)] out IDMFProperty? value) {
        switch (property) {
            case "text":
                value = new DMFPropertyString(_multiLineBox != null ? GetMultiLineText(_multiLineBox) : _textBox.Text);
                return true;
            default:
                return base.TryGetProperty(property, out value);
        }
    }

    public override void SetProperty(string property, string value, bool manualWinset = false) {
        switch (property) {
            case "focus":
                var focusValue = new DMFPropertyBool(value);
                if (focusValue.Value) {
                    if (_multiLineBox != null)
                        _multiLineBox.GrabKeyboardFocus();
                    else
                        _textBox.StartTyping();
                }

                break;
            case "text" when _multiLineBox != null:
                _multiLineBox.TextRope = new Rope.Leaf(value);
                _multiLineBox.CursorPosition = new TextEdit.CursorPos(value.Length, TextEdit.LineBreakBias.Top);
                break;
            case "text":
                _textBox.CompletedText = null;
                _textBox.Text = value;
                break;
            default:
                base.SetProperty(property, value, manualWinset);
                break;
        }
    }

    /// <summary>
    /// The text of a multi-line text box, with "\n" for a line break as in BYOND. Text pasted from Windows has "\r\n".
    /// </summary>
    public static string GetMultiLineText(TextEdit textEdit) {
        return Rope.Collapse(textEdit.TextRope).Replace("\r", "");
    }

    public override void ApplyTheme() {
        base.ApplyTheme();
        if (_multiLineBox != null)
            UpdateMultiLineStyle();
    }

    private void UpdateMultiLineStyle() {
        var backgroundColor = ControlDescriptor.BackgroundColor.Value;
        if (backgroundColor == Color.Transparent)
            backgroundColor = Color.White;

        var textColor = ControlDescriptor.TextColor.Value;
        if (textColor == Color.Transparent)
            textColor = DreamStylesheet.ContrastingTextColor(backgroundColor);

        ((PanelContainer)UIElement).PanelOverride = DreamStylesheet.MakeLineEditStyleBox(backgroundColor);
        _multiLineBox!.Stylesheet = DreamStylesheet.Extend(DreamStylesheet.MakeThemedInputRule<TextEdit>(textColor));
        _multiLineBox.AddStyleClass(DreamStylesheet.StyleClassThemedInput);
    }

    private void ResetText() {
        _textBox.CompletedText = null;
        var command = InputDescriptor.Command.Value;

        if (command.StartsWith('!')) {
            _textBox.Text = command[1..];
        } else {
            _textBox.Clear();
        }
    }
}

/// <summary>
/// An INPUT control's text box. Macros keep working while it has the focus, unless they're on a key that types in it,
/// so a skin's Tab macro can switch from the command bar back to the map.
/// </summary>
internal sealed partial class InputLineEdit : LineEdit {
    [Dependency] private IInputManager _inputManager = default!;

    /// <summary>
    /// Whether this only has the focus to get what the player types next, as nothing else had it.
    /// Until then the macros work as if the map had the focus.
    /// </summary>
    public bool IsWaiting { get; private set; }

    /// <summary>
    /// Gives what the text becomes when a space is typed at its end, or null if it only gets the space
    /// </summary>
    public Func<string, string?>? CompleteCommand;

    /// <summary>
    /// The text after a quote was added to it, until the player types on or it's set to something else
    /// </summary>
    public string? CompletedText;

    private readonly IDreamInterfaceManager _interfaceManager;
    private bool _ignoresHeldKey;
    private string? _ignoredText;

    public InputLineEdit(IDreamInterfaceManager interfaceManager) {
        IoCManager.InjectDependencies(this);
        _interfaceManager = interfaceManager;
    }

    public void WaitForTyping() {
        GrabKeyboardFocus();
        IsWaiting = true;
    }

    public void StartTyping() {
        GrabKeyboardFocus();
        IsWaiting = false;
    }

    /// <summary>
    /// Call when the key that was just pressed did something else than typing, so that it doesn't type as well
    /// </summary>
    public void IgnoreHeldKey() {
        _ignoresHeldKey = true;
        _ignoredText = null;
    }

    protected override void TextEntered(GUITextEnteredEventArgs args) {
        if (_ignoresHeldKey) {
            _ignoredText ??= args.Text;
            if (args.Text == _ignoredText) // A held key repeats it
                return;
        }

        IsWaiting = false;

        var isAtEnd = CursorPosition == Text.Length && SelectionLength == 0;
        var isQuoteTwice = args.Text == "\"" && isAtEnd && Text == CompletedText;
        CompletedText = null;
        if (isQuoteTwice) // The player typed the quote that was just added. In BYOND it ends up in the message.
            return;

        if (args.Text == " " && isAtEnd && CompleteCommand?.Invoke(Text) is { } completed) {
            SetText(completed, invokeEvent: true);
            if (completed.EndsWith('"'))
                CompletedText = completed;
            return;
        }

        base.TextEntered(args);
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args) {
        _ignoresHeldKey = false;
        base.KeyBindUp(args);
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args) {
        if (args.Function == EngineKeyFunctions.UIClick)
            IsWaiting = false;

        // Escape is left for what else it does, such as closing a menu
        if (IsWaiting && args.Function == EngineKeyFunctions.TextReleaseFocus)
            return;

        if (HasKeyboardFocus() && _interfaceManager.MacroSets.Values.FirstOrDefault(set => set.IsActive) is { } macroSet) {
            var macro = macroSet.Macros.Values.FirstOrDefault(macro => macro.Binding?.Function == args.Function);
            if (macro != null) {
                // Not marked as handled, as the key can have a +UP macro too
                if (macro.WorksIn(this)) {
                    if (macro is { IsRelease: false, WorksWhileTyping: false, Binding.BaseKey: Keyboard.Key.Space })
                        IgnoreHeldKey(); // The macro runs instead of typing a space

                    _inputManager.ViewportKeyEvent(this, args);
                }

                return;
            }

            // The macro goes before what the text box does with the key, such as moving the caret with the arrows
            if (_inputManager.GetKeyBindings(args.Function).Any(binding => _inputManager.IsKeyDown(binding.BaseKey) && macroSet.HasMacroIn(this, binding)))
                return;
        }

        base.KeyBindDown(args);

        // The keys that aren't in the skin, such as those of the 3D view
        if (IsWaiting && args is { Handled: false, CanFocus: false })
            _inputManager.ViewportKeyEvent(null, args);
    }
}
