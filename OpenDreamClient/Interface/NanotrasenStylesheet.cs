using System.Numerics;
using OpenDreamClient.Interface.Controls;
using OpenDreamClient.Interface.Controls.UI;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Client.Utility;
using Robust.Shared.ContentPack;
using Robust.Shared.Utility;
using SixLabors.ImageSharp.PixelFormats;
using Image = SixLabors.ImageSharp.Image;
using static Robust.Client.UserInterface.StylesheetHelpers;

namespace OpenDreamClient.Interface;

/// <summary>
/// What a skin or player can change about the "nanotrasen" theme. A color of <see cref="Color.Transparent"/> is Space
/// Station 14's, or is worked out from the others where the skin changed those. The fonts are system ones for text and
/// titles, each Space Station 14's for "".
/// </summary>
public readonly record struct ThemeSettings {
    /// <summary>Filled buttons, which are the few that matter most</summary>
    public Color Button { get; init; }

    /// <summary>Buttons while pressed or checked, the marks of checkboxes, and the fill of bars</summary>
    public Color Checked { get; init; }

    /// <summary>The page behind everything</summary>
    public Color Background { get; init; }

    /// <summary>The boxes on the page</summary>
    public Color Panel { get; init; }

    /// <summary>The lines around boxes, buttons and inputs</summary>
    public Color Border { get; init; }

    public Color Text { get; init; }

    /// <summary>Text that does something when clicked: every button that isn't filled</summary>
    public Color Link { get; init; }

    public Color Title { get; init; }

    /// <summary>The names of boxes, and the tab on top</summary>
    public Color Heading { get; init; }

    public string Font { get; init; }
    public string TitleFont { get; init; }

    /// <summary>Whether boxes and buttons have square corners rather than Space Station 14's cut ones</summary>
    public bool SquareCorners { get; init; }
}

/// <summary>
/// The "nanotrasen" theme a skin can pick with its default window's theme attribute. Boxes with thin borders lie on a
/// page, most buttons are only text in a border, and color fills just what's checked and the buttons a skin calls
/// Primary. It starts in Space Station 14's colors, fonts and cut corners.
/// </summary>
public static class NanotrasenStylesheet {
    // Space Station 14's palettes, with the navy of its buttons for the border and filled buttons, and lighter gold
    private static readonly Color DefaultButtonColor = Color.FromHex("#4f5376");
    private static readonly Color DefaultPaneColor = Color.FromHex("#1f2029");
    private static readonly Color DefaultPanelColor = Color.FromHex("#2b2c3b");
    private static readonly Color DefaultBorderColor = Color.FromHex("#3d4059");
    private static readonly Color DefaultInputColor = Color.FromHex("#171823");
    private static readonly Color DefaultTextColor = Color.White;
    private static readonly Color DefaultLinkColor = Color.FromHex("#c9cde6");
    private static readonly Color DefaultTitleColor = Color.FromHex("#c9a96e");

    // The colors the checkbox and radio button textures are drawn in
    private static readonly Color TextureBoxColor = Color.FromHex("#1d1d21");
    private static readonly Color TextureBorderColor = Color.FromHex("#3d4059");
    private static readonly Color TextureMarkColor = Color.FromHex("#a88b5e");

    /// <summary>Oklab lightness above which a color counts as light, and its shades go the other way</summary>
    private const float LightLightness = 0.6f;

    /// <summary>Space Station 14's look: every color and font as the theme starts</summary>
    public static readonly ThemeSettings DefaultSettings = new() {
        Button = Color.Transparent,
        Checked = Color.Transparent,
        Background = Color.Transparent,
        Panel = Color.Transparent,
        Border = Color.Transparent,
        Text = Color.Transparent,
        Link = Color.Transparent,
        Title = Color.Transparent,
        Heading = Color.Transparent,
        Font = "",
        TitleFont = ""
    };

    /// <summary>The colors and fonts the theme has now</summary>
    public static ThemeSettings Settings { get; private set; } = DefaultSettings;

    // The colors a skin or player can change with the default window's theme-*-color attributes, and those worked out
    // from them
    public static Color ButtonColor { get; private set; }
    public static Color ButtonHoverColor { get; private set; }
    public static Color CheckedColor { get; private set; }

