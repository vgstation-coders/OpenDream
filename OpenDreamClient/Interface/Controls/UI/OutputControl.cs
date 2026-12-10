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

    // Frames left to keep scrolling to the end, since the scroll range only grows once new lines are laid out
    private int _scrollToEndFrames;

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

    public void AddMessage(FormattedMessage message) {
        var label = new RichTextLabel();

        label.SetMessage(message);
        _messageContainer.AddChild(label);
    }

    public void Clear() {
        _messageContainer.RemoveAllChildren();
    }

    /// <summary>
    /// Whether the newest line is in view
    /// </summary>
    public bool IsScrolledToEnd {
        get {
            var scrolled = _scrollContainer.GetScrollValue().Y;
            var end = _messageContainer.Height - _scrollContainer.Height;

            return _scrollToEndFrames > 0 || scrolled >= end - 4;
        }
    }

    /// <summary>
    /// Scrolls to the newest line
    /// </summary>
    public void ScrollToEnd() {
        _scrollToEndFrames = 2;
    }

    protected override void FrameUpdate(FrameEventArgs args) {
        base.FrameUpdate(args);

        if (_scrollToEndFrames <= 0)
            return;

        _scrollToEndFrames--;
        _scrollContainer.SetScrollValue(new Vector2(0, float.MaxValue));
    }
}
