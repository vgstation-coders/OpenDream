using System;
using System.Collections.Generic;
using JetBrains.Annotations;
using OpenDreamShared.Interface.DMF;
using Robust.Shared.Analyzers;
using Robust.Shared.Maths;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Value;

namespace OpenDreamShared.Interface.Descriptors;

[Virtual]
public partial class ControlDescriptor : ElementDescriptor {
    [DataField("pos")]
    public DMFPropertyPos Pos = new(0, 0);
    [DataField("size")]
    public DMFPropertySize Size = new(0, 0);
    [DataField("anchor1")]
    public DMFPropertyPos? Anchor1;
    [DataField("anchor2")]
    public DMFPropertyPos? Anchor2;

    [DataField("is-visible")]
    public DMFPropertyBool IsVisible = new(true);
    [DataField("is-transparent")]
    public DMFPropertyBool IsTransparent = new(false);
    [DataField("border")]
    public DMFPropertyString Border =  new("none");
    [DataField("flash")]
    public DMFPropertyNum Flash = new(0);
    [DataField("saved-params")]
    public DMFPropertyString SavedParams; //default varies
    [DataField("text-color")]
    public DMFPropertyColor TextColor = new(Color.Black);
    [DataField("background-color")]
    public DMFPropertyColor BackgroundColor = new(Color.Transparent);
    [DataField("is-default")]
    public DMFPropertyBool IsDefault = new(false);
    [DataField("is-disabled")]
    public DMFPropertyBool IsDisabled = new(false);
    [DataField("focus")]
    public DMFPropertyBool Focus = new(false);
    [DataField("drop-zone")]
    public DMFPropertyBool DropZone; //default varies
    [DataField("right-click")]
    public DMFPropertyBool RightClick = new(false);
    [DataField("font-family")]
    public DMFPropertyString FontFamily = new("");
    [DataField("font-size")]
    public DMFPropertyNum FontSize = new(0);
    [DataField("font-style")]
    public DMFPropertyString FontStyle = new("");
    [DataField("on-size")]
    public DMFPropertyString OnSize = new("");

    /// <summary>
    /// Not a BYOND attribute: style classes, separated by spaces, that the client's theme draws the control with.
    /// The "nanotrasen" theme draws a button as text in a border. Primary and Danger ones are filled, a Field is on the
    /// background of an input, and a Row is only text until the mouse is over it. OpenLeft, OpenRight and OpenBoth are
    /// for buttons side by side. Labels have Heading, Panel, Pane, Divider, Title and Subtext.
    /// </summary>
    [DataField("style-class")]
    public DMFPropertyString StyleClass = new("");
}

public sealed partial class WindowDescriptor : ControlDescriptor {
    [DataField("can-minimize")]
    public DMFPropertyBool CanMinimize = new(true);
    [DataField("can-resize")]
    public DMFPropertyBool CanResize = new(true);
    [DataField("is-minimized")]
    public DMFPropertyBool IsMinimized = new(false);
    [DataField("is-maximized")]
    public DMFPropertyBool IsMaximized = new(false);
    [DataField("alpha")]
    public DMFPropertyNum Alpha = new(255);
    [DataField("statusbar")]
    public DMFPropertyBool StatusBar = new(true);
    [DataField("transparent-color")]
    public DMFPropertyColor TransparentColor = new(Color.Transparent);
    [DataField("can-close")]
    public DMFPropertyBool CanClose = new(true);
    [DataField("title")]
    public DMFPropertyString Title = new("");
    [DataField("titlebar")]
    public DMFPropertyBool TitleBar = new(true);
    [DataField("icon")]
    public DMFPropertyString Icon = new("");
    [DataField("image")]
    public DMFPropertyString Image = new("");
    [DataField("image-mode")]
    public DMFPropertyString ImageMode = new("stretch");
    [DataField("keep-aspect")]
    public DMFPropertyBool KeepAspect = new(false);
    [DataField("macro")]
    public DMFPropertyString Macro = new("");
    [DataField("menu")]
    public DMFPropertyString Menu = new("");
    [DataField("on-close")]
    public DMFPropertyString OnClose = new("");
    [DataField("can-scroll")]
    public DMFPropertyString CanScroll = new("none");
    [DataField("is-pane")]
    public DMFPropertyBool IsPane = new(false);
    [DataField("on-status")]
    public DMFPropertyString OnStatus = new("");

    /// <summary>
    /// Not a BYOND attribute: the look of the whole client, read from the default window.
    /// "nanotrasen" is a flat theme, in Space Station 14's dark colors until the theme-* attributes below change them.
    /// Anything else is the default, BYOND-like look.
    /// </summary>
    [DataField("theme")]
    public DMFPropertyString Theme = new("");