    /// <summary>The page, and the panes that cover it</summary>
    public static Color PaneColor { get; private set; }

    /// <summary>Boxes on the page, and the buttons on it that aren't filled</summary>
    public static Color PanelColor { get; private set; }

    /// <summary>What isn't filled while the mouse is over it</summary>
    public static Color HoverColor { get; private set; }

    public static Color BorderColor { get; private set; }

    /// <summary>What a player types or picks in: text inputs, checkboxes, the tracks of bars, buttons that are a choice</summary>
    public static Color InputColor { get; private set; }

    public static Color ScrollBarHoverColor { get; private set; }
    public static Color ScrollBarGrabbedColor { get; private set; }

    /// <summary>Text on panes and panels</summary>
    public static Color TextColor { get; private set; }

    /// <summary>Text that does something when clicked, and the icons with it</summary>
    public static Color LinkColor { get; private set; }

    public static Color TitleColor { get; private set; }

    /// <summary>The names of panels, and the tab on top</summary>
    public static Color HeadingColor { get; private set; }

    /// <summary>Text that matters less: counts, hints, the tabs underneath</summary>
    public static Color SubtextColor { get; private set; }

    /// <summary>Text on filled buttons, and on buttons while pressed or checked: whichever reads on their color</summary>
    public static Color ButtonTextColor { get; private set; }
    public static Color CheckedTextColor { get; private set; }

    /// <summary>Text that matters less, such as a count, on a checked button</summary>
    public static Color CheckedSubtextColor { get; private set; }

    public static readonly Color DangerColor = Color.FromHex("#9a181c");
    public static readonly Color DangerHoverColor = Color.FromHex("#b62124");
    public static readonly Color CloseColor = Color.FromHex("#8c8c8c");
    public static readonly Color CloseHoverColor = Color.FromHex("#d8383b");

    // Style classes a skin can give controls with style-class. A button without one of the first four is text in a border.
    /// <summary>A button filled with the theme's color</summary>
    public const string StyleClassPrimary = "Primary";

    /// <summary>A button filled with red</summary>
    public const string StyleClassDanger = "Danger";

    /// <summary>A button that's one of a few choices, on the background of an input</summary>
    public const string StyleClassField = "Field";

    /// <summary>A button in a list: only text, until the mouse is over it</summary>
    public const string StyleClassRow = "Row";

    public const string StyleClassOpenLeft = "OpenLeft";
    public const string StyleClassOpenRight = "OpenRight";
    public const string StyleClassOpenBoth = "OpenBoth";
    public const string StyleClassHeading = "Heading";
    public const string StyleClassPanel = "Panel";
    public const string StyleClassPane = "Pane";
    public const string StyleClassDivider = "Divider";
    public const string StyleClassTitle = "Title";
    public const string StyleClassSubtext = "Subtext";

    /// <summary>A radio button's box, on the <see cref="CheckBox"/> an info control makes for one</summary>
    public const string StyleClassRadio = "DMFRadio";

    /// <summary>The arrow next to a heading that opens a menu, such as a verb menu's</summary>
    public const string StyleClassMenuArrow = "NanotrasenMenuArrow";

    /// <summary>
    /// Text on a button that holds more than a label, such as an entry of the verb menu, whose text the rules for a
    /// button's own label don't reach. With <see cref="StyleClassCheckedLabel"/> while the button is checked.
    /// </summary>
    public const string StyleClassButtonText = "NanotrasenButtonText";

    /// <summary>A count on such a button, with <see cref="StyleClassCheckedLabel"/> while the button is checked</summary>
    public const string StyleClassButtonCount = "NanotrasenButtonCount";

    /// <summary>
    /// An icon over or beside a button's text, drawn in white, that takes the text's color. With
    /// <see cref="StyleClassFilledLabel"/> or <see cref="StyleClassCheckedLabel"/> like the text.
    /// </summary>
    public const string StyleClassButtonIcon = "NanotrasenButtonIcon";

    /// <summary>The label of a Primary button, which has the button color behind it</summary>
    public const string StyleClassFilledLabel = "NanotrasenFilled";

