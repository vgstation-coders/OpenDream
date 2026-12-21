using System.Numerics;
using OpenDreamClient.Interface.Controls;
using OpenDreamClient.Interface.Controls.UI;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using static Robust.Client.UserInterface.StylesheetHelpers;

namespace OpenDreamClient.Interface;

/// <summary>
/// The "nanotrasen" theme a skin can pick with its default window's theme attribute:
/// dark navy and slate with chamfered buttons, in the colors and shapes of Space Station 14's own stylesheet.
/// </summary>
public static class NanotrasenStylesheet {
    // Space Station 14's palettes, as its Oklab shifts of each base color come out
    private static readonly Color DefaultButtonColor = Color.FromHex("#424665");
    private static readonly Color DefaultButtonHoverColor = Color.FromHex("#4f5376");
    private static readonly Color DefaultButtonPressedColor = Color.FromHex("#136128"); // Pressed and checked buttons are green
    private static readonly Color DefaultButtonDisabledColor = Color.FromHex("#2a2d45");
    private static readonly Color DefaultGoodColor = Color.FromHex("#297339");
    private static readonly Color DefaultPaneColor = Color.FromHex("#2b2c3b");
    private static readonly Color DefaultPanelColor = Color.FromHex("#252632");
    private static readonly Color DefaultHeadingColor = Color.FromHex("#1f1f23");
    private static readonly Color DefaultDividerColor = Color.FromHex("#444551");
    private static readonly Color DefaultDarkColor = Color.FromHex("#171823");
    private static readonly Color DefaultInputColor = Color.FromHex("#24242b");
    private static readonly Color DefaultInputBorderColor = Color.FromHex("#3d4059");

    // The colors a skin or player can change with the default window's theme-button-color, theme-checked-color and
    // theme-background-color, and those worked out from each, shifted from it as Space Station 14's are from its own
    public static Color ButtonColor { get; private set; } = DefaultButtonColor;
    public static Color ButtonHoverColor { get; private set; } = DefaultButtonHoverColor;
    public static Color ButtonDisabledColor { get; private set; } = DefaultButtonDisabledColor;
    public static Color InputBorderColor { get; private set; } = DefaultInputBorderColor;
    public static Color ButtonPressedColor { get; private set; } = DefaultButtonPressedColor;
    public static Color GoodColor { get; private set; } = DefaultGoodColor;
    public static Color PaneColor { get; private set; } = DefaultPaneColor;
    public static Color PanelColor { get; private set; } = DefaultPanelColor;
    public static Color HeadingColor { get; private set; } = DefaultHeadingColor;
    public static Color DividerColor { get; private set; } = DefaultDividerColor;
    public static Color DarkColor { get; private set; } = DefaultDarkColor;
    public static Color InputColor { get; private set; } = DefaultInputColor;

    public static readonly Color DangerColor = Color.FromHex("#9a181c");
    public static readonly Color DangerHoverColor = Color.FromHex("#b62124");
    public static readonly Color GoldColor = Color.FromHex("#a88b5e");
    public static readonly Color OutlineColor = Color.FromHex("#494949");
    public static readonly Color TextColor = Color.White;
    public static readonly Color SubtextColor = Color.FromHex("#a9a9a9");
    public static readonly Color CloseColor = Color.FromHex("#8c8c8c");
    public static readonly Color CloseHoverColor = Color.FromHex("#d8383b");

    // Style classes a skin can give controls with style-class
    public const string StyleClassOpenLeft = "OpenLeft";
    public const string StyleClassOpenRight = "OpenRight";
    public const string StyleClassOpenBoth = "OpenBoth";
    public const string StyleClassLarge = "Large";
    public const string StyleClassDanger = "Danger";
    public const string StyleClassHeading = "Heading";
    public const string StyleClassPanel = "Panel";
    public const string StyleClassPane = "Pane";
    public const string StyleClassDivider = "Divider";
    public const string StyleClassTitle = "Title";
    public const string StyleClassSubtext = "Subtext";
    public const string StyleClassStripes = "Stripes";

    /// <summary>A radio button's box, on the <see cref="CheckBox"/> an info control makes for one</summary>
    public const string StyleClassRadio = "DMFRadio";

