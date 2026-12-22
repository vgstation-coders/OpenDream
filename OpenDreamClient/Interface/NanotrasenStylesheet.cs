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
/// What a skin or player can change about the "nanotrasen" theme: the colors of buttons, checked buttons, panes, text and
/// titles, each Space Station 14's for <see cref="Color.Transparent"/>, and the system fonts for text and titles, each
/// Space Station 14's for "".
/// </summary>
public readonly record struct ThemeSettings(Color Button, Color Checked, Color Background, Color Text, Color Title,
    string Font, string TitleFont);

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
    private static readonly Color DefaultScrollBarHoverColor = Color.FromHex("#545562");
    private static readonly Color DefaultScrollBarGrabbedColor = Color.FromHex("#5d5e6e");
    private static readonly Color DefaultTextColor = Color.White;
    private static readonly Color DefaultTitleColor = Color.FromHex("#a88b5e");
    private static readonly Color DefaultSubtextColor = Color.FromHex("#a9a9a9");

    // The colors of the theme's textures, which are drawn in Space Station 14's
    private static readonly Color TextureBoxColor = Color.FromHex("#1d1d21");
    private static readonly Color TextureStripeColor = Color.FromHex("#1e1e22");
    private static readonly Color TextureStripeLightColor = Color.FromHex("#262626");

    /// <summary>Oklab lightness above which a color counts as light, and its shades go the other way</summary>
    private const float LightLightness = 0.6f;

    /// <summary>Space Station 14's look: every color and font as the theme starts</summary>
    public static readonly ThemeSettings DefaultSettings = new(Color.Transparent, Color.Transparent, Color.Transparent,
        Color.Transparent, Color.Transparent, "", "");

    /// <summary>The colors and fonts the theme has now</summary>
    public static ThemeSettings Settings { get; private set; } = DefaultSettings;

    // The colors a skin or player can change with the default window's theme-*-color attributes, and those worked out
    // from each, shifted from it as Space Station 14's are from its own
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
    public static Color ScrollBarHoverColor { get; private set; } = DefaultScrollBarHoverColor;
    public static Color ScrollBarGrabbedColor { get; private set; } = DefaultScrollBarGrabbedColor;

    /// <summary>Text on panes and panels</summary>
    public static Color TextColor { get; private set; } = DefaultTextColor;

    /// <summary>Titles, headings and the tab on top</summary>
    public static Color TitleColor { get; private set; } = DefaultTitleColor;

    /// <summary>Text that matters less: counts, hints, the tabs underneath</summary>
    public static Color SubtextColor { get; private set; } = DefaultSubtextColor;

    /// <summary>Text on buttons, and on buttons while pressed or checked: white on dark ones, black on light ones</summary>
    public static Color ButtonTextColor { get; private set; } = DefaultTextColor;
    public static Color CheckedTextColor { get; private set; } = DefaultTextColor;

    /// <summary>Text that matters less, such as a count, on buttons and on checked buttons</summary>
    public static Color ButtonSubtextColor { get; private set; } = DefaultSubtextColor;
    public static Color CheckedSubtextColor { get; private set; } = DefaultSubtextColor;

    public static readonly Color DangerColor = Color.FromHex("#9a181c");
    public static readonly Color DangerHoverColor = Color.FromHex("#b62124");
    public static readonly Color OutlineColor = Color.FromHex("#494949");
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

    /// <summary>
    /// Text on a button that holds more than a label, such as an entry of the verb menu, whose text the rules for a
    /// button's own label don't reach. With <see cref="StyleClassCheckedLabel"/> while the button is checked.
    /// </summary>
    public const string StyleClassButtonText = "NanotrasenButtonText";

    /// <summary>A count on such a button, with <see cref="StyleClassCheckedLabel"/> while the button is checked</summary>
    public const string StyleClassButtonCount = "NanotrasenButtonCount";

    /// <summary>A stat line's name, next to its value</summary>
    public const string StyleClassStatName = "DMFStatName";

    /// <summary>The label of a checked pushbox, which has the checked color behind it</summary>
    public const string StyleClassCheckedLabel = "NanotrasenChecked";

    private const float SmallChamfer = 7f;
    private const float LargeChamfer = 10f;

    /// <summary>Fonts loaded from the player's system, by family, boldness and size; null where it isn't installed</summary>
    private static readonly Dictionary<(string Family, bool Bold, int Size), Font?> SystemFonts = new();

    /// <summary>The theme's textures in its colors, by their path and those colors</summary>
    private static readonly Dictionary<(string Path, Color Box, Color Border, Color Mark, Color Stripe, Color StripeLight), Texture> RecoloredTextures = new();

    /// <summary>
    /// Changes the theme's colors and fonts. A color of <see cref="Color.Transparent"/> or a font of "" is
    /// Space Station 14's. The stylesheet has to be made again for them to show.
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

        static Color Pick(Color color, Color defaultColor) =>
            (color == Color.Transparent) ? defaultColor : color.WithAlpha(1f);

        ButtonColor = Pick(settings.Button, DefaultButtonColor);
        ButtonPressedColor = Pick(settings.Checked, DefaultButtonPressedColor);
        PaneColor = Pick(settings.Background, DefaultPaneColor);
        TextColor = Pick(settings.Text, DefaultTextColor);
        TitleColor = Pick(settings.Title, DefaultTitleColor);

        ButtonHoverColor = Shift(ButtonColor, DefaultButtonColor, DefaultButtonHoverColor);
        ButtonDisabledColor = Shift(ButtonColor, DefaultButtonColor, DefaultButtonDisabledColor);
        InputBorderColor = Shift(ButtonColor, DefaultButtonColor, DefaultInputBorderColor);
        GoodColor = Shift(ButtonPressedColor, DefaultButtonPressedColor, DefaultGoodColor);
        PanelColor = Shift(PaneColor, DefaultPaneColor, DefaultPanelColor);
        HeadingColor = Shift(PaneColor, DefaultPaneColor, DefaultHeadingColor);
        DividerColor = Shift(PaneColor, DefaultPaneColor, DefaultDividerColor);
        DarkColor = Shift(PaneColor, DefaultPaneColor, DefaultDarkColor);
        InputColor = Shift(PaneColor, DefaultPaneColor, DefaultInputColor);
        ScrollBarHoverColor = Shift(PaneColor, DefaultPaneColor, DefaultScrollBarHoverColor);
        ScrollBarGrabbedColor = Shift(PaneColor, DefaultPaneColor, DefaultScrollBarGrabbedColor);

        // Space Station 14's grey, or as far from the text toward the pane as it is from white toward its pane
        SubtextColor = (TextColor == DefaultTextColor && PaneColor == DefaultPaneColor)
            ? DefaultSubtextColor
            : Mix(TextColor, PaneColor, 0.4f);

        ButtonTextColor = TextOn(ButtonColor);
        CheckedTextColor = TextOn(ButtonPressedColor);
        ButtonSubtextColor = Mix(ButtonTextColor, ButtonColor, 0.3f);
        CheckedSubtextColor = Mix(CheckedTextColor, ButtonPressedColor, 0.3f);
        return true;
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
    /// From a light color it goes the other way in lightness: panels and headings lighter than the pane, dividers darker.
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
    /// One of the theme's textures, drawn in Space Station 14's colors, in the theme's own: its box, border and mark
    /// (a checkbox's tick, a radio button's dot) and its stripes. Edges that blend two colors blend the new ones.
    /// </summary>
    private static Texture Recolor(string path) {
        var box = Shift(PaneColor, DefaultPaneColor, TextureBoxColor);
        var stripe = Shift(PaneColor, DefaultPaneColor, TextureStripeColor);
        var stripeLight = Shift(PaneColor, DefaultPaneColor, TextureStripeLightColor);
        var key = (path, box, InputBorderColor, TitleColor, stripe, stripeLight);
        if (RecoloredTextures.TryGetValue(key, out var texture))
            return texture;

        // Each old color and its new one, with alpha multiplied in so that an edge fading out is a blend with none
        (Vector4 From, Vector4 To)[] palette = [
            (Premultiplied(Color.Transparent), Premultiplied(Color.Transparent)),
            (Premultiplied(TextureBoxColor), Premultiplied(box)),
            (Premultiplied(DefaultInputBorderColor), Premultiplied(InputBorderColor)),
            (Premultiplied(DefaultTitleColor), Premultiplied(TitleColor)),
            (Premultiplied(TextureStripeColor), Premultiplied(stripe)),
            (Premultiplied(TextureStripeLightColor), Premultiplied(stripeLight))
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

    /// <summary>A theme's texture, in the theme's colors if they aren't Space Station 14's</summary>
    private static Texture ThemeTexture(IResourceCache res, string path) {
        if (Settings.Button == Color.Transparent && Settings.Background == Color.Transparent && Settings.Title == Color.Transparent)
            return res.GetResource<TextureResource>(path).Texture;

        return Recolor(path);
    }

    public static StyleRule[] MakeRules() {
        var res = IoCManager.Resolve<IResourceCache>();
        Texture Tex(string path) => res.GetResource<TextureResource>(path).Texture;

        var notoSans = res.GetResource<FontResource>("/Fonts/NotoSans-Regular.ttf");
        var notoSansBold = res.GetResource<FontResource>("/Fonts/NotoSans-Bold.ttf");
        var boxfont = res.GetResource<FontResource>("/Fonts/Boxfont-round/Boxfont Round.ttf");
        var font9 = LoadFont(Settings.Font, false, 9, notoSans);
        var font10 = LoadFont(Settings.Font, false, 10, notoSans);
        var boldFont10 = LoadFont(Settings.Font, true, 10, notoSansBold);
        var titleFont = LoadFont(Settings.TitleFont, true, 13, boxfont);
        var bigTitleFont = LoadFont(Settings.TitleFont, true, 20, boxfont);

        var textureClose = Tex("/Textures/Interface/cross.svg.png");

        var scrollBar = new StyleBoxFlat(DividerColor) { ContentMarginLeftOverride = 8, ContentMarginTopOverride = 8 };
        var scrollBarHover = new StyleBoxFlat(ScrollBarHoverColor) { ContentMarginLeftOverride = 8, ContentMarginTopOverride = 8 };
        var scrollBarGrabbed = new StyleBoxFlat(ScrollBarGrabbedColor) { ContentMarginLeftOverride = 8, ContentMarginTopOverride = 8 };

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
                .Prop(Label.StylePropertyFontColor, TitleColor)
                .Prop(Label.StylePropertyFont, titleFont),
            Element().Class(DefaultWindow.StyleClassWindowCloseButton)
                .Prop(TextureButton.StylePropertyTexture, textureClose)
                .Prop(Control.StylePropertyModulateSelf, CloseColor),
            Element().Class(DefaultWindow.StyleClassWindowCloseButton).Pseudo(TextureButton.StylePseudoClassHover)
                .Prop(Control.StylePropertyModulateSelf, CloseHoverColor),

            // A verb menu's heading
            Element<TextureRect>().Class(StyleClassMenuIcon)
                .Prop(TextureRect.StylePropertyTexture, Tex("/Textures/Interface/Nanotrasen/menu.png"))
                .Prop(Control.StylePropertyModulateSelf, TitleColor),

            // Text on the DMF's controls
            Element<Label>().Class(ControlButton.StyleClassDMFButton)
                .Prop(Label.StylePropertyAlignMode, Label.AlignMode.Center)
                .Prop(Label.StylePropertyFont, font10)
                .Prop(Label.StylePropertyFontColor, ButtonTextColor),
            Element<Label>().Class(ControlButton.StyleClassDMFButton).Class(StyleClassCheckedLabel)
                .Prop(Label.StylePropertyFontColor, CheckedTextColor),
            Element<Label>().Class(ControlButton.StyleClassDMFButton).Class(ControlButton.StyleClassDMFCheckBox)
                .Prop(Label.StylePropertyAlignMode, Label.AlignMode.Left)
                .Prop(Label.StylePropertyFontColor, TextColor),
            // The label of RT's own buttons, such as a verb's
            Child().Parent(Element<Button>()).Child(Element<Label>())
                .Prop(Label.StylePropertyFontColor, ButtonTextColor),
            Child().Parent(Element<Button>().Pseudo(ContainerButton.StylePseudoClassPressed)).Child(Element<Label>())
                .Prop(Label.StylePropertyFontColor, CheckedTextColor),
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
            Element<Label>().Class(StyleClassButtonText)
                .Prop(Label.StylePropertyFontColor, ButtonTextColor),
            Element<Label>().Class(StyleClassButtonText).Class(StyleClassCheckedLabel)
                .Prop(Label.StylePropertyFontColor, CheckedTextColor),
            Element<Label>().Class(StyleClassButtonCount)
                .Prop(Label.StylePropertyFont, font9)
                .Prop(Label.StylePropertyFontColor, ButtonSubtextColor),
            Element<Label>().Class(StyleClassButtonCount).Class(StyleClassCheckedLabel)
                .Prop(Label.StylePropertyFontColor, CheckedSubtextColor),
            Element<Label>().Class(ConnectionStatus.StyleClassConnectionText)
                .Prop(Label.StylePropertyFont, font9)
                .Prop(Label.StylePropertyFontColor, SubtextColor),

            // Checkboxes and radio buttons
            Element<TextureRect>().Class(CheckBox.StyleClassCheckBox)
                .Prop(TextureRect.StylePropertyTexture, ThemeTexture(res, "/Textures/Interface/Nanotrasen/checkbox.png")),
            Element<TextureRect>().Class(CheckBox.StyleClassCheckBox, CheckBox.StyleClassCheckBoxChecked)
                .Prop(TextureRect.StylePropertyTexture, ThemeTexture(res, "/Textures/Interface/Nanotrasen/checkbox_checked.png")),
            Element<TextureRect>().Class(CheckBox.StyleClassCheckBox, StyleClassRadio)
                .Prop(TextureRect.StylePropertyTexture, ThemeTexture(res, "/Textures/Interface/Nanotrasen/radio.png")),
            Element<TextureRect>().Class(CheckBox.StyleClassCheckBox, CheckBox.StyleClassCheckBoxChecked, StyleClassRadio)
                .Prop(TextureRect.StylePropertyTexture, ThemeTexture(res, "/Textures/Interface/Nanotrasen/radio_checked.png")),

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
                .Prop(TabContainer.stylePropertyTabFontColor, TitleColor)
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
                .Prop(Label.StylePropertyFontColor, TitleColor),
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
                    Texture = ThemeTexture(res, "/Textures/Interface/Nanotrasen/stripes.png"),
                    Mode = StyleBoxTexture.StretchMode.Tile
                }),
            Child().Parent(Element<PanelContainer>().Class(StyleClassTitle)).Child(Element<Label>())
                .Prop(Label.StylePropertyFont, bigTitleFont)
                .Prop(Label.StylePropertyFontColor, TitleColor),
            Element<Label>().Class(StyleClassTitle)
                .Prop(Label.StylePropertyFont, titleFont)
                .Prop(Label.StylePropertyFontColor, TitleColor),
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