    /// <summary>The label of a checked pushbox, which has the checked color behind it</summary>
    public const string StyleClassCheckedLabel = "NanotrasenChecked";

    /// <summary>A stat line's name, next to its value</summary>
    public const string StyleClassStatName = "DMFStatName";

    private const float SmallChamfer = 7f;
    private const float LargeChamfer = 10f;

    /// <summary>Fonts loaded from the player's system, by family, boldness and size; null where it isn't installed</summary>
    private static readonly Dictionary<(string Family, bool Bold, int Size), Font?> SystemFonts = new();

    /// <summary>The theme's textures in its colors, by their path and those colors</summary>
    private static readonly Dictionary<(string Path, Color Box, Color Border, Color Mark), Texture> RecoloredTextures = new();

    static NanotrasenStylesheet() {
        UpdateColors();
    }

    /// <summary>
    /// Changes the theme's colors, fonts and corners. The stylesheet has to be made again for them to show.
    /// </summary>
    /// <returns>Whether any changed</returns>
    public static bool SetTheme(ThemeSettings settings) {
        settings = settings with {
            Font = settings.Font.Trim(),
            TitleFont = settings.TitleFont.Trim()
        };

        if (settings == Settings)
            return false;

        Settings = settings;
        UpdateColors();
        return true;
    }

    private static void UpdateColors() {
        static Color Pick(Color color, Color fallback) =>
            (color == Color.Transparent) ? fallback : color.WithAlpha(1f);

        PaneColor = Pick(Settings.Background, DefaultPaneColor);
        PanelColor = Pick(Settings.Panel, Shift(PaneColor, DefaultPaneColor, DefaultPanelColor));
        BorderColor = Pick(Settings.Border, Shift(PanelColor, DefaultPanelColor, DefaultBorderColor));
        InputColor = Shift(PaneColor, DefaultPaneColor, DefaultInputColor);

        TextColor = Pick(Settings.Text, DefaultTextColor);
        LinkColor = Pick(Settings.Link, (TextColor == DefaultTextColor) ? DefaultLinkColor : TextColor);
        TitleColor = Pick(Settings.Title, DefaultTitleColor);
        HeadingColor = Pick(Settings.Heading, TitleColor);
        SubtextColor = Mix(TextColor, PanelColor, 0.4f);

        ButtonColor = Pick(Settings.Button, DefaultButtonColor);
        ButtonTextColor = TextOn(ButtonColor);
        ButtonHoverColor = Mix(ButtonColor, ButtonTextColor, 0.12f);
        CheckedColor = Pick(Settings.Checked, ButtonColor);
        CheckedTextColor = TextOn(CheckedColor);
        CheckedSubtextColor = Mix(CheckedTextColor, CheckedColor, 0.3f);

        HoverColor = Mix(PanelColor, LinkColor, 0.13f);
        ScrollBarHoverColor = Mix(BorderColor, TextColor, 0.25f);
        ScrollBarGrabbedColor = Mix(BorderColor, TextColor, 0.4f);
    }

    private static Vector4 Lab(Color srgb) => Color.ToLab(Color.FromSrgb(srgb));

    private static Color FromLab(Vector4 lab) {
        lab.X = Math.Clamp(lab.X, 0f, 1f);
        lab.W = 1f;

        var linear = Color.FromLab(lab); // Can fall outside what a screen shows
        return Color.ToSrgb(new Color(Math.Clamp(linear.R, 0f, 1f), Math.Clamp(linear.G, 0f, 1f), Math.Clamp(linear.B, 0f, 1f)));
    }

    private static bool IsLight(Color color) => Lab(color).X > LightLightness;

    /// <summary>
    /// A color as far from a base color, in Oklab, as one of Space Station 14's colors is from the base it shifted.
    /// From a light color it goes the other way in lightness: panels darker than the page, and borders darker still.
    /// </summary>
    private static Color Shift(Color color, Color defaultBase, Color defaultShifted) {
        var lab = Lab(color);
        var shift = Lab(defaultShifted) - Lab(defaultBase);
        if (lab.X > LightLightness)
            shift.X = -shift.X;

        return FromLab(lab + shift);
    }

