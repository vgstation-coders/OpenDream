using System.Linq;
using OpenDreamClient.Interface.Controls;
using OpenDreamClient.Interface.Controls.UI;
using OpenDreamShared.Interface.Descriptors;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using static Robust.Client.UserInterface.StylesheetHelpers;

namespace OpenDreamClient.Interface;

public static class DreamStylesheet {
    /// <summary>The theme attribute's value for <see cref="NanotrasenStylesheet"/></summary>
    public const string ThemeNanotrasen = "nanotrasen";

    private static readonly Color LightBackgroundColor = Color.FromHex("#F0F0F0");

    /// <summary>Whether the skin picked the Nanotrasen theme instead of the default look</summary>
    public static bool IsNanotrasen { get; private set; }

    /// <summary>The theme's colors and fonts a default window sets with its theme-* attributes</summary>
    public static ThemeSettings ThemeSettingsOf(WindowDescriptor window) {
        return new ThemeSettings {
            Button = window.ThemeButtonColor.Value,
            Checked = window.ThemeCheckedColor.Value,
            Background = window.ThemeBackgroundColor.Value,
            Panel = window.ThemePanelColor.Value,
            Border = window.ThemeBorderColor.Value,
            Text = window.ThemeTextColor.Value,
            Link = window.ThemeLinkColor.Value,
            Title = window.ThemeTitleColor.Value,
            Heading = window.ThemeHeadingColor.Value,
            Font = window.ThemeFont.Value,
            TitleFont = window.ThemeTitleFont.Value,
            SquareCorners = window.ThemeCorners.Value.Trim().Equals("square", StringComparison.OrdinalIgnoreCase)
        };
    }

    /// <summary>The background of panes and controls the skin gives no color</summary>
    public static Color DefaultBackgroundColor => IsNanotrasen ? NanotrasenStylesheet.PaneColor : LightBackgroundColor;

    /// <summary>The color of text the skin gives no color</summary>
    public static Color DefaultTextColor => IsNanotrasen ? NanotrasenStylesheet.TextColor : Color.Black;

    /// <summary>
    /// Style class for an info control's tabs once the skin has given them a tab-background-color
    /// </summary>
    public const string StyleClassThemedTabs = "DMFThemedTabs";

    /// <summary>
    /// Style class for an input control once the skin has given it a background-color or text-color
    /// </summary>
    public const string StyleClassThemedInput = "DMFThemedInput";

    /// <summary>
    /// Style class for the text of a window's status bar
    /// </summary>
    public const string StyleClassStatusBar = "DMFStatusBar";

    private static StyleRule[] _baseRules = [];
    private static StyleRule[]? _defaultRules, _nanotrasenRules;

    /// <summary>
    /// Switches the whole client to a skin's theme: "nanotrasen", or the default look for anything else.
    /// Comes before the skin's controls are made, since some of them build stylesheets of their own on this one.
    /// </summary>
    public static void SetTheme(IUserInterfaceManager uiManager, string? theme) {
        var nanotrasen = string.Equals(theme?.Trim(), ThemeNanotrasen, StringComparison.OrdinalIgnoreCase);
        if (nanotrasen == IsNanotrasen && _baseRules.Length > 0)
            return;

        if (!nanotrasen && NanotrasenStylesheet.SetTheme(NanotrasenStylesheet.DefaultSettings))
            _nanotrasenRules = null; // The next skin with the theme starts from Space Station 14's colors and fonts

        IsNanotrasen = nanotrasen;
        _baseRules = nanotrasen
            ? _nanotrasenRules ??= NanotrasenStylesheet.MakeRules()
            : _defaultRules ??= MakeDefaultRules();
        uiManager.Stylesheet = new Stylesheet(_baseRules);
    }