    /// <summary>The icon of a heading that opens a menu, such as a verb menu's</summary>
    public const string StyleClassMenuIcon = "NanotrasenMenuIcon";

    /// <summary>A label in a heading that says how many things are under it</summary>
    public const string StyleClassHeadingCount = "NanotrasenHeadingCount";

    /// <summary>A stat line's name, next to its value</summary>
    public const string StyleClassStatName = "DMFStatName";

    private const float SmallChamfer = 7f;
    private const float LargeChamfer = 10f;

    /// <summary>
    /// Changes the theme's colors, each to Space Station 14's for <see cref="Color.Transparent"/>.
    /// The stylesheet has to be made again for them to show.
    /// </summary>
    /// <param name="button">Buttons, which are lighter on hover</param>
    /// <param name="checkedColor">Buttons while pressed or checked, and the fill of bars and sliders</param>
    /// <param name="background">The panes, with the panels, headings and inputs on them</param>
    /// <returns>Whether any changed</returns>
    public static bool SetColors(Color button, Color checkedColor, Color background) {
        var before = (ButtonColor, ButtonPressedColor, PaneColor);
        ButtonColor = (button == Color.Transparent) ? DefaultButtonColor : button.WithAlpha(1f);
        ButtonPressedColor = (checkedColor == Color.Transparent) ? DefaultButtonPressedColor : checkedColor.WithAlpha(1f);
        PaneColor = (background == Color.Transparent) ? DefaultPaneColor : background.WithAlpha(1f);
        if (before == (ButtonColor, ButtonPressedColor, PaneColor))
            return false;

        ButtonHoverColor = Shift(ButtonColor, DefaultButtonColor, DefaultButtonHoverColor);
        ButtonDisabledColor = Shift(ButtonColor, DefaultButtonColor, DefaultButtonDisabledColor);
        InputBorderColor = Shift(ButtonColor, DefaultButtonColor, DefaultInputBorderColor);
        GoodColor = Shift(ButtonPressedColor, DefaultButtonPressedColor, DefaultGoodColor);
        PanelColor = Shift(PaneColor, DefaultPaneColor, DefaultPanelColor);
        HeadingColor = Shift(PaneColor, DefaultPaneColor, DefaultHeadingColor);
        DividerColor = Shift(PaneColor, DefaultPaneColor, DefaultDividerColor);
        DarkColor = Shift(PaneColor, DefaultPaneColor, DefaultDarkColor);
        InputColor = Shift(PaneColor, DefaultPaneColor, DefaultInputColor);
        return true;
    }

    /// <summary>
    /// A color as far from a base color, in Oklab, as one of Space Station 14's colors is from the base it shifted
    /// </summary>
    private static Color Shift(Color color, Color defaultBase, Color defaultShifted) {
        static Vector4 Lab(Color srgb) => Color.ToLab(Color.FromSrgb(srgb));

        var lab = Lab(color) + (Lab(defaultShifted) - Lab(defaultBase));
        lab.X = Math.Clamp(lab.X, 0f, 1f);
        lab.W = 1f;

        var linear = Color.FromLab(lab); // Can fall outside what a screen shows
        return Color.ToSrgb(new Color(Math.Clamp(linear.R, 0f, 1f), Math.Clamp(linear.G, 0f, 1f), Math.Clamp(linear.B, 0f, 1f)));
    }