    /// <summary>
    /// Not BYOND attributes: colors for the "nanotrasen" theme, read from the default window, in place of Space Station 14's.
    /// The color of filled buttons, of buttons while pressed or checked (and the fill of bars), of the page behind
    /// everything, and of the boxes on it and the lines around them. Shades for hover, inputs and the like are worked out
    /// from them. "none" is Space Station 14's color, or for the boxes and lines, one that goes with the page.
    /// </summary>
    [DataField("theme-button-color")]
    public DMFPropertyColor ThemeButtonColor = new(Color.Transparent);
    [DataField("theme-checked-color")]
    public DMFPropertyColor ThemeCheckedColor = new(Color.Transparent);
    [DataField("theme-background-color")]
    public DMFPropertyColor ThemeBackgroundColor = new(Color.Transparent);
    [DataField("theme-panel-color")]
    public DMFPropertyColor ThemePanelColor = new(Color.Transparent);
    [DataField("theme-border-color")]
    public DMFPropertyColor ThemeBorderColor = new(Color.Transparent);

    /// <summary>
    /// Not BYOND attributes: the color of text, of text that does something when clicked (buttons that aren't filled),
    /// of titles, and of headings and the tab on top. "none" for clickable text is the text's color, and for headings the
    /// titles'. Text on filled buttons is white or black, whichever reads on the button's color.
    /// </summary>
    [DataField("theme-text-color")]
    public DMFPropertyColor ThemeTextColor = new(Color.Transparent);
    [DataField("theme-title-color")]
    public DMFPropertyColor ThemeTitleColor = new(Color.Transparent);
    [DataField("theme-link-color")]
    public DMFPropertyColor ThemeLinkColor = new(Color.Transparent);
    [DataField("theme-heading-color")]
    public DMFPropertyColor ThemeHeadingColor = new(Color.Transparent);

    /// <summary>
    /// Not a BYOND attribute: "square" for square corners in the "nanotrasen" theme. Anything else cuts some of them off,
    /// as Space Station 14 does.
    /// </summary>
    [DataField("theme-corners")]
    public DMFPropertyString ThemeCorners = new("");

    /// <summary>
    /// Not BYOND attributes: the families of fonts installed on the player's system to use for text and for titles
    /// (in bold), such as "Arial" and "Tahoma". Space Station 14's are used where they're empty or not installed.
    /// </summary>
    [DataField("theme-font")]
    public DMFPropertyString ThemeFont = new("");
    [DataField("theme-title-font")]
    public DMFPropertyString ThemeTitleFont = new("");

    /// <summary>
    /// Not a BYOND attribute: for a pane in a CHILD's <c>panes</c>. 0 keeps the pane at its DMF height (or width, when
    /// the panes are side by side). Panes above 0 share the space the others leave, in proportion to their weights,
    /// and the player can drag between them to trade space, which changes their weights.
    /// </summary>
    [DataField("stack-weight")]
    public DMFPropertyNum StackWeight = new(0);

    public readonly List<ControlDescriptor> ControlDescriptors;

    public WindowDescriptor(string id, List<ControlDescriptor>? controlDescriptors = null) {
        ControlDescriptors = controlDescriptors ?? new();
        Id = new DMFPropertyString(id);
        Type = new DMFPropertyString("MAIN"); // Unset, winexists() said "" and winget(type) threw
    }

    [UsedImplicitly]
    public WindowDescriptor() {
        ControlDescriptors = new();
    }

