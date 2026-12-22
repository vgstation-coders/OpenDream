using OpenDreamClient.Interface.Controls.UI;
using OpenDreamClient.Resources;
using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;

namespace OpenDreamClient.Interface.Controls;

internal sealed partial class ControlButton(ControlDescriptor controlDescriptor, ControlWindow window) : InterfaceControl(controlDescriptor, window) {
    [Dependency] private IResourceCache _resCache = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;
    public const string StyleClassDMFButton = "DMFbutton";

    /// <summary>The text of a checkbox or radio button, which goes on the left next to its box</summary>
    public const string StyleClassDMFCheckBox = "DMFCheckBox";

    private ControlDescriptorButton ButtonDescriptor => (ControlDescriptorButton)ElementDescriptor;

    /// <summary>A push button or pushbox. Null for a checkbox or radio button.</summary>
    private Button? _button;

    /// <summary>A checkbox or radio button, which have a box next to their text. Null for the others.</summary>
    private CheckBox? _checkBox;

    private Label _label = default!;
    /// <summary>The image and whether there was text when the button's children were last laid out</summary>
    private (string Image, bool HasText) _imageLayout = (string.Empty, false);
    /// <summary>The image with the text, which the theme draws in the text's color. Null for an image on its own.</summary>
    private TextureRect? _icon;
    private SkinSetting<bool>? _setting;

    protected override Control CreateUIElement() {
        // Which control the button is depends on its type, which skins don't change once it's made
        var buttonType = ButtonDescriptor.ButtonType.Value.ToLowerInvariant();
        if (buttonType is "checkbox" or "radio") {
            _checkBox = new CheckBox {
                ClipText = true
            };

            if (buttonType == "radio")
                _checkBox.TextureRect.AddStyleClass(NanotrasenStylesheet.StyleClassRadio);

            _checkBox.OnPressed += OnButtonClick;
            _label = _checkBox.Label;
            _label.HorizontalExpand = true; // A clipped label takes no room of its own
            _label.Margin = new Thickness(6, 0, 0, 0);
            _label.AddStyleClass(StyleClassDMFButton);
            _label.AddStyleClass(StyleClassDMFCheckBox);
            return _checkBox;
        }

        _button = new Button {
            ClipText = true
        };

        _button.OnPressed += OnButtonClick;
        _label = _button.Label;
        _label.Margin = new Thickness(0, -2, 0, 0);
        _label.AddStyleClass(StyleClassDMFButton);

        return _button;
    }

    protected override void UpdateElementDescriptor() {
        base.UpdateElementDescriptor();

        UpdateSetting();

        var isChecked = ButtonDescriptor.IsChecked.Value;
        var textColor = DreamStylesheet.SkinTextColor(ButtonDescriptor.TextColor.Value);

        _label.Text = ButtonDescriptor.Text.Value;
        _label.FontColorOverride = textColor;

        if (_checkBox != null) {
            _checkBox.Pressed = isChecked;
            _checkBox.StyleBoxOverride = null;
            return;
        }

        var button = _button!;
        var isPushBox = ButtonDescriptor.ButtonType.Value.Equals("pushbox", StringComparison.OrdinalIgnoreCase);
        button.ToggleMode = isPushBox;
        button.Pressed = isPushBox && isChecked;

        if (DreamStylesheet.IsNanotrasen) {
            // The theme draws the button and its checked look, in the skin's color if it gave one
            button.StyleBoxOverride = (ButtonDescriptor.BackgroundColor.Value != Color.Transparent)
                ? new StyleBoxChamfer { BackgroundColor = ButtonDescriptor.BackgroundColor.Value, ChamferSize = 7f }
                : null;
        } else {
            var buttonTexturePath = isChecked
                ? "/Textures/Interface/ButtonPressed.png"
                : "/Textures/Interface/Button.png";

            button.StyleBoxOverride = new StyleBoxColoredTexture {
                Texture = _resCache.GetResource<TextureResource>(buttonTexturePath),
                BackgroundColor = ButtonDescriptor.BackgroundColor.Value,
                PatchMarginTop = 2,
                PatchMarginBottom = 2,
                PatchMarginLeft = 2,
                PatchMarginRight = 2
            };
        }

        UpdateImage(button);
        UpdateTextStyle(button);
    }

    /// <summary>
    /// The theme's text and icon colors on a filled or checked button. The label can be under an icon, where the
    /// stylesheet can't tell which button it's on.
    /// </summary>
    private void UpdateTextStyle(Button button) {
        var filled = button.HasStyleClass(NanotrasenStylesheet.StyleClassPrimary)
                     || button.HasStyleClass(NanotrasenStylesheet.StyleClassDanger);

        SetStyleClass(_label, NanotrasenStylesheet.StyleClassFilledLabel, filled && !button.Pressed);
        SetStyleClass(_label, NanotrasenStylesheet.StyleClassCheckedLabel, button.Pressed);
        if (_icon == null)
            return;

        SetStyleClass(_icon, NanotrasenStylesheet.StyleClassFilledLabel, filled && !button.Pressed);
        SetStyleClass(_icon, NanotrasenStylesheet.StyleClassCheckedLabel, button.Pressed);
    }

