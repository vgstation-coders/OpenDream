using OpenDreamShared.Dream;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace OpenDreamClient.Interface.Prompts;

[Virtual]
internal class InputWindow : PromptWindow {
    internal override bool CanCancel { get; }

    private Control? _focusControl;

    protected InputWindow(string title, string message, bool canCancel,
        Action<DreamValueType, object?>? onClose) : base(title, message, onClose) {
        CreateButton("Ok", true);
        if (canCancel) CreateButton(CancelButton, false);
        CanCancel = canCancel;
    }

    /// <summary>
    /// Adds a button that answers with no value, when Cancel does something else
    /// </summary>
    public void AddNoneButton() {
        CreateButton("None", false);
    }

    protected void SetPromptControl(Control promptControl, bool grabKeyboard = true) {
        InputControl.RemoveAllChildren();
        InputControl.AddChild(promptControl);
        if (grabKeyboard) _focusControl = promptControl;
    }

    internal override Control? Typing => _focusControl;

    protected override void ButtonClicked(string button) {
        if (button == "Ok") OkButtonClicked();
        else if (button == "None") FinishPrompt(DreamValueType.Anything, null);
        else FinishPrompt(DreamValueType.Null, null);

        base.ButtonClicked(button);
    }

    protected virtual void OkButtonClicked() {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Selects the default value, so that typing replaces it
    /// </summary>
    protected static void SelectAll(LineEdit lineEdit) {
        lineEdit.CursorPosition = lineEdit.Text.Length;
        lineEdit.SelectionStart = 0;
    }
}
