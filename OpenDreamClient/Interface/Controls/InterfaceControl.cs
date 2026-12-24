using System.Diagnostics.CodeAnalysis;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace OpenDreamClient.Interface.Controls;

public abstract class InterfaceControl : InterfaceElement {
    public readonly Control UIElement;
    public bool IsDefault => ControlDescriptor.IsDefault.Value;
    public DMFPropertySize Size => ControlDescriptor.Size;
    public DMFPropertyPos Pos => ControlDescriptor.Pos;
    public DMFPropertyPos? Anchor1 => ControlDescriptor.Anchor1;
    public DMFPropertyPos? Anchor2 => ControlDescriptor.Anchor2;

    /// <summary>
    /// The position that anchor1 and anchor2 anchor themselves to.
    /// Updates when this control's size/pos is winset,
    /// or when this control's size is 0 and a sibling control's size/pos is winset
    /// </summary>
    public Vector2i AnchorPosition = Vector2i.Zero;

    protected ControlDescriptor ControlDescriptor => (ControlDescriptor) ElementDescriptor;

    /// <summary>The window this control is in</summary>
    public readonly ControlWindow? Window;

    [SuppressMessage("ReSharper", "VirtualMemberCallInConstructor")]
    protected InterfaceControl(ControlDescriptor controlDescriptor, ControlWindow? window) : base(controlDescriptor) {
        IoCManager.InjectDependencies(this);

        Window = window;
        UIElement = CreateUIElement();
        UIElement.Name = ElementDescriptor.Id.AsRaw();

        SetProperty("size", ControlDescriptor.Size.AsRaw());
        SetProperty("pos", ControlDescriptor.Pos.AsRaw());

        UpdateElementDescriptor();
    }

    protected abstract Control CreateUIElement();

    public override void ApplyTheme() {
        if (UIElement is LineEdit { Stylesheet: not null })
            UpdateElementDescriptor(); // Its text color's stylesheet is made from the theme's
    }

    protected override void UpdateElementDescriptor() {
        UIElement.Name = ControlDescriptor.Id.Value;

        //transparent is default because it's white with 0 alpha, and DMF color can't have none-255 alpha
        StyleBox? styleBox = (ControlDescriptor.BackgroundColor.Value != Color.Transparent)
            ? new StyleBoxFlat {BackgroundColor = ControlDescriptor.BackgroundColor.Value}
            : null;

        switch (UIElement) {
            case PanelContainer panel:
                panel.PanelOverride = styleBox;
                break;
            case LineEdit lineEdit:
                // A flat box would put the text and the caret on its very edge, where the caret can't be seen
                lineEdit.StyleBoxOverride = (styleBox != null)
                    ? DreamStylesheet.MakeLineEditStyleBox(ControlDescriptor.BackgroundColor.Value)
                    : null;
                break;
            case Button button:
                button.StyleBoxOverride = styleBox;
                break;
        }

        Color? textColor = DreamStylesheet.SkinTextColor(ControlDescriptor.TextColor.Value);

        switch (UIElement) {
            case Button button:
                button.Label.FontColorOverride = textColor;
                break;
            case LineEdit lineEdit:
                // The text and the caret, which stays black otherwise, in a color that shows on the background
                var inputTextColor = textColor ?? (styleBox != null
                    ? DreamStylesheet.ContrastingTextColor(ControlDescriptor.BackgroundColor.Value)
                    : null);

                if (inputTextColor is { } color) {
                    lineEdit.Stylesheet = DreamStylesheet.Extend(DreamStylesheet.MakeThemedInputRule<LineEdit>(color));
                    lineEdit.AddStyleClass(DreamStylesheet.StyleClassThemedInput);
                } else {
                    lineEdit.Stylesheet = null;
                    lineEdit.RemoveStyleClass(DreamStylesheet.StyleClassThemedInput);
                }

                break;
        }

        UpdateStyleClasses();

        UIElement.Visible = ControlDescriptor.IsVisible.Value;
        // TODO: enablement
        //UIControl.IsEnabled = !_controlDescriptor.IsDisabled;
    }

    private string[] _skinStyleClasses = [];

    /// <summary>
    /// Gives the control the style classes in its style-class attribute, which isn't a BYOND attribute
    /// </summary>
    private void UpdateStyleClasses() {
        var classes = ControlDescriptor.StyleClass.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        foreach (var oldClass in _skinStyleClasses) {
            if (Array.IndexOf(classes, oldClass) == -1)
                UIElement.RemoveStyleClass(oldClass);
        }

        foreach (var newClass in classes) {
            if (!UIElement.HasStyleClass(newClass))
                UIElement.AddStyleClass(newClass);
        }

        _skinStyleClasses = classes;
    }

    public override bool TryGetProperty(string property, [NotNullWhen(true)] out IDMFProperty? value) {
        switch (property) {
            case "size":
                Window?.EnsureLaidOut();
                // SetSize because Size won't update if the element isn't visible
                value = new DMFPropertySize(UIElement.SetSize);
                return true;
            case "pos":
                Window?.EnsureLaidOut();
                value = new DMFPropertyPos(UIElement.Position);
                return true;
            case "parent" when Window != null:
                value = new DMFPropertyString(Window.Id.Value);
                return true;
            default:
                return base.TryGetProperty(property, out value);
        }
    }

    public override void SetProperty(string property, string value, bool manualWinset = false) {
        switch (property) {
            case "size":
                // The descriptor keeps the size as given. A 0 there means "reach the edge of the window",
                // which anchoring has to keep doing every time the window resizes. Storing the computed
                // size instead turned the control into a fixed size after the first resize.
                var size = new DMFPropertySize(value);
                ControlDescriptor.Size = size;

                // A size of 0 takes up the remaining space of the window as defined by the DMF
                var elementSize = size;
                if (size.X == 0 && Window != null)
                    elementSize.X = Window.Size.X - ControlDescriptor.Pos.X;
                if (size.Y == 0 && Window != null)
                    elementSize.Y = Window.Size.Y - ControlDescriptor.Pos.Y;

                UIElement.SetSize = elementSize.Vector;

                if (manualWinset)
                    Window?.UpdateAnchorPosition(this);
                break;
            case "pos":
                var pos = new DMFPropertyPos(value);
                ControlDescriptor.Pos = pos;

                LayoutContainer.SetMarginLeft(UIElement, pos.X);
                LayoutContainer.SetMarginTop(UIElement, pos.Y);

                if (manualWinset)
                    Window?.UpdateAnchorPosition(this);
                break;
        }

        base.SetProperty(property, value, manualWinset);
    }

    public virtual void Output(string value, string? data) {
    }
}