    private static void SetStyleClass(Control control, string styleClass, bool has) {
        if (has && !control.HasStyleClass(styleClass))
            control.AddStyleClass(styleClass);
        else if (!has)
            control.RemoveStyleClass(styleClass);
    }

    private void UpdateImage(Button button) {
        var imagePath = ButtonDescriptor.Image.Value;
        var layout = (imagePath, !string.IsNullOrEmpty(ButtonDescriptor.Text.Value));
        if (layout == _imageLayout)
            return;

        _imageLayout = layout;
        _icon = null;
        button.RemoveAllChildren();

        // The label may be in the box of an earlier icon and text, laid out for it
        _label.Orphan();
        _label.Margin = new Thickness(0, -2, 0, 0);
        _label.ClipText = true;
        _label.HorizontalExpand = false;

        if (string.IsNullOrEmpty(imagePath)) {
            button.AddChild(_label);
            return;
        }

        TextureRect image = new() {
            Stretch = TextureRect.StretchMode.KeepCentered,
            RectClipContent = true,
            VerticalExpand = true
        };

        var dreamResourceManager = IoCManager.Resolve<IDreamResourceManager>();
        dreamResourceManager.LookupResourceAsync(ButtonDescriptor.Image.AsRaw().Replace("\\","/"),
            (resourceId) => dreamResourceManager.LoadResourceAsync<DMIResource>(resourceId, dmi => {
                image.Texture = dmi.Texture;
            }),
            () => _label.Text = "Bad Image Ref" //todo broken image texture
        );

        if (DreamStylesheet.IsNanotrasen && !string.IsNullOrEmpty(ButtonDescriptor.Text.Value)) {
            _icon = image;
            image.AddStyleClass(NanotrasenStylesheet.StyleClassButtonIcon);

            // The icon over its name, as Space Station 14's menu buttons have them, or beside it on a wide, low button
            var size = ButtonDescriptor.Size;
            var sideBySide = size.X >= size.Y * 3;

            _label.Margin = new Thickness(0);
            _label.ClipText = !sideBySide; // Beside the icon, the label is as wide as its text
            image.VerticalExpand = !sideBySide;
            _label.HorizontalExpand = !sideBySide;
            button.AddChild(new BoxContainer {
                Orientation = sideBySide ? BoxContainer.LayoutOrientation.Horizontal : BoxContainer.LayoutOrientation.Vertical,
                SeparationOverride = sideBySide ? 8 : 2,
                HorizontalAlignment = sideBySide ? Control.HAlignment.Center : Control.HAlignment.Stretch,
                VerticalAlignment = Control.VAlignment.Center,
                Children = { image, _label }
            });
        } else {
            button.AddChild(image);
        }
    }

    /// <summary>
    /// Follows the client setting in the setting attribute, which isn't a BYOND attribute
    /// </summary>
    private void UpdateSetting() {
        var settingName = ButtonDescriptor.Setting.Value;
        if (_setting?.Name == settingName)
            return;

        _setting?.Dispose();
        _setting = null;
        if (string.IsNullOrEmpty(settingName))
            return;

        _setting = SkinSetting.ForCheckBox(_configurationManager, settingName, value => {
            if (ButtonDescriptor.IsChecked.Value == value)
                return;

            ButtonDescriptor.IsChecked = new DMFPropertyBool(value);
            if (_setting != null) // Not while it's being made here, where the rest of this method shows the value
                UpdateElementDescriptor();
        });

        if (_setting == null)
            Logger.GetSawmill("opendream.interface").Warning($"Button \"{Id.Value}\" has an unknown setting \"{settingName}\"");
    }

    private void OnButtonClick(BaseButton.ButtonEventArgs args) {
        var buttonType = ButtonDescriptor.ButtonType.Value.ToLowerInvariant();
        var inGroup = !string.IsNullOrEmpty(ButtonDescriptor.Group.Value);
        bool? newChecked = buttonType switch {
            "pushbox" when inGroup => true, // Grouped pushboxes are radio buttons that look like buttons
            "pushbox" or "checkbox" => !ButtonDescriptor.IsChecked.Value,
            "radio" => true,
            _ => null
        };

        if (newChecked is { } isChecked) {
            ButtonDescriptor.IsChecked = new DMFPropertyBool(isChecked);
            if (isChecked)
                UncheckGroup();

            UpdateElementDescriptor();
            _setting?.Set(isChecked);
        }

        if (!string.IsNullOrEmpty(ButtonDescriptor.Command.Value)) {
            InterfaceManager.RunCommand(ButtonDescriptor.Command.AsRaw());
        }
    }

    /// <summary>
    /// Unchecks the other radio buttons and pushboxes in this one's group, in the same window
    /// </summary>
    private void UncheckGroup() {
        var group = ButtonDescriptor.Group.Value;
        if (string.IsNullOrEmpty(group) || Window == null)
            return;

        foreach (var control in Window.ChildControls) {
            if (control == this || control is not ControlButton other)
                continue;
            if (other.ButtonDescriptor.Group.Value != group || !other.ButtonDescriptor.IsChecked.Value)
                continue;

            other.ButtonDescriptor.IsChecked = new DMFPropertyBool(false);
            other.UpdateElementDescriptor();
        }
    }

    public override void Shutdown() {
        base.Shutdown();
        _setting?.Dispose();
        _setting = null;
    }
}