    public override ControlDescriptor? CreateChildDescriptor(ISerializationManager serializationManager, MappingDataNode attributes) {
        if (!attributes.TryGet("type", out var elementType) || elementType is not ValueDataNode elementTypeValue)
            return null;

        // BYOND doesn't care about the case of a type, and a winset() commonly creates controls with "type=browser".
        // Store it upper-case so it matches the elements a DMF defines (winexists() returns it)
        var type = elementTypeValue.Value.ToUpperInvariant();
        attributes["type"] = new ValueDataNode(type);

        if (type == "MAIN") {
            attributes.Remove("id"); // Ignore the ID given to the MAIN element

            // Read the attributes into this descriptor
            serializationManager.Read(attributes, notNullableOverride: true, instanceProvider: () => this);
            return this;
        }

        Type? descriptorType = type switch {
            "MAP" => typeof(ControlDescriptorMap),
            "CHILD" => typeof(ControlDescriptorChild),
            "OUTPUT" => typeof(ControlDescriptorOutput),
            "INFO" => typeof(ControlDescriptorInfo),
            "INPUT" => typeof(ControlDescriptorInput),
            "BUTTON" => typeof(ControlDescriptorButton),
            "BROWSER" => typeof(ControlDescriptorBrowser),
            "LABEL" => typeof(ControlDescriptorLabel),
            "GRID" => typeof(ControlDescriptorGrid),
            "TAB" => typeof(ControlDescriptorTab),
            "BAR" => typeof(ControlDescriptorBar),
            _ => null
        };

        if (descriptorType == null)
            return null;

        if (descriptorType == typeof(ControlDescriptorChild)) {
            // CHILD's top/bottom attributes alias to left/right
            // Code is duplicated in InterfaceElement.PopulateElementDescriptor()
            // TODO: A bit hacky. Remove this (may be worth abandoning RT's serialization manager)
            if (attributes.TryGet("top", out var topValue))
                attributes["left"] = topValue;
            if (attributes.TryGet("bottom", out var bottomValue))
                attributes["right"] = bottomValue;
        }

        var child = (ControlDescriptor?)serializationManager.Read(descriptorType, attributes);
        if (child == null)
            return null;

        ControlDescriptors.Add(child);
        return child;
    }

    public override ElementDescriptor CreateCopy(ISerializationManager serializationManager, string id) {
        var copy = serializationManager.CreateCopy(this, notNullableOverride: true);

        copy._id = new DMFPropertyString(id);
        foreach(var child in this.ControlDescriptors)
            copy.ControlDescriptors.Add(serializationManager.CreateCopy(child, notNullableOverride: false));
        return copy;
    }

    public WindowDescriptor WithVisible(ISerializationManager serializationManager, bool visible) {
        WindowDescriptor copy = (WindowDescriptor)CreateCopy(serializationManager, Id.AsRaw());

        copy.IsVisible = new DMFPropertyBool(visible);
        return copy;
    }
}

public sealed partial class ControlDescriptorChild : ControlDescriptor {
    [DataField("lock")]
    public DMFPropertyString Lock = new("none");
    [DataField("is-vert")]
    public DMFPropertyBool IsVert = new(false);
    [DataField("splitter")]
    public DMFPropertyNum Splitter = new(50f);
    [DataField("show-splitter")]
    public DMFPropertyBool ShowSplitter = new(true);
    [DataField("left")]
    public DMFPropertyString Left = new("");
    [DataField("right")]
    public DMFPropertyString Right = new("");

    /// <summary>
    /// Not a BYOND attribute: for a CHILD showing the pane a map fills. The CHILD keeps the shape of the map's view,
    /// centred where its anchors put it, and the anchored controls whose edges meet it take the space it doesn't use.
    /// A wide window then has wider panes beside the map instead of black bars around it.
    /// </summary>
    [DataField("fit-map")]
    public DMFPropertyBool FitMap = new(false);

    /// <summary>
    /// Not a BYOND attribute: panes shown one after another, by their ids separated by commas, instead of
    /// <c>left</c> and <c>right</c>. They go top to bottom, or left to right if <c>is-vert</c> is true. Each pane's
    /// <c>stack-weight</c> says whether it keeps its size or shares the rest. With <c>show-splitter</c>, the player
    /// can drag the end of a sharing pane to give space to or take it from the next sharing one.
    /// A pane named here moves out of any other CHILD showing it, as with <c>left</c> and <c>right</c>.
    /// </summary>
    [DataField("panes")]
    public DMFPropertyString Panes = new("");
}

public sealed partial class ControlDescriptorInput : ControlDescriptor {
    [DataField("multi-line")]
    public DMFPropertyBool MultiLine = new(false);
    [DataField("is-password")]
    public DMFPropertyBool IsPassword = new(false);
    [DataField("no-command")]
    public DMFPropertyBool NoCommand = new(false);
    [DataField("text")]
    public DMFPropertyString Text = new("");
    [DataField("command")]
    public DMFPropertyString Command = new("");
}

public sealed partial class ControlDescriptorButton : ControlDescriptor {
    [DataField("is-flat")]
    public DMFPropertyBool IsFlat = new(false);
    [DataField("is-checked")]
    public DMFPropertyBool IsChecked = new(false);
    [DataField("group")]
    public DMFPropertyString Group = new("");
    [DataField("button-type")]
    public DMFPropertyString ButtonType = new("pushbutton");
    [DataField("text")]
    public DMFPropertyString Text = new("");
    [DataField("image")]
    public DMFPropertyString Image = new("");
    [DataField("command")]
    public DMFPropertyString Command = new("");