    /// <summary>A color part of the way to another, in Oklab</summary>
    private static Color Mix(Color from, Color to, float amount) {
        var fromLab = Lab(from);
        return FromLab(fromLab + (Lab(to) - fromLab) * amount);
    }

    /// <summary>The text color if it shows on this background, otherwise white or black, whichever does</summary>
    private static Color TextOn(Color background) {
        var light = IsLight(background);
        if (IsLight(TextColor) != light)
            return TextColor;

        return light ? Color.Black : Color.White;
    }

    /// <summary>
    /// A font of the player's system in a family, at a size, or a font of the client's own if the family is empty or
    /// not installed
    /// </summary>
    private static Font LoadFont(string family, bool bold, int size, FontResource fallback) {
        if (family == string.Empty)
            return new VectorFont(fallback, size);

        if (!SystemFonts.TryGetValue((family, bold, size), out var font)) {
            var fontManager = IoCManager.Resolve<ISystemFontManager>();
            var weight = bold ? (int)FontWeight.Bold : (int)FontWeight.Regular;

            ISystemFontFace? best = null;
            if (fontManager.IsSupported) {
                foreach (var face in fontManager.SystemFontFaces) {
                    if (!face.FamilyName.Equals(family, StringComparison.OrdinalIgnoreCase) || face.Slant != FontSlant.Normal)
                        continue;

                    // The face nearest the weight, and of normal width
                    if (best == null || Math.Abs((int)face.Weight - weight) < Math.Abs((int)best.Weight - weight) ||
                        ((int)face.Weight == (int)best.Weight && face.Width == FontWidth.Normal))
                        best = face;
                }
            }

            font = best?.Load(size);
            SystemFonts[(family, bold, size)] = font;
        }

        return font ?? new VectorFont(fallback, size);
    }

    /// <summary>
    /// A checkbox or radio button's texture in the theme's colors: its box, border and mark (a tick or a dot). Edges that
    /// blend two colors blend the new ones.
    /// </summary>
    private static Texture Recolor(string path) {
        // The mark is in the checked color, or in the links' if that hardly shows in the box
        var markColor = Math.Abs(Lab(CheckedColor).X - Lab(InputColor).X) < 0.3f ? LinkColor : CheckedColor;
        var key = (path, InputColor, SubtextColor, markColor);
        if (RecoloredTextures.TryGetValue(key, out var texture))
            return texture;

        // Each old color and its new one, with alpha multiplied in so that an edge fading out is a blend with none
        (Vector4 From, Vector4 To)[] palette = [
            (Premultiplied(Color.Transparent), Premultiplied(Color.Transparent)),
            (Premultiplied(TextureBoxColor), Premultiplied(InputColor)),
            (Premultiplied(TextureBorderColor), Premultiplied(SubtextColor)),
            (Premultiplied(TextureMarkColor), Premultiplied(markColor))
        ];

        using var stream = IoCManager.Resolve<IResourceManager>().ContentFileRead(new ResPath(path));
        using var image = Image.Load<Rgba32>(stream);
        foreach (ref var pixel in image.GetPixelSpan()) {
            var color = Premultiplied(new Color(pixel.R, pixel.G, pixel.B, pixel.A));

            // The blend of two of the old colors nearest the pixel, made of the new ones
            var best = (Error: float.MaxValue, Color: color);
            for (var i = 0; i < palette.Length; i++) {
                for (var j = i; j < palette.Length; j++) {
                    var along = palette[j].From - palette[i].From;
                    var amount = (along == Vector4.Zero)
                        ? 0f
                        : Math.Clamp(Vector4.Dot(color - palette[i].From, along) / along.LengthSquared(), 0f, 1f);
                    var error = (palette[i].From + along * amount - color).LengthSquared();
                    if (error < best.Error)
                        best = (error, Vector4.Lerp(palette[i].To, palette[j].To, amount));
                }
            }

            var alpha = best.Color.W;
            pixel = (alpha <= 0f)
                ? new Rgba32(0, 0, 0, 0)
                : new Rgba32(best.Color.X / alpha, best.Color.Y / alpha, best.Color.Z / alpha, alpha);
        }

        texture = IoCManager.Resolve<IClyde>().LoadTextureFromImage(image, path);
        RecoloredTextures[key] = texture;
        return texture;
    }

