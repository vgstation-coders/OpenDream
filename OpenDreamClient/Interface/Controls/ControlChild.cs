using System.Diagnostics.CodeAnalysis;
using OpenDreamClient.Interface.Controls.UI;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;

namespace OpenDreamClient.Interface.Controls;

internal sealed class ControlChild(ControlDescriptor controlDescriptor, ControlWindow window) : InterfaceControl(controlDescriptor, window) {
    private ControlDescriptorChild ChildDescriptor => (ControlDescriptorChild)ElementDescriptor;

    private Splitter _splitter = default!;

    /// <summary>Whether it keeps the shape of the map in its pane (fit-map)</summary>
    public bool FitsMap => ChildDescriptor.FitMap.Value;

    /// <summary>
    /// The size of the view of the map in its panes, whose shape it keeps if it <see cref="FitsMap"/>.
    /// Null if neither pane has a map.
    /// </summary>
    public Vector2i? MapViewSize {
        get {
            foreach (var paneId in new[] { ChildDescriptor.Left.Value, ChildDescriptor.Right.Value }) {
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

        return _splitter;
    }

    protected override void UpdateElementDescriptor() {
        base.UpdateElementDescriptor();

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

    public override void Shutdown() {
        if (InterfaceManager.Windows.TryGetValue(ChildDescriptor.Left.Value, out var left))
            left.Shutdown();
        if (InterfaceManager.Windows.TryGetValue(ChildDescriptor.Right.Value, out var right))
            right.Shutdown();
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