    public static StyleRule[] MakeRules() {
        var res = IoCManager.Resolve<IResourceCache>();
        Texture Tex(string path) => res.GetResource<TextureResource>(path).Texture;

        var notoSans = res.GetResource<FontResource>("/Fonts/NotoSans-Regular.ttf");
        var notoSansBold = res.GetResource<FontResource>("/Fonts/NotoSans-Bold.ttf");
        var boxfont = res.GetResource<FontResource>("/Fonts/Boxfont-round/Boxfont Round.ttf");
        var font9 = new VectorFont(notoSans, 9);
        var font10 = new VectorFont(notoSans, 10);
        var boldFont10 = new VectorFont(notoSansBold, 10);
        var titleFont = new VectorFont(boxfont, 13);
        var bigTitleFont = new VectorFont(boxfont, 20);

        var textureClose = Tex("/Textures/Interface/cross.svg.png");

        var scrollBar = new StyleBoxFlat(DividerColor) { ContentMarginLeftOverride = 8, ContentMarginTopOverride = 8 };
        var scrollBarHover = new StyleBoxFlat(Color.FromHex("#545562")) { ContentMarginLeftOverride = 8, ContentMarginTopOverride = 8 };
        var scrollBarGrabbed = new StyleBoxFlat(Color.FromHex("#5d5e6e")) { ContentMarginLeftOverride = 8, ContentMarginTopOverride = 8 };

        var rules = new List<StyleRule> {
            Element<WindowRoot>()
                .Prop(UIRoot.StylePropBackground, PanelColor),

            Element<PanelContainer>().Class("MapBackground")
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat(Color.Black)),

            Element<PanelContainer>().Class("ContextMenuBackground")
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat {
                    BackgroundColor = PanelColor,
                    BorderColor = DividerColor,
                    BorderThickness = new Thickness(1)
                }),