    private static Vector4 Premultiplied(Color color) => new(color.R * color.A, color.G * color.A, color.B * color.A, color.A);

    public static StyleRule[] MakeRules() {
        var res = IoCManager.Resolve<IResourceCache>();
        Texture Tex(string path) => res.GetResource<TextureResource>(path).Texture;

        var notoSans = res.GetResource<FontResource>("/Fonts/NotoSans-Regular.ttf");
        var notoSansBold = res.GetResource<FontResource>("/Fonts/NotoSans-Bold.ttf");
        var boxfont = res.GetResource<FontResource>("/Fonts/Boxfont-round/Boxfont Round.ttf");
        var font9 = LoadFont(Settings.Font, false, 9, notoSans);
        var font10 = LoadFont(Settings.Font, false, 10, notoSans);
        var boldFont10 = LoadFont(Settings.Font, true, 10, notoSansBold);
        var headingFont = LoadFont(Settings.TitleFont, true, 11, boxfont);
        var titleFont = LoadFont(Settings.TitleFont, true, 18, boxfont);

        var textureClose = Tex("/Textures/Interface/cross.svg.png");

        var scrollBar = new StyleBoxFlat(BorderColor) { ContentMarginLeftOverride = 8, ContentMarginTopOverride = 8 };
        var scrollBarHover = new StyleBoxFlat(ScrollBarHoverColor) { ContentMarginLeftOverride = 8, ContentMarginTopOverride = 8 };
        var scrollBarGrabbed = new StyleBoxFlat(ScrollBarGrabbedColor) { ContentMarginLeftOverride = 8, ContentMarginTopOverride = 8 };

        var rules = new List<StyleRule> {
            Element<WindowRoot>()
                .Prop(UIRoot.StylePropBackground, PaneColor),

            Element<PanelContainer>().Class("MapBackground")
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat(Color.Black)),

            Element<PanelContainer>().Class("ContextMenuBackground")
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat {
                    BackgroundColor = PanelColor,
                    BorderColor = BorderColor,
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
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat(PanelColor) { Padding = new Thickness(1, 1) }),
            Element().Class(DefaultWindow.StyleClassWindowTitle)
                .Prop(Label.StylePropertyFontColor, HeadingColor)
                .Prop(Label.StylePropertyFont, headingFont),
            Element().Class(DefaultWindow.StyleClassWindowCloseButton)
                .Prop(TextureButton.StylePropertyTexture, textureClose)
                .Prop(Control.StylePropertyModulateSelf, CloseColor),
            Element().Class(DefaultWindow.StyleClassWindowCloseButton).Pseudo(TextureButton.StylePseudoClassHover)
                .Prop(Control.StylePropertyModulateSelf, CloseHoverColor),

            // A verb menu's heading
            Element<TextureRect>().Class(StyleClassMenuArrow)
                .Prop(TextureRect.StylePropertyTexture, Tex("/Textures/Interface/Nanotrasen/arrow.png"))
                .Prop(Control.StylePropertyModulateSelf, HeadingColor),

            // Text on the DMF's controls, and the icons with it
            Element<Label>().Class(ControlButton.StyleClassDMFButton)
                .Prop(Label.StylePropertyAlignMode, Label.AlignMode.Center)
                .Prop(Label.StylePropertyFont, font10)
                .Prop(Label.StylePropertyFontColor, LinkColor),
            Element<Label>().Class(ControlButton.StyleClassDMFButton).Class(StyleClassFilledLabel)
                .Prop(Label.StylePropertyFont, boldFont10)
                .Prop(Label.StylePropertyFontColor, ButtonTextColor),
            Element<Label>().Class(ControlButton.StyleClassDMFButton).Class(StyleClassCheckedLabel)
                .Prop(Label.StylePropertyFontColor, CheckedTextColor),
            Element<Label>().Class(ControlButton.StyleClassDMFButton).Class(ControlButton.StyleClassDMFCheckBox)
                .Prop(Label.StylePropertyAlignMode, Label.AlignMode.Left)
                .Prop(Label.StylePropertyFontColor, TextColor),
            Element<TextureRect>().Class(StyleClassButtonIcon)
                .Prop(Control.StylePropertyModulateSelf, LinkColor),
            Element<TextureRect>().Class(StyleClassButtonIcon).Class(StyleClassFilledLabel)
                .Prop(Control.StylePropertyModulateSelf, ButtonTextColor),
            Element<TextureRect>().Class(StyleClassButtonIcon).Class(StyleClassCheckedLabel)
                .Prop(Control.StylePropertyModulateSelf, CheckedTextColor),
            // The label of RT's own buttons, such as a verb's
            Child().Parent(Element<Button>()).Child(Element<Label>())
                .Prop(Label.StylePropertyFontColor, LinkColor),
            Child().Parent(Element<Button>().Pseudo(ContainerButton.StylePseudoClassPressed)).Child(Element<Label>())
                .Prop(Label.StylePropertyFontColor, CheckedTextColor),
            Element<Label>().Class(VerbPanel.StyleClassDMFVerb)
                .Prop(Label.StylePropertyFont, font10),
            Element<RichTextLabel>().Class(StatPanel.StyleClassDMFStat)
                .Prop(Label.StylePropertyFont, font10),
            Element<Label>().Class(DreamStylesheet.StyleClassStatusBar)
                .Prop(Label.StylePropertyFont, font9)
                .Prop(Label.StylePropertyFontColor, SubtextColor),
            Element<Label>().Class(StyleClassButtonText)
                .Prop(Label.StylePropertyFontColor, LinkColor),
            Element<Label>().Class(StyleClassButtonText).Class(StyleClassCheckedLabel)
                .Prop(Label.StylePropertyFontColor, CheckedTextColor),
            Element<Label>().Class(StyleClassButtonCount)
                .Prop(Label.StylePropertyFont, font9)
                .Prop(Label.StylePropertyFontColor, SubtextColor),
            Element<Label>().Class(StyleClassButtonCount).Class(StyleClassCheckedLabel)
                .Prop(Label.StylePropertyFontColor, CheckedSubtextColor),
            Element<Label>().Class(ConnectionStatus.StyleClassConnectionText)
                .Prop(Label.StylePropertyFont, font9)
                .Prop(Label.StylePropertyFontColor, SubtextColor),

            // Checkboxes and radio buttons
            Element<TextureRect>().Class(CheckBox.StyleClassCheckBox)
                .Prop(TextureRect.StylePropertyTexture, Recolor("/Textures/Interface/Nanotrasen/checkbox.png")),
            Element<TextureRect>().Class(CheckBox.StyleClassCheckBox, CheckBox.StyleClassCheckBoxChecked)
                .Prop(TextureRect.StylePropertyTexture, Recolor("/Textures/Interface/Nanotrasen/checkbox_checked.png")),
            Element<TextureRect>().Class(CheckBox.StyleClassCheckBox, StyleClassRadio)
                .Prop(TextureRect.StylePropertyTexture, Recolor("/Textures/Interface/Nanotrasen/radio.png")),
            Element<TextureRect>().Class(CheckBox.StyleClassCheckBox, CheckBox.StyleClassCheckBoxChecked, StyleClassRadio)
                .Prop(TextureRect.StylePropertyTexture, Recolor("/Textures/Interface/Nanotrasen/radio_checked.png")),

            Element<LineEdit>()
                .Prop(LineEdit.StylePropertyStyleBox, new StyleBoxFlat {
                    BackgroundColor = InputColor,
                    BorderColor = BorderColor,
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
                    BackgroundColor = InputColor,
                    BorderColor = BorderColor,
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

            // An info control's tabs: the one on top is joined to the panel, and the others are only their names
            Element<TabContainer>()
                .Prop(TabContainer.StylePropertyPanelStyleBox, new StyleBoxChamfer {
                    BackgroundColor = PanelColor,
                    BorderColor = BorderColor,
                    BorderThickness = 1,
                    CutCorners = Cut(StyleBoxChamfer.Corners.BottomLeft),
                    ChamferSize = LargeChamfer,
                    ContentMarginTopOverride = 8,
                    ContentMarginBottomOverride = 8,
                    ContentMarginLeftOverride = 4,
                    ContentMarginRightOverride = 4
                })
                .Prop(TabContainer.StylePropertyTabStyleBox, new StyleBoxChamfer {
                    BackgroundColor = PanelColor,
                    BorderColor = BorderColor,
                    BorderThickness = 1,
                    OpenBottom = true,
                    CutCorners = Cut(StyleBoxChamfer.Corners.TopRight),
                    ChamferSize = SmallChamfer,
                    ContentMarginLeftOverride = 12,
                    ContentMarginRightOverride = 12,
                    ContentMarginTopOverride = 5,
                    ContentMarginBottomOverride = 5
                })
                .Prop(TabContainer.StylePropertyTabStyleBoxInactive, new StyleBoxEmpty {
                    ContentMarginLeftOverride = 12,
                    ContentMarginRightOverride = 12,
                    ContentMarginTopOverride = 5,
                    ContentMarginBottomOverride = 5
                })
                .Prop(TabContainer.stylePropertyTabFontColor, HeadingColor)
                .Prop(TabContainer.StylePropertyTabFontColorInactive, SubtextColor)
                .Prop("font", headingFont),

            Element<ProgressBar>()
                .Prop(ProgressBar.StylePropertyBackground, new StyleBoxFlat {
                    BackgroundColor = InputColor, BorderColor = BorderColor, BorderThickness = new Thickness(1)
                })
                .Prop(ProgressBar.StylePropertyForeground, new StyleBoxFlat(CheckedColor)),

            Element<Slider>()
                .Prop(Slider.StylePropertyBackground, new StyleBoxTrack {
                    BackgroundColor = InputColor, BorderColor = BorderColor, BorderThickness = 1
                })
                .Prop(Slider.StylePropertyForeground, new StyleBoxEmpty())
                .Prop(Slider.StylePropertyFill, new StyleBoxTrack { BackgroundColor = CheckedColor })
                .Prop(Slider.StylePropertyGrabber, new StyleBoxFlat {
                    BackgroundColor = CheckedColor,
                    BorderColor = PanelColor, // Sets it apart from the fill
                    BorderThickness = new Thickness(1),
                    ContentMarginLeftOverride = 5,
                    ContentMarginRightOverride = 5
                }),

            // The DMF's menu bar
            Element<MenuBar>()
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat {
                    BackgroundColor = PanelColor,
                    BorderColor = BorderColor,
                    BorderThickness = new Thickness(0, 0, 0, 1)
                }),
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
                    BackgroundColor = HoverColor,
                    ContentMarginLeftOverride = 6, ContentMarginRightOverride = 6,
                    ContentMarginTopOverride = 2, ContentMarginBottomOverride = 2
                }),