    /// <summary>
    /// Changes the colors and fonts of the "nanotrasen" theme, each to Space Station 14's for
    /// <see cref="Color.Transparent"/> or ""
    /// </summary>
    /// <returns>Whether the stylesheet changed, which controls with stylesheets of their own have to follow</returns>
    public static bool SetThemeSettings(IUserInterfaceManager uiManager, ThemeSettings settings) {
        if (!NanotrasenStylesheet.SetTheme(settings))
            return false;

        _nanotrasenRules = null;
        if (!IsNanotrasen)
            return false;

        _baseRules = _nanotrasenRules = NanotrasenStylesheet.MakeRules();
        uiManager.Stylesheet = new Stylesheet(_baseRules);
        return true;
    }

    /// <summary>
    /// A text color from the skin, or null for the theme's own. The skin's text-color defaults to black,
    /// which the dark theme takes for "no color": black text can't be read on it.
    /// </summary>
    public static Color? SkinTextColor(Color skinColor) {
        if (skinColor == Color.Transparent || (IsNanotrasen && skinColor == Color.Black))
            return null;

        return skinColor;
    }

    /// <summary>
    /// The default stylesheet with some rules added, for a control whose skin colors need styles RT has no overrides for
    /// </summary>
    public static Stylesheet Extend(params StyleRule[] rules) {
        return new Stylesheet(_baseRules.Concat(rules).ToArray());
    }

    /// <summary>
    /// Black or white, whichever reads better on the given background
    /// </summary>
    public static Color ContrastingTextColor(Color background) {
        return Luminance(background) > 0.5f ? Color.Black : Color.White;
    }

    /// <summary>
    /// Moves a color towards white if it's dark, or towards black if it's light.
    /// Used to derive borders and hover colors from a single skin color.
    /// </summary>
    public static Color Shade(Color color, float amount) {
        var target = Luminance(color) > 0.5f ? Color.Black : Color.White;

        return Color.InterpolateBetween(color, target, amount).WithAlpha(color.A);
    }

    private static float Luminance(Color color) {
        return 0.2126f * color.R + 0.7152f * color.G + 0.0722f * color.B;
    }

    /// <summary>
    /// Flat tab styles in the given colors, replacing the default textured tabs
    /// </summary>
    public static StyleRule MakeThemedTabRule(Color background, Color? textColor) {
        var border = Shade(background, 0.25f);
        var text = textColor ?? ContrastingTextColor(background);

        var active = new StyleBoxFlat {
            BackgroundColor = background,
            BorderColor = border,
            BorderThickness = new Thickness(1, 1, 1, 0),
            ContentMarginLeftOverride = 5,
            ContentMarginRightOverride = 5,
            ContentMarginBottomOverride = 5 // The selected button is positioned higher than the rest
        };

        var inactive = new StyleBoxFlat {
            BackgroundColor = Shade(background, 0.1f),
            BorderColor = border,
            BorderThickness = new Thickness(1, 1, 1, 0),
            ContentMarginLeftOverride = 5,
            ContentMarginRightOverride = 5,
            PaddingTop = 3 // Account for the active button's ContentMarginBottomOverride
        };

        return Element<TabContainer>().Class(StyleClassThemedTabs)
            .Prop(TabContainer.StylePropertyTabStyleBox, active)
            .Prop(TabContainer.StylePropertyTabStyleBoxInactive, inactive)
            .Prop(TabContainer.stylePropertyTabFontColor, text)
            .Prop(TabContainer.StylePropertyTabFontColorInactive, text);
    }

