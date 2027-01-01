using OpenDreamClient.Interface.Html;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace OpenDreamClient.Interface.Controls.UI;

/// <summary>
/// Similar functionality to RobustToolbox's OutputPanel
/// Works with inline controls in the rich texts
/// </summary>
public sealed class OutputControl : Control {
    public StyleBox? StyleBoxOverride {
        get => _panelContainer.PanelOverride;
        set => _panelContainer.PanelOverride = value;
    }

    private readonly PanelContainer _panelContainer;
    private readonly ScrollContainer _scrollContainer;
    private readonly BoxContainer _messageContainer;

    // How far it could scroll, as of the last frame
    private float _scrollEnd;

    public OutputControl() {
        _panelContainer = new PanelContainer {
            HorizontalExpand = true,
            VerticalExpand = true,
            Children = {
                (_scrollContainer = new ScrollContainer {
                    HorizontalExpand = true,
                    VerticalExpand = true,
                    HScrollEnabled = false,
                    Children = {
                        (_messageContainer = new BoxContainer {
                            Orientation = BoxContainer.LayoutOrientation.Vertical
                        })
                    }
                })
            }
        };

        AddChild(_panelContainer);
    }

    /// <param name="linkClicked">Called with the address of a link in it that's clicked, or null if it has none</param>
    public void AddMessage(FormattedMessage message, Action<string>? linkClicked = null) {
        RichTextLabel label;
        if (linkClicked != null) {
            var linkLabel = new LinkLabel();
            linkLabel.LinkClicked += linkClicked;
            label = linkLabel;
        } else {
            label = new RichTextLabel();
        }

        label.SetMessage(message, HtmlParser.LabelTags);
        _messageContainer.AddChild(label);
    }

    public void Clear() {
        _messageContainer.RemoveAllChildren();
        _scrollContainer.SetScrollValue(Vector2.Zero);
        _scrollEnd = 0;
    }

    protected override void FrameUpdate(FrameEventArgs args) {
        base.FrameUpdate(args);

        var scrollEnd = Math.Max(0, _messageContainer.Height - _scrollContainer.Height);
        if (scrollEnd == _scrollEnd)
            return;

        // There are new lines, or its size changed. Keep the newest line in view, unless it was scrolled up to read something.
        if (_scrollContainer.VScrollTarget >= _scrollEnd - 4)
            _scrollContainer.SetScrollValue(new Vector2(0, scrollEnd));
        _scrollEnd = scrollEnd;
    }
}