            // Labels a skin dresses as parts of its panes: a box, its name in the top of it, and a line under that
            Element<PanelContainer>().Class(StyleClassHeading)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxEmpty {
                    ContentMarginLeftOverride = 12,
                    ContentMarginRightOverride = 12
                }),
            Child().Parent(Element<PanelContainer>().Class(StyleClassHeading)).Child(Element<Label>())
                .Prop(Label.StylePropertyFont, headingFont)
                .Prop(Label.StylePropertyFontColor, HeadingColor),
            Element<Label>().Class(StyleClassHeading)
                .Prop(Label.StylePropertyFont, headingFont)
                .Prop(Label.StylePropertyFontColor, HeadingColor),
            Element<PanelContainer>().Class(StyleClassPanel)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxChamfer {
                    BackgroundColor = PanelColor,
                    BorderColor = BorderColor,
                    BorderThickness = 1,
                    CutCorners = Cut(StyleBoxChamfer.Corners.BottomLeft),
                    ChamferSize = LargeChamfer
                }),
            // One around a control that has square corners itself, such as a browser
            Element<PanelContainer>().Class(StyleClassPanel).Class(StyleClassOpenBoth)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat {
                    BackgroundColor = PanelColor,
                    BorderColor = BorderColor,
                    BorderThickness = new Thickness(1)
                }),
            Element<PanelContainer>().Class(StyleClassPane)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat(PaneColor)),
            Element<PanelContainer>().Class(StyleClassDivider)
                .Prop(PanelContainer.StylePropertyPanel, new StyleBoxFlat(BorderColor)),
            Child().Parent(Element<PanelContainer>().Class(StyleClassTitle)).Child(Element<Label>())
                .Prop(Label.StylePropertyFont, titleFont)
                .Prop(Label.StylePropertyFontColor, TitleColor),
            Child().Parent(Element<PanelContainer>().Class(StyleClassSubtext)).Child(Element<Label>())
                .Prop(Label.StylePropertyFont, font9)
                .Prop(Label.StylePropertyFontColor, SubtextColor),
            Element<Label>().Class(StyleClassSubtext)
                .Prop(Label.StylePropertyFont, font9)
                .Prop(Label.StylePropertyFontColor, SubtextColor),
            Element<RichTextLabel>().Class(StyleClassStatName)
                .Prop(Label.StylePropertyFont, font10)
        };

        AddButtonRules(rules);
        return rules.ToArray();
    }

    /// <summary>The corners to cut, unless the theme's are square</summary>
    private static StyleBoxChamfer.Corners Cut(StyleBoxChamfer.Corners corners) {
        return Settings.SquareCorners ? StyleBoxChamfer.Corners.None : corners;
    }

    /// <summary>
    /// Buttons of every kind, in every shape and state. Whatever the kind, one that's pressed or checked is filled.
    /// </summary>
    private static void AddButtonRules(List<StyleRule> rules) {
        // OpenLeft and the like are for buttons side by side, which only have corners cut at the ends of the row
        (string? Class, StyleBoxChamfer.Corners Corners)[] shapes = [
            (null, StyleBoxChamfer.Corners.Diagonal),
            (StyleClassOpenRight, StyleBoxChamfer.Corners.BottomLeft),
            (StyleClassOpenLeft, StyleBoxChamfer.Corners.TopRight),
            (StyleClassOpenBoth, StyleBoxChamfer.Corners.None)
        ];

        (string? Class, Color Color, Color Hover, Color Border)[] kinds = [
            (null, PanelColor, HoverColor, BorderColor),
            (StyleClassField, InputColor, HoverColor, BorderColor),
            (StyleClassPrimary, ButtonColor, ButtonHoverColor, Color.Transparent),
            (StyleClassDanger, DangerColor, DangerHoverColor, Color.Transparent),
            (StyleClassRow, Color.Transparent, HoverColor, Color.Transparent)
        ];

        foreach (var kind in kinds) {
            foreach (var shape in shapes) {
                var classes = new List<string> { ContainerButton.StyleClassButton };
                if (kind.Class != null)
                    classes.Add(kind.Class);
                if (shape.Class != null)
                    classes.Add(shape.Class);

                AddState(ContainerButton.StylePseudoClassNormal, kind.Color, kind.Border);
                AddState(ContainerButton.StylePseudoClassHover, kind.Hover, kind.Border);
                AddState(ContainerButton.StylePseudoClassPressed, CheckedColor, Color.Transparent);
                AddState(ContainerButton.StylePseudoClassDisabled, PaneColor, kind.Border);
                continue;

                void AddState(string pseudo, Color color, Color border) {
                    rules.Add(Element<ContainerButton>().Class(classes.ToArray()).Pseudo(pseudo)
                        .Prop(ContainerButton.StylePropertyStyleBox, new StyleBoxChamfer {
                            BackgroundColor = color,
                            BorderColor = border,
                            BorderThickness = (border == Color.Transparent) ? 0 : 1,
                            CutCorners = (kind.Class == StyleClassRow) ? StyleBoxChamfer.Corners.None : Cut(shape.Corners),
                            ChamferSize = SmallChamfer,
                            ContentMarginLeftOverride = 8,
                            ContentMarginRightOverride = 8,
                            ContentMarginTopOverride = 2,
                            ContentMarginBottomOverride = 2
                        }));
                }
            }
        }

        rules.Add(Child().Parent(Element<ContainerButton>().Pseudo(ContainerButton.StylePseudoClassDisabled))
            .Child(Element<Label>())
            .Prop(Label.StylePropertyFontColor, SubtextColor));
    }
}
