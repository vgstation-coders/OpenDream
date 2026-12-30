using System.Diagnostics.CodeAnalysis;
using System.Linq;
using OpenDreamClient.Interface.Controls.UI;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;

namespace OpenDreamClient.Interface.Controls;

internal sealed class ControlChild(ControlDescriptor controlDescriptor, ControlWindow window) : InterfaceControl(controlDescriptor, window) {
    private ControlDescriptorChild ChildDescriptor => (ControlDescriptorChild)ElementDescriptor;

    private Splitter _splitter = default!;
    private PaneStack _stack = default!;

    /// <summary>The ids of the panes it shows: its <c>panes</c> if it has any, or else its left and right</summary>
    private IEnumerable<string> PaneIds {
        get {
            var stacked = StackedPaneIds;
            return (stacked.Length > 0) ? stacked : [ChildDescriptor.Left.Value, ChildDescriptor.Right.Value];
        }
    }

    private string[] StackedPaneIds =>
        ChildDescriptor.Panes.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Whether it keeps the shape of the map in its pane (fit-map)</summary>
    public bool FitsMap => ChildDescriptor.FitMap.Value;

    /// <summary>
    /// The size of the view of the map in its panes, whose shape it keeps if it <see cref="FitsMap"/>.
    /// Null if neither pane has a map.
    /// </summary>
    public Vector2i? MapViewSize {
        get {
            foreach (var paneId in PaneIds) {
                if (!InterfaceManager.Windows.TryGetValue(paneId, out var pane))
                    continue;

                foreach (var control in pane.ChildControls) {
                    if (control is ControlMap { Viewport.ViewportSize: { X: > 0, Y: > 0 } size })
                        return size;
                }
            }

            return null;
        }
    }

    protected override Control CreateUIElement() {
        _splitter = new Splitter();

        // Keep the descriptor in step with the user's dragging, or the next winset to this element
        // (a background-color change, say) would snap the splitter back to where the DMF put it
        _splitter.OnSplitterMoved += percentage => ChildDescriptor.Splitter = new DMFPropertyNum(percentage * 100f);
        _splitter.OnDragFinished += () => InterfaceManager.SaveParams(this);

        // A pane's weight is the pane's own, so a player's sizing follows it to wherever the skin puts it
        _stack = new PaneStack();
        _stack.OnDragFinished += (first, second) => {
            if (first is ControlWindow firstWindow)
                InterfaceManager.SaveParams(firstWindow);
            if (second is ControlWindow secondWindow)
                InterfaceManager.SaveParams(secondWindow);
        };

        // Shows one or the other, as the CHILD has "panes" or not
        var host = new Control();
        host.AddChild(_splitter);
        host.AddChild(_stack);
        return host;
    }

    protected override void UpdateElementDescriptor() {
        base.UpdateElementDescriptor();

        // TODO: BYOND disables everything in the panes too
        _splitter.Disabled = ChildDescriptor.IsDisabled.Value;

        var stacked = StackedPaneIds;
        _stack.Visible = stacked.Length > 0;
        _splitter.Visible = stacked.Length == 0;
        if (stacked.Length > 0) {
            _splitter.Left = null;
            _splitter.Right = null;

            var panes = new List<PaneStack.IPane>(stacked.Length);
            foreach (var paneId in stacked) {
                if (InterfaceManager.Windows.TryGetValue(paneId, out var pane))
                    panes.Add(pane);
            }

            _stack.Vertical = ChildDescriptor.IsVert.Value;
            _stack.Draggable = ChildDescriptor.ShowSplitter.Value && !ChildDescriptor.IsDisabled.Value;
            _stack.HandleColor = DreamStylesheet.IsNanotrasen ? NanotrasenStylesheet.LinkColor : Color.Gray;
            _stack.SetPanes(panes);
            ReleaseFromOtherChildren(stacked);
            return;
        }

        _stack.SetPanes([]);
        ReleaseFromOtherChildren([ChildDescriptor.Left.Value, ChildDescriptor.Right.Value]);

        var newLeftElement = InterfaceManager.Windows.TryGetValue(ChildDescriptor.Left.Value, out var leftWindow)
            ? leftWindow.UIElement
            : null;
        var newRightElement = InterfaceManager.Windows.TryGetValue(ChildDescriptor.Right.Value, out var rightWindow)
            ? rightWindow.UIElement
            : null;

        _splitter.Left = newLeftElement;
        _splitter.Right = newRightElement;
        _splitter.ShowSplitter = ChildDescriptor.ShowSplitter.Value;
        _splitter.Vertical = ChildDescriptor.IsVert.Value;
        _splitter.SplitterPercentage = ChildDescriptor.Splitter.Value / 100f;
        _splitter.Lock = ChildDescriptor.Lock.Value.ToLowerInvariant() switch {
            "left" or "top" => Splitter.LockMode.Left,
            "right" or "bottom" => Splitter.LockMode.Right,
            _ => Splitter.LockMode.None
        };
        _splitter.DragStyleBoxOverride = new StyleBoxColoredTexture {
            BackgroundColor = (ChildDescriptor.BackgroundColor.Value != Color.Transparent)
                ? ChildDescriptor.BackgroundColor.Value
                : DreamStylesheet.DefaultBackgroundColor,
            Texture = IoCManager.Resolve<IResourceCache>().GetResource<TextureResource>("/Textures/Interface/SplitterBorder.png"),
            PatchMarginTop = 1,
            PatchMarginLeft = 1,
            PatchMarginRight = 1,
            PatchMarginBottom = 1
        };
    }

    /// <summary>
    /// Takes the panes it shows out of every other CHILD's left, right and panes. Their UI has already let go of them;
    /// still naming them, the next change to one of those CHILDs, even to its visibility, would take them back.
    /// </summary>
    private void ReleaseFromOtherChildren(IReadOnlyCollection<string> paneIds) {
        var shown = paneIds.Where(id => id != string.Empty).ToHashSet();
        if (shown.Count == 0)
            return;

        foreach (var window in InterfaceManager.Windows.Values) {
            foreach (var control in window.ChildControls) {
                if (control != this && control is ControlChild other)
                    other.Forget(shown);
            }
        }
    }

    private void Forget(HashSet<string> paneIds) {
        if (paneIds.Contains(ChildDescriptor.Left.Value))
            ChildDescriptor.Left = new DMFPropertyString(string.Empty);
        if (paneIds.Contains(ChildDescriptor.Right.Value))
            ChildDescriptor.Right = new DMFPropertyString(string.Empty);

        var stacked = StackedPaneIds;
        if (stacked.Any(paneIds.Contains))
            ChildDescriptor.Panes = new DMFPropertyString(string.Join(",", stacked.Where(id => !paneIds.Contains(id))));
    }

    public override void Shutdown() {
        foreach (var paneId in PaneIds) {
            if (InterfaceManager.Windows.TryGetValue(paneId, out var pane))
                pane.Shutdown();
        }
    }

    public override bool TryGetProperty(string property, [NotNullWhen(true)] out IDMFProperty? value) {
        switch (property) {
            case "splitter":
                value = new DMFPropertyNum(_splitter.SplitterPercentage * 100);
                return true;
            default:
                return base.TryGetProperty(property, out value);
        }
    }
}