            // The pane behind an info control's panels shows through
            Element<PanelContainer>().Class(ControlInfo.StyleClassDMFInfo)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxEmpty()),

            Element()
                .Prop("font", font10)
                .Prop("font-color", TextColor),

            Element<VScrollBar>().Prop(ScrollBar.StylePropertyGrabber, scrollBar),
            Element<VScrollBar>().Pseudo(ScrollBar.StylePseudoClassHover).Prop(ScrollBar.StylePropertyGrabber, scrollBarHover),
            Element<VScrollBar>().Pseudo(ScrollBar.StylePseudoClassGrabbed).Prop(ScrollBar.StylePropertyGrabber, scrollBarGrabbed),
            Element<HScrollBar>().Prop(ScrollBar.StylePropertyGrabber, scrollBar),
            Element<HScrollBar>().Pseudo(ScrollBar.StylePseudoClassHover).Prop(ScrollBar.StylePropertyGrabber, scrollBarHover),
            Element<HScrollBar>().Pseudo(ScrollBar.StylePseudoClassGrabbed).Prop(ScrollBar.StylePropertyGrabber, scrollBarGrabbed),

            // RT's own windows, which the debug tools use
            Element().Class(DefaultWindow.StyleClassWindowPanel)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat(PanelColor)),
            Element().Class(DefaultWindow.StyleClassWindowHeader)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat(HeadingColor) { Padding = new Thickness(1, 1) }),
            Element().Class(DefaultWindow.StyleClassWindowTitle)
                .Prop(Label.StylePropertyFontColor, GoldColor)
                .Prop(Label.StylePropertyFont, titleFont),
            Element().Class(DefaultWindow.StyleClassWindowCloseButton)
                .Prop(TextureButton.StylePropertyTexture, textureClose)
                .Prop(Control.StylePropertyModulateSelf, CloseColor),
            Element().Class(DefaultWindow.StyleClassWindowCloseButton).Pseudo(TextureButton.StylePseudoClassHover)
                .Prop(Control.StylePropertyModulateSelf, CloseHoverColor),

            // A verb menu's heading
            Element<TextureRect>().Class(StyleClassMenuIcon)
                .Prop(TextureRect.StylePropertyTexture, Tex("/Textures/Interface/Nanotrasen/menu.png")),

            // Text on the DMF's controls
            Element<Label>().Class(ControlButton.StyleClassDMFButton)
                .Prop(Label.StylePropertyAlignMode, Label.AlignMode.Center)
                .Prop(Label.StylePropertyFont, font10),
            Element<Label>().Class(ControlButton.StyleClassDMFButton).Class(ControlButton.StyleClassDMFCheckBox)
                .Prop(Label.StylePropertyAlignMode, Label.AlignMode.Left),
            Element<Label>().Class(VerbPanel.StyleClassDMFVerb)
                .Prop(Label.StylePropertyFont, font10),
            Element<RichTextLabel>().Class(StatPanel.StyleClassDMFStat)
                .Prop(Label.StylePropertyFont, font10),
            Element<Label>().Class(DreamStylesheet.StyleClassStatusBar)
                .Prop(Label.StylePropertyFont, font9)
                .Prop(Label.StylePropertyFontColor, SubtextColor),
            Element<Label>().Class(StyleClassHeadingCount)
                .Prop(Label.StylePropertyFont, font9)
                .Prop(Label.StylePropertyFontColor, SubtextColor),
            Element<Label>().Class(ConnectionStatus.StyleClassConnectionText)
                .Prop(Label.StylePropertyFont, font9)
                .Prop(Label.StylePropertyFontColor, SubtextColor),

            // Checkboxes and radio buttons
            Element<TextureRect>().Class(CheckBox.StyleClassCheckBox)
                .Prop(TextureRect.StylePropertyTexture, Tex("/Textures/Interface/Nanotrasen/checkbox.png")),
            Element<TextureRect>().Class(CheckBox.StyleClassCheckBox, CheckBox.StyleClassCheckBoxChecked)
                .Prop(TextureRect.StylePropertyTexture, Tex("/Textures/Interface/Nanotrasen/checkbox_checked.png")),
            Element<TextureRect>().Class(CheckBox.StyleClassCheckBox, StyleClassRadio)
                .Prop(TextureRect.StylePropertyTexture, Tex("/Textures/Interface/Nanotrasen/radio.png")),
            Element<TextureRect>().Class(CheckBox.StyleClassCheckBox, CheckBox.StyleClassCheckBoxChecked, StyleClassRadio)
                .Prop(TextureRect.StylePropertyTexture, Tex("/Textures/Interface/Nanotrasen/radio_checked.png")),

            Element<LineEdit>()
                .Prop(LineEdit.StylePropertyStyleBox, new StyleBoxFlat {
                    BackgroundColor = InputColor,
                    BorderColor = InputBorderColor,
                    BorderThickness = new Thickness(1),
                    ContentMarginLeftOverride = 6,
                    ContentMarginRightOverride = 6,
                    ContentMarginTopOverride = 4,
                    ContentMarginBottomOverride = 4
                })
                .Prop("font-color", TextColor)
                .Prop("cursor-color", TextColor),
            Element<LineEdit>().Class(LineEdit.StyleClassLineEditNotEditable)
                .Prop("font-color", SubtextColor),
            Element<LineEdit>().Pseudo(LineEdit.StylePseudoClassPlaceholder)
                .Prop("font-color", SubtextColor),

            Element<TextEdit>()
                .Prop("font-color", TextColor)
                .Prop("cursor-color", TextColor),

            Element<ItemList>()
                .Prop(ItemList.StylePropertyBackground, new StyleBoxFlat {
                    BackgroundColor = DarkColor,
                    BorderColor = InputBorderColor,
                    BorderThickness = new Thickness(1)
                })
                .Prop(ItemList.StylePropertyItemBackground, new StyleBoxFlat {
                    ContentMarginLeftOverride = 4,
                    ContentMarginRightOverride = 8,
                    Padding = new Thickness(2, 2, 1, 1)
                })
                .Prop(ItemList.StylePropertySelectedItemBackground, new StyleBoxFlat {
                    BackgroundColor = ButtonColor,
                    ContentMarginLeftOverride = 4,
                    ContentMarginRightOverride = 8,
                    Padding = new Thickness(2, 2, 1, 1)
                })
                .Prop(ItemList.StylePropertyDisabledItemBackground, new StyleBoxFlat {
                    ContentMarginLeftOverride = 4,
                    ContentMarginRightOverride = 8,
                    Padding = new Thickness(2, 2, 1, 1)
                }),

            // An info control's tabs: the one on top is a heading in gold, like a window's
            Element<TabContainer>()
                .Prop(TabContainer.StylePropertyPanelStyleBox, new StyleBoxChamfer {
                    BackgroundColor = PanelColor,
                    CutCorners = StyleBoxChamfer.Corners.BottomLeft,
                    ChamferSize = LargeChamfer,
                    ContentMarginTopOverride = 8,
                    ContentMarginBottomOverride = 8,
                    ContentMarginLeftOverride = 4,
                    ContentMarginRightOverride = 4
                })
                .Prop(TabContainer.StylePropertyTabStyleBox, new StyleBoxChamfer {
                    BackgroundColor = HeadingColor,
                    CutCorners = StyleBoxChamfer.Corners.TopRight,
                    ChamferSize = SmallChamfer,
                    ContentMarginLeftOverride = 10,
                    ContentMarginRightOverride = 14,
                    ContentMarginTopOverride = 5,
                    ContentMarginBottomOverride = 5
                })
                .Prop(TabContainer.StylePropertyTabStyleBoxInactive, new StyleBoxChamfer {
                    BackgroundColor = PaneColor,
                    CutCorners = StyleBoxChamfer.Corners.TopRight,
                    ChamferSize = SmallChamfer,
                    ContentMarginLeftOverride = 10,
                    ContentMarginRightOverride = 14,
                    ContentMarginTopOverride = 5,
                    ContentMarginBottomOverride = 5
                })
                .Prop(TabContainer.stylePropertyTabFontColor, GoldColor)
                .Prop(TabContainer.StylePropertyTabFontColorInactive, SubtextColor)
                .Prop("font", titleFont),

            Element<ProgressBar>()
                .Prop(ProgressBar.StylePropertyBackground, new StyleBoxFlat {
                    BackgroundColor = DarkColor, BorderColor = OutlineColor, BorderThickness = new Thickness(1)
                })
                .Prop(ProgressBar.StylePropertyForeground, new StyleBoxFlat(GoodColor)),

            Element<Slider>()
                .Prop(Slider.StylePropertyBackground, new StyleBoxFlat(DarkColor))
                .Prop(Slider.StylePropertyForeground, new StyleBoxFlat {
                    BackgroundColor = Color.Transparent, BorderColor = OutlineColor, BorderThickness = new Thickness(1)
                })
                .Prop(Slider.StylePropertyFill, new StyleBoxFlat(GoodColor))
                .Prop(Slider.StylePropertyGrabber, new StyleBoxFlat {
                    BackgroundColor = Color.FromHex("#303030"),
                    BorderColor = Color.FromHex("#6a6a6a"),
                    BorderThickness = new Thickness(1),
                    ContentMarginLeftOverride = 6,
                    ContentMarginRightOverride = 6
                }),

            // The DMF's menu bar
            Element<MenuBar>()
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat(HeadingColor) { Padding = new Thickness(1) }),
            new StyleRule(new SelectorChild(
                    new SelectorElement(typeof(MenuBar.MenuTopButton), null, null, null),
                    new SelectorElement(typeof(Label), null, null, null)),
                [
                    new StyleProperty("font", font10),
                    new StyleProperty(Label.StylePropertyFontColor, TextColor)
                ]),
            Element<MenuBar.MenuTopButton>()
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat {
                    ContentMarginLeftOverride = 6, ContentMarginRightOverride = 6,
                    ContentMarginTopOverride = 2, ContentMarginBottomOverride = 2
                }),
            Element<MenuBar.MenuTopButton>().Pseudo(MenuBar.MenuTopButton.StylePseudoClassHover)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat {
                    BackgroundColor = ButtonHoverColor,
                    ContentMarginLeftOverride = 6, ContentMarginRightOverride = 6,
                    ContentMarginTopOverride = 2, ContentMarginBottomOverride = 2
                }),

            // Labels a skin dresses as parts of a window: a heading over a panel, with a divider between
            Element<PanelContainer>().Class(StyleClassHeading)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxChamfer {
                    BackgroundColor = HeadingColor,
                    CutCorners = StyleBoxChamfer.Corners.TopRight,
                    ChamferSize = LargeChamfer,
                    ContentMarginLeftOverride = 10,
                    ContentMarginRightOverride = 10
                }),
            Child().Parent(Element<PanelContainer>().Class(StyleClassHeading)).Child(Element<Label>())
                .Prop(Label.StylePropertyFont, titleFont)
                .Prop(Label.StylePropertyFontColor, GoldColor),
            Element<PanelContainer>().Class(StyleClassPanel)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxChamfer {
                    BackgroundColor = PanelColor,
                    CutCorners = StyleBoxChamfer.Corners.BottomLeft,
                    ChamferSize = LargeChamfer
                }),
            Element<PanelContainer>().Class(StyleClassPane)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat(PaneColor)),
            Element<PanelContainer>().Class(StyleClassDivider)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat(DividerColor)),
            Element<PanelContainer>().Class(StyleClassStripes)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxTexture {
                    Texture = Tex("/Textures/Interface/Nanotrasen/stripes.png"),
                    Mode = StyleBoxTexture.StretchMode.Tile
                }),
            Child().Parent(Element<PanelContainer>().Class(StyleClassTitle)).Child(Element<Label>())
                .Prop(Label.StylePropertyFont, bigTitleFont)
                .Prop(Label.StylePropertyFontColor, GoldColor),
            Element<Label>().Class(StyleClassTitle)
                .Prop(Label.StylePropertyFont, titleFont)
                .Prop(Label.StylePropertyFontColor, GoldColor),
            Child().Parent(Element<PanelContainer>().Class(StyleClassSubtext)).Child(Element<Label>())
                .Prop(Label.StylePropertyFont, font9)
                .Prop(Label.StylePropertyFontColor, SubtextColor),
            Element<Label>().Class(StyleClassSubtext)
                .Prop(Label.StylePropertyFont, font9)
                .Prop(Label.StylePropertyFontColor, SubtextColor),
            Element<RichTextLabel>().Class(StyleClassStatName)
                .Prop(Label.StylePropertyFont, font10),
            Child().Parent(Element<Button>().Class(StyleClassLarge)).Child(Element<Label>())
                .Prop(Label.StylePropertyFont, boldFont10)
        };

        AddButtonRules(rules);
        return rules.ToArray();
    }

    /// <summary>
    /// Buttons in every shape, size and state: navy, lighter on hover, green while pressed or checked
    /// </summary>
    private static void AddButtonRules(List<StyleRule> rules) {
        (string? Class, StyleBoxChamfer.Corners Corners)[] shapes = [
            (null, StyleBoxChamfer.Corners.Diagonal),
            (StyleClassOpenRight, StyleBoxChamfer.Corners.BottomLeft),
            (StyleClassOpenLeft, StyleBoxChamfer.Corners.TopRight),
            (StyleClassOpenBoth, StyleBoxChamfer.Corners.None)
        ];

        (string? Class, float Chamfer)[] sizes = [(null, SmallChamfer), (StyleClassLarge, LargeChamfer)];

        (string Pseudo, Color Color, Color Danger)[] states = [
            (ContainerButton.StylePseudoClassNormal, ButtonColor, DangerColor),
            (ContainerButton.StylePseudoClassHover, ButtonHoverColor, DangerHoverColor),
            (ContainerButton.StylePseudoClassPressed, ButtonPressedColor, ButtonPressedColor),
            (ContainerButton.StylePseudoClassDisabled, ButtonDisabledColor, ButtonDisabledColor)
        ];

        foreach (var danger in new[] { false, true }) {
            foreach (var shape in shapes) {
                foreach (var size in sizes) {
                    var classes = new List<string> { ContainerButton.StyleClassButton };
                    if (shape.Class != null)
                        classes.Add(shape.Class);
                    if (size.Class != null)
                        classes.Add(size.Class);
                    if (danger)
                        classes.Add(StyleClassDanger);

                    foreach (var state in states) {
                        rules.Add(Element<ContainerButton>().Class(classes.ToArray()).Pseudo(state.Pseudo)
                            .Prop(ContainerButton.StylePropertyStyleBox, new StyleBoxChamfer {
                                BackgroundColor = danger ? state.Danger : state.Color,
                                CutCorners = shape.Corners,
                                ChamferSize = size.Chamfer,
                                ContentMarginLeftOverride = 8,
                                ContentMarginRightOverride = 8,
                                ContentMarginTopOverride = 2,
                                ContentMarginBottomOverride = 2
                            }));
                    }
                }
            }
        }

        rules.Add(Child().Parent(Element<ContainerButton>().Pseudo(ContainerButton.StylePseudoClassDisabled))
            .Child(Element<Label>())
            .Prop(Label.StylePropertyFontColor, SubtextColor));
    }
}