    /// <summary>
    /// Not a BYOND attribute: a client setting this checkbox shows and changes, instead of running a command.
    /// One of <c>view3d</c>, <c>light-shadows</c>, <c>weather-flashes</c> or <c>mute-unfocused</c>.
    /// </summary>
    [DataField("setting")]
    public DMFPropertyString Setting = new("");
}

public sealed partial class ControlDescriptorOutput : ControlDescriptor {
    [DataField("legacy-size")]
    public DMFPropertyBool LegacySize = new(false);
    [DataField("style")]
    public DMFPropertyString Style = new("");
    [DataField("max-lines")]
    public DMFPropertyNum MaxLines = new(1000);
    [DataField("link-color")]
    public DMFPropertyColor LinkColor = new(Color.Blue);
    [DataField("visited-color")]
    public DMFPropertyColor VisitedColor = new(Color.Purple);
    [DataField("image")]
    public DMFPropertyString Image = new("");
    [DataField("enable-http-images")]
    public DMFPropertyBool EnableHttpImages = new(false);
}

public sealed partial class ControlDescriptorInfo : ControlDescriptor {
    [DataField("multi-line")]
    public DMFPropertyBool MultiLine = new(true);
    [DataField("highlight-color")]
    public DMFPropertyColor HighlightColor = new(Color.Green);
    [DataField("tab-text-color")]
    public DMFPropertyColor TabTextColor = new(Color.Transparent);
    [DataField("tab-background-color")]
    public DMFPropertyColor TabBackgroundColor = new(Color.Transparent);
    [DataField("prefix-color")]
    public DMFPropertyColor PrefixColor = new(Color.Transparent);
    [DataField("suffix-color")]
    public DMFPropertyColor SuffixColor = new(Color.Transparent);
    [DataField("allow-html")]
    public DMFPropertyBool AllowHtml = new(true); // Supposedly false by default, but it isn't if you're not using BYOND's default skin
    [DataField("tab-font-family")]
    public DMFPropertyString TabFontFamily = new("");
    [DataField("tab-font-size")]
    public DMFPropertyNum TabFontSize = new(0);
    [DataField("tab-font-style")]
    public DMFPropertyString TabFontStyle = new("");
    [DataField("on-show")]
    public DMFPropertyString OnShowCommand = new("");
    [DataField("on-hide")]
    public DMFPropertyString OnHideCommand = new("");

    /// <summary>
    /// Not a BYOND attribute: whether this control shows the game's stat panels. Unset is yes for the default info
    /// control. An info control that isn't the default shows panels only if the skin sets this or show-verb-panels,
    /// which lets a skin show the stat panels in one place and the verb panels in another.
    /// </summary>
    [DataField("show-stat-panels")]
    public DMFPropertyBool? ShowStatPanels;

    /// <summary>
    /// Not a BYOND attribute: whether this control shows the verb panels, as <see cref="ShowStatPanels"/> does stat panels
    /// </summary>
    [DataField("show-verb-panels")]
    public DMFPropertyBool? ShowVerbPanels;

    /// <summary>
    /// Not a BYOND attribute: "tabs" (the default) shows one panel at a time under a row of tabs.
    /// "menu" shows one verb panel at a time under a heading that names it, which opens a menu of the others.
    /// Its verbs are in two columns in alphabetical order, whatever their case, and scroll. A menu has no stat panels.
    /// Set when the skin is loaded.
    /// </summary>
    [DataField("panel-style")]
    public DMFPropertyString PanelStyle = new("tabs");

    /// <summary>
    /// Not a BYOND attribute: panes to show as tabs among the stat panels, after the first one, by their ids
    /// separated by commas. A tab is named after its pane's title, and the game can show it by setting
    /// client.statpanel to that name, as it would a stat panel.
    /// It's highlighted while there's text in the pane that was output since the tab was last on top. A winset of the
    /// pane's flash flashes it until it's on top, or that many times if it already is.
    /// </summary>
    [DataField("pane-tabs")]
    public DMFPropertyString PaneTabs = new("");
}

public sealed partial class ControlDescriptorMap : ControlDescriptor {
    [DataField("view-size")]
    public DMFPropertyNum ViewSize = new(0);
    [DataField("style")]
    public DMFPropertyString Style = new("");
    [DataField("text-mode")]
    public DMFPropertyBool TextMode = new(false);
    [DataField("icon-size")]
    public DMFPropertyNum IconSize = new(0);
    [DataField("letterbox")]
    public DMFPropertyBool Letterbox = new(true);
    [DataField("zoom")]
    public DMFPropertyNum Zoom = new(0);
    [DataField("zoom-mode")]
    public DMFPropertyString ZoomMode = new("normal");
    [DataField("on-show")]
    public DMFPropertyString OnShowCommand = new("");
    [DataField("on-hide")]
    public DMFPropertyString OnHideCommand = new("");

}

