using OpenDreamClient.Interface.Controls.UI;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamClient.Interface.Html;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Utility;

namespace OpenDreamClient.Interface.Controls;

public sealed partial class ControlOutput(ControlDescriptor controlDescriptor, ControlWindow window) : InterfaceControl(controlDescriptor, window) {
    [Dependency] private IUriOpener _uriOpener = default!;
    [Dependency] private ILogManager _logManager = default!;

    private OutputControl _textBox = default!;
    private StyleSheet? _styleSheet;

    protected override Control CreateUIElement() {
        _textBox = new OutputControl();

        return _textBox;
    }

    protected override void UpdateElementDescriptor() {
        base.UpdateElementDescriptor();

        // With no color of its own, it's white, or the color of the theme's boxes
        var background = new StyleBoxFlat((ControlDescriptor.BackgroundColor.Value != Color.Transparent)
            ? ControlDescriptor.BackgroundColor.Value
            : DreamStylesheet.IsNanotrasen ? NanotrasenStylesheet.PanelColor : Color.White);

        if (DreamStylesheet.IsNanotrasen) // In line with the stat panels' text, for one that's a tab among them
            background.SetContentMarginOverride(StyleBox.Margin.Horizontal, 12);

        _textBox.StyleBoxOverride = background;
        _styleSheet = new StyleSheet(((ControlDescriptorOutput)ControlDescriptor).Style.Value);
    }

    public override void ApplyTheme() {
        if (ControlDescriptor.BackgroundColor.Value == Color.Transparent)
            UpdateElementDescriptor(); // Its background is the theme's
    }

    public override void Output(string value, string? data) {
        var msg = new FormattedMessage(2);

        msg.PushColor(DreamStylesheet.SkinTextColor(ControlDescriptor.TextColor.Value) ?? DreamStylesheet.DefaultTextColor);
        msg.PushTag(new MarkupNode("font", null, null)); // Use the default font and font size
        var hasLinks = HtmlParser.ParseForLabel(value.Replace("\t", "    "), msg, _styleSheet, ((ControlDescriptorOutput)ControlDescriptor).LinkColor.Value);
        msg.Pop();
        msg.Pop();

        _textBox.AddMessage(msg, hasLinks ? OpenLink : null);
        PaneTab.Showing(UIElement)?.MarkUnread();
    }

    /// <summary>
    /// Calls client.Topic() with a <c>?query</c> or <c>byond://?query</c> link, and opens a website in the player's browser.
    /// Other players can write these links, so nothing else is opened: no commands, files or programs, and no other servers.
    /// </summary>
    private void OpenLink(string href) {
        if (href.StartsWith('?'))
            href = $"byond://{href}";

        if (href.StartsWith("byond://?", StringComparison.OrdinalIgnoreCase)) {
            InterfaceManager.RunCommand(href);
            return;
        }

        try {
            var uri = new Uri(href);
            if (uri.Scheme is "http" or "https") {
                _uriOpener.OpenUri(uri);
                return;
            }
        } catch (Exception) {
            // Not an address
        }

        _logManager.GetSawmill("opendream.interface").Warning($"Ignoring a link to \"{href}\"");
    }

    /// <summary>
    /// Removes everything that was output
    /// </summary>
    public void Clear() {
        _textBox.Clear();
    }

    /// <inheritdoc cref="OutputControl.IsScrolledToEnd"/>
    public bool IsScrolledToEnd => _textBox.IsScrolledToEnd;

    /// <summary>
    /// Scrolls to the newest line
    /// </summary>
    public void ScrollToEnd() {
        _textBox.ScrollToEnd();
    }
}