    /// <summary>
    /// Menu bar text and hover colors for a window whose skin gave it a background color
    /// </summary>
    public static StyleRule[] MakeThemedMenuBarRules(Color background, Color textColor) {
        return [
            new StyleRule(new SelectorChild(
                    new SelectorElement(typeof(MenuBar.MenuTopButton), null, null, null),
                    new SelectorElement(typeof(Label), null, null, null)),
                [
                    new StyleProperty(Label.StylePropertyFontColor, textColor)
                ]),

            Element<MenuBar.MenuTopButton>()
                .Pseudo(MenuBar.MenuTopButton.StylePseudoClassHover)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat {
                    BackgroundColor = Shade(background, 0.2f),
                    ContentMarginLeftOverride = 3,
                    ContentMarginRightOverride = 3,
                    ContentMarginTopOverride = 2,
                    ContentMarginBottomOverride = 2,
                })
        ];
    }

    /// <summary>
    /// A text input's box: a sunken border with the text and caret inset from it
    /// </summary>
    public static StyleBoxFlat MakeLineEditStyleBox(Color background) {
        return new StyleBoxFlat {
            BackgroundColor = background,
            BorderThickness = new Thickness(2, 2, 1, 1),
            BorderColor = Color.FromHex("#abadb3"),
            ContentMarginLeftOverride = 2 + 2,
            ContentMarginTopOverride = 2 + 2,
            ContentMarginRightOverride = 2 + 1,
            ContentMarginBottomOverride = 2 + 1,
        };
    }

    /// <summary>
    /// A text input's text and caret in the given color, for the inputs with <see cref="StyleClassThemedInput"/>
    /// </summary>
    public static StyleRule MakeThemedInputRule<T>(Color textColor) where T : Control {
        return Element<T>().Class(StyleClassThemedInput)
            .Prop("font-color", textColor)
            .Prop(LineEdit.StylePropertyCursorColor, textColor); // Has the same name in a TextEdit
    }

    public static Stylesheet Make() {
        IsNanotrasen = false;
        _baseRules = _defaultRules ??= MakeDefaultRules();
        return new Stylesheet(_baseRules);
    }

    private static StyleRule[] MakeDefaultRules() {
        var res = IoCManager.Resolve<IResourceCache>();
        var textureCloseButton = res.GetResource<TextureResource>("/Textures/Interface/cross.svg.png").Texture;
        var notoSansFont = res.GetResource<FontResource>("/Fonts/NotoSans-Regular.ttf");
        var notoSansBoldFont = res.GetResource<FontResource>("/Fonts/NotoSans-Bold.ttf");
        var notoSansFont8 = new VectorFont(notoSansFont, 8);
        var notoSansFont10 = new VectorFont(notoSansFont, 10);
        var notoSansFont12 = new VectorFont(notoSansFont, 12);
        var notoSansBoldFont14 = new VectorFont(notoSansBoldFont, 14);

        var scrollBarNormal = new StyleBoxFlat {
            BackgroundColor = Color.Gray.WithAlpha(0.35f), ContentMarginLeftOverride = 10,
            ContentMarginTopOverride = 10
        };

        var scrollBarHovered = new StyleBoxFlat {
            BackgroundColor = new Color(140, 140, 140).WithAlpha(0.35f), ContentMarginLeftOverride = 10,
            ContentMarginTopOverride = 10
        };

        var scrollBarGrabbed = new StyleBoxFlat {
            BackgroundColor = new Color(160, 160, 160).WithAlpha(0.35f), ContentMarginLeftOverride = 10,
            ContentMarginTopOverride = 10
        };

        var tabButtonActive = new StyleBoxColoredTexture {
            Texture = res.GetResource<TextureResource>("/Textures/Interface/TabButton.png"),
            PatchMarginTop = 2,
            PatchMarginBottom = 2,
            PatchMarginLeft = 2,
            PatchMarginRight = 2,
            ContentMarginLeftOverride = 5,
            ContentMarginRightOverride = 5,
            ContentMarginBottomOverride = 5 // The selected button is positioned higher than the rest
        };

        var tabButtonInactive = new StyleBoxColoredTexture {
            Texture = res.GetResource<TextureResource>("/Textures/Interface/TabButton.png"),
            PatchMarginTop = 2,
            PatchMarginBottom = 2,
            PatchMarginLeft = 2,
            PatchMarginRight = 2,
            ContentMarginLeftOverride = 5,
            ContentMarginRightOverride = 5,
            PaddingTop = 3 // Account for the active button's ContentMarginBottomOverride
        };

        return [
            Element<WindowRoot>()
                .Prop(UIRoot.StylePropBackground, LightBackgroundColor),

            Element<PanelContainer>().Class("MapBackground")
                .Prop("panel", new StyleBoxFlat { BackgroundColor = Color. Black}),

            Element<PanelContainer>().Class("ContextMenuBackground")
                .Prop("panel", new StyleBoxFlat() {
                    BackgroundColor = Color.White,
                    BorderColor = Color.DarkGray,
                    BorderThickness = new Thickness(1)
                }),

            Element<PanelContainer>().Class(ControlInfo.StyleClassDMFInfo)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat(LightBackgroundColor)),

            // Default font.
            Element()
                .Prop("font", notoSansFont12)
                .Prop("font-color", Color.Black),

            // VScrollBar grabber normal
            Element<VScrollBar>()
                .Prop(ScrollBar.StylePropertyGrabber, scrollBarNormal),

            // VScrollBar grabber hovered
            Element<VScrollBar>().Pseudo(ScrollBar.StylePseudoClassHover)
                .Prop(ScrollBar.StylePropertyGrabber, scrollBarHovered),

            // VScrollBar grabber grabbed
            Element<VScrollBar>().Pseudo(ScrollBar.StylePseudoClassGrabbed)
                .Prop(ScrollBar.StylePropertyGrabber, scrollBarGrabbed),

            // HScrollBar grabber normal
            Element<HScrollBar>()
                .Prop(ScrollBar.StylePropertyGrabber, scrollBarNormal),

            // HScrollBar grabber hovered
            Element<HScrollBar>().Pseudo(ScrollBar.StylePseudoClassHover)
                .Prop(ScrollBar.StylePropertyGrabber, scrollBarHovered),

            // HScrollBar grabber grabbed
            Element<HScrollBar>().Pseudo(ScrollBar.StylePseudoClassGrabbed)
                .Prop(ScrollBar.StylePropertyGrabber, scrollBarGrabbed),

            // Window background default color.
            Element().Class(DefaultWindow.StyleClassWindowPanel)
                .Prop("panel", new StyleBoxFlat { BackgroundColor = Color.FromHex("#4A4A4A") }),

            // Window title properties
            Element().Class(DefaultWindow.StyleClassWindowTitle)
                // Color
                .Prop(Label.StylePropertyFontColor, Color.FromHex("#000000"))
                // Font
                .Prop(Label.StylePropertyFont, notoSansBoldFont14),

            // Window header color.
            Element().Class(DefaultWindow.StyleClassWindowHeader)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat {
                    BackgroundColor = Color.FromHex("#636396"), Padding = new Thickness(1, 1)
                }),

            // Window close button
            Element().Class(DefaultWindow.StyleClassWindowCloseButton)
                // Button texture
                .Prop(TextureButton.StylePropertyTexture, textureCloseButton)
                // Normal button color
                .Prop(Control.StylePropertyModulateSelf, Color.FromHex("#000000")),

            // Window close button hover color
            Element().Class(DefaultWindow.StyleClassWindowCloseButton).Pseudo(TextureButton.StylePseudoClassHover)
                .Prop(Control.StylePropertyModulateSelf, Color.FromHex("#505050")),

            // Window close button pressed color
            Element().Class(DefaultWindow.StyleClassWindowCloseButton).Pseudo(TextureButton.StylePseudoClassPressed)
                .Prop(Control.StylePropertyModulateSelf, Color.FromHex("#808080")),

            // Button style normal
            Element<ContainerButton>().Class(ContainerButton.StyleClassButton).Pseudo(ContainerButton.StylePseudoClassNormal)
                .Prop(ContainerButton.StylePropertyStyleBox, new StyleBoxFlat { BackgroundColor = Color.FromHex("#C0C0C0"), BorderThickness = new Thickness(1), BorderColor = Color.FromHex("#707070")}),

            // Button style hovered
            Element<ContainerButton>().Class(ContainerButton.StyleClassButton).Pseudo(ContainerButton.StylePseudoClassHover)
                .Prop(ContainerButton.StylePropertyStyleBox, new StyleBoxFlat { BackgroundColor = Color.FromHex("#D0D0D0"), BorderThickness = new Thickness(1), BorderColor = Color.FromHex("#707070")}),

            // Button style pressed
            Element<ContainerButton>().Class(ContainerButton.StyleClassButton).Pseudo(ContainerButton.StylePseudoClassPressed)
                .Prop(ContainerButton.StylePropertyStyleBox, new StyleBoxFlat { BackgroundColor = Color.FromHex("#E0E0E0"), BorderThickness = new Thickness(1), BorderColor = Color.FromHex("#707070") }),

            // Button style disabled
            Element<ContainerButton>().Class(ContainerButton.StyleClassButton).Pseudo(ContainerButton.StylePseudoClassDisabled)
                .Prop(ContainerButton.StylePropertyStyleBox, new StyleBoxFlat { BackgroundColor = Color.FromHex("#FAFAFA"), BorderThickness = new Thickness(1), BorderColor = Color.FromHex("#707070")}),

            // DMF ControlButton
            Element<Label>().Class(ControlButton.StyleClassDMFButton)
                .Prop(Label.StylePropertyAlignMode, Label.AlignMode.Center)
                .Prop(Label.StylePropertyFont, notoSansFont8),
            Element<Label>().Class(ControlButton.StyleClassDMFButton).Class(ControlButton.StyleClassDMFCheckBox)
                .Prop(Label.StylePropertyAlignMode, Label.AlignMode.Left),

            // Verbs in an info control
            Element<Label>().Class(VerbPanel.StyleClassDMFVerb)
                .Prop(Label.StylePropertyFont, notoSansFont8),

            // Stat lines in an info control
            Element<RichTextLabel>().Class(StatPanel.StyleClassDMFStat)
                .Prop(Label.StylePropertyFont, notoSansFont8),

            // DMF window's status bar
            Element<Label>().Class(StyleClassStatusBar)
                .Prop(Label.StylePropertyFont, notoSansFont10),

            // CheckBox unchecked
            Element<TextureRect>().Class(CheckBox.StyleClassCheckBox)
                .Prop(TextureRect.StylePropertyTexture, Texture.Black), // TODO: Add actual texture instead of this.

            // CheckBox unchecked
            Element<TextureRect>().Class(CheckBox.StyleClassCheckBox, CheckBox.StyleClassCheckBoxChecked)
                .Prop(TextureRect.StylePropertyTexture, Texture.White), // TODO: Add actual texture instead of this.

            // LineEdit
            Element<LineEdit>()
                // background color
                .Prop(LineEdit.StylePropertyStyleBox, MakeLineEditStyleBox(Color.White))
                // default font color
                .Prop("font-color", Color.Black)
                .Prop("cursor-color", Color.Black),

            // LineEdit non-editable text color
            Element<LineEdit>().Class(LineEdit.StyleClassLineEditNotEditable)
                .Prop("font-color", Color.FromHex("#363636")),

            // LineEdit placeholder text color
            Element<LineEdit>().Pseudo(LineEdit.StylePseudoClassPlaceholder)
                .Prop("font-color", Color.FromHex("#7d7d7d")),

            // TextEdit
            Element<TextEdit>()
                // default font color
                .Prop("font-color", Color.Black)
                .Prop("cursor-color", Color.Black),

            // ItemList selected item
            Element<ItemList>()
                .Prop(ItemList.StylePropertyBackground, new StyleBoxFlat {
                    BackgroundColor = Color.White,
                    BorderThickness = new Thickness(2, 2, 1, 1), // pretend shadow effect
                    BorderColor = Color.FromHex("#abadb3")
                })
                .Prop(ItemList.StylePropertyItemBackground, new StyleBoxFlat {
                    ContentMarginLeftOverride = 4,
                    ContentMarginRightOverride = 8,
                    Padding = new Thickness(2, 2, 1, 1)
                })
                .Prop(ItemList.StylePropertySelectedItemBackground, new StyleBoxFlat {
                    BackgroundColor = Color.FromHex("#0000aa99"),
                    // this is INTENDED do not make the overrides a padding
                    ContentMarginLeftOverride = 4,
                    ContentMarginRightOverride = 8,
                    Padding = new Thickness(2, 2, 1, 1)
                })
                .Prop(ItemList.StylePropertyDisabledItemBackground, new StyleBoxFlat {
                    ContentMarginLeftOverride = 4,
                    ContentMarginRightOverride = 8,
                    Padding = new Thickness(2, 2, 1, 1)
                }),

            // TabContainer
            Element<TabContainer>()
                .Prop(TabContainer.StylePropertyPanelStyleBox, new StyleBoxInfoPanel(LightBackgroundColor))
                // Active tab style
                .Prop(TabContainer.StylePropertyTabStyleBox, tabButtonActive)
                // Inactive tab style
                .Prop(TabContainer.StylePropertyTabStyleBoxInactive, tabButtonInactive)
                .Prop(TabContainer.stylePropertyTabFontColor, Color.Black)
                .Prop(TabContainer.StylePropertyTabFontColorInactive, Color.Black)
                .Prop("font", notoSansFont10),

            //BarControl - composed of ProgressBar and Slider
            Element<ProgressBar>()
                .Prop(ProgressBar.StylePropertyBackground, new StyleBoxFlat { BackgroundColor = Color.LightGray, BorderThickness = new Thickness(1), BorderColor = Color.Black})
                .Prop(ProgressBar.StylePropertyForeground, new StyleBoxFlat { BackgroundColor = Color.Transparent, BorderThickness = new Thickness(1), BorderColor = Color.Black}),
            Element<Slider>()
                .Prop(Slider.StylePropertyBackground, new StyleBoxFlat { BackgroundColor = Color.Transparent, BorderThickness = new Thickness(1), BorderColor = Color.Black})
                .Prop(Slider.StylePropertyForeground, new StyleBoxFlat { BackgroundColor = Color.LightGray, BorderThickness = new Thickness(1), BorderColor = Color.Black})
                .Prop(Slider.StylePropertyGrabber, new StyleBoxFlat { BackgroundColor = Color.Transparent, BorderThickness = new Thickness(1), BorderColor = Color.Black, ContentMarginLeftOverride=10, ContentMarginRightOverride=10})
                .Prop(Slider.StylePropertyFill, new StyleBoxFlat { BackgroundColor = Color.Transparent, BorderThickness = new Thickness(0), BorderColor = Color.Black}),

            // that thing on the top, some might say "topbar"
            Element<MenuBar>()
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat {
                    Padding = new Thickness(1)
                }),

            new StyleRule(new SelectorChild(
                    new SelectorElement(typeof(MenuBar.MenuTopButton), null, null, null),
                    new SelectorElement(typeof(Label), null, null, null)),
                [
                    new StyleProperty("font", notoSansFont10)
                ]),

            Element<MenuBar.MenuTopButton>()
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat {
                    ContentMarginLeftOverride = 3,
                    ContentMarginRightOverride = 3,
                    ContentMarginTopOverride = 2,
                    ContentMarginBottomOverride = 2,
                }),

            Element<MenuBar.MenuTopButton>()
                .Pseudo(MenuBar.MenuTopButton.StylePseudoClassHover)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat {
                    BackgroundColor = Color.FromHex("#bfbfbf"),
                    ContentMarginLeftOverride = 3,
                    ContentMarginRightOverride = 3,
                    ContentMarginTopOverride = 2,
                    ContentMarginBottomOverride = 2,
                }),
        ];
    }
}