public sealed partial class ControlDescriptorBrowser : ControlDescriptor {
    [DataField("show-history")]
    public DMFPropertyBool ShowHistory = new(false);
    [DataField("show-url")]
    public DMFPropertyBool ShowUrl = new(false);
    [DataField("use-title")]
    public DMFPropertyBool UseTitle = new(false);
    [DataField("auto-format")]
    public DMFPropertyBool AutoFormat = new(true);
    [DataField("on-show")]
    public DMFPropertyString OnShowCommand = new("");
    [DataField("on-hide")]
    public DMFPropertyString OnHideCommand = new("");
}

public sealed partial class ControlDescriptorLabel : ControlDescriptor {
    [DataField("text")]
    public DMFPropertyString Text = new("");
    [DataField("align")]
    public DMFPropertyString Align = new("center");
    [DataField("text-wrap")]
    public DMFPropertyBool TextWrap = new(false);
    [DataField("image")]
    public DMFPropertyString Image = new("");
    [DataField("image-mode")]
    public DMFPropertyString ImageMode = new("stretch");
    [DataField("keep-aspect")]
    public DMFPropertyBool KeepAspect = new(false);

    /// <summary>
    /// Not a BYOND attribute: the label shows the connection to the server in place of its text: a dot from green to red
    /// and the round trip in milliseconds, or "No response" when the server has sent nothing for a few seconds
    /// </summary>
    [DataField("show-connection")]
    public DMFPropertyBool ShowConnection = new(false);
}

public sealed partial class ControlDescriptorGrid : ControlDescriptor {
    [DataField("cells")]
    public DMFPropertySize Cells = new(0,0);
    [DataField("cell-span")]
    public DMFPropertySize CellSpan = new(1,1);
    [DataField("is-list")]
    public DMFPropertyBool IsList = new(false);
    [DataField("show-lines")]
    public DMFPropertyString ShowLines = new("both");
    [DataField("style")]
    public DMFPropertyString Style = new("");
    [DataField("highlight-color")]
    public DMFPropertyColor HighlightColor = new(Color.Green);
    [DataField("line-color")]
    public DMFPropertyColor LineColor = new("#c0c0c0");
    [DataField("link-color")]
    public DMFPropertyColor LinkColor = new(Color.Blue);
    [DataField("visited-color")]
    public DMFPropertyColor VisitedCOlor = new(Color.Purple);
    [DataField("current-cell")]
    public DMFPropertySize CurrentCell = new(0,0);
    [DataField("show-names")]
    public DMFPropertyBool ShowNames = new(true);
    [DataField("small-icons")]
    public DMFPropertyBool SmallIcons = new(false);
    [DataField("enable-http-images")]
    public DMFPropertyBool EnableHttpImages = new(false);
}

public sealed partial class ControlDescriptorTab : ControlDescriptor {
    [DataField("multi-line")]
    public DMFPropertyBool MultiLine = new(true);
    [DataField("current-tab")]
    public DMFPropertyString CurrentTab = new("");
    [DataField("on-tab")]
    public DMFPropertyString OnTab = new("");
    [DataField("tabs")]
    public DMFPropertyString Tabs = new("");
}


public sealed partial class ControlDescriptorBar : ControlDescriptor {
    [DataField("width")]
    public DMFPropertyNum Width = new(10); //width of the progress bar in pixels. In the default EAST dir, this is more accurately thought of as "height"
    [DataField("dir")]
    public DMFPropertyString Dir = new("east"); //valid values: north/east/south/west/clockwise/cw/counterclockwise/ccw
    [DataField("angle1")]
    public DMFPropertyNum Angle1 = new(0); //start angle
    [DataField("angle2")]
    public DMFPropertyNum Angle2 = new(180); //end angle
    [DataField("bar-color")]
    public DMFPropertyColor BarColor = new(Color.Transparent); //insanely, the default causes the bar not to render regardless of value
    [DataField("is-slider")]
    public DMFPropertyBool IsSlider = new(false);
    [DataField("value")]
    public DMFPropertyNum Value = new(0f); //position of the progress bar
    [DataField("on-change")]
    public DMFPropertyString OnChange = new("");

    /// <summary>
    /// Not a BYOND attribute: a client setting this slider shows and changes, from 0 to 100.
    /// <c>volume</c> is the client's master volume.
    /// </summary>
    [DataField("setting")]
    public DMFPropertyString Setting = new("");
}


