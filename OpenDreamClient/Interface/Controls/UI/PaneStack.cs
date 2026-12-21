using System.Linq;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Input;

namespace OpenDreamClient.Interface.Controls.UI;

/// <summary>
/// Panes one after another, top to bottom or left to right, for a CHILD's "panes" attribute. A pane with no weight
/// keeps its own size; the others share what's left by their weights. The end of each sharing pane can be dragged
/// to trade space with the next sharing pane, past any fixed panes between them.
/// </summary>
/// <remarks>Do not add children directly! Use <see cref="SetPanes"/>.</remarks>
public sealed class PaneStack : Control {
    /// <summary>A pane in the stack: its control, the size it keeps, and its share of the rest</summary>
    public interface IPane {
        Control Control { get; }

        /// <summary>The size it keeps when it has no weight</summary>
        Vector2 FixedSize { get; }

        /// <summary>0 to keep <see cref="FixedSize"/>, or its share of the space the fixed panes leave</summary>
        float Weight { get; set; }
    }

    /// <summary>How thick the strip is that drags the end of a sharing pane, over that pane's last pixels</summary>
    private const float HandleSize = 8f;

    /// <summary>The smallest a sharing pane can be dragged down to</summary>
    private const float MinPaneSize = 40f;

    /// <summary>Side by side if true, one above the other if false</summary>
    public bool Vertical {
        get;
        set {
            field = value;
            foreach (var handle in _handles)
                handle.DefaultCursorShape = value ? CursorShape.HResize : CursorShape.VResize;
            InvalidateMeasure();
        }
    }

    /// <summary>Whether the player can drag between sharing panes</summary>
    public bool Draggable { get; set; } = true;

    /// <summary>The color of the line drawn while a handle is hovered or dragged</summary>
    public Color HandleColor { get; set; } = Color.Gray;

    /// <summary>Raised when the player lets go of a handle, with the two panes whose weights it changed</summary>
    public event Action<IPane, IPane>? OnDragFinished;

    private readonly List<IPane> _panes = new();
    private readonly List<Handle> _handles = new();

    public PaneStack() {
        RectClipContent = true;
    }

    /// <summary>Shows these panes in this order, taking each from wherever it was</summary>
    public void SetPanes(IReadOnlyList<IPane> panes) {
        foreach (var old in _panes.ToArray()) {
            if (!panes.Contains(old) && old.Control.Parent == this)
                RemoveChild(old.Control);
        }

        _panes.Clear();
        foreach (var pane in panes) {
            if (_panes.Contains(pane))
                continue;

            if (pane.Control.Parent != this) {
                pane.Control.Orphan();
                AddChild(pane.Control);
            }

            _panes.Add(pane);
        }

        RebuildHandles();
    }

    /// <summary>Lets go of a pane another CHILD took</summary>
    protected override void ChildRemoved(Control child) {
        base.ChildRemoved(child);

        var index = _panes.FindIndex(pane => pane.Control == child);
        if (index == -1)
            return;

        _panes.RemoveAt(index);
        RebuildHandles();
    }

    /// <summary>A handle after every pane but the last, each working only while it's between two sharing panes</summary>
    private void RebuildHandles() {
        foreach (var handle in _handles)
            RemoveChild(handle);
        _handles.Clear();

        for (var i = 0; i < _panes.Count - 1; i++) {
            var handle = new Handle(this, i) {
                DefaultCursorShape = Vertical ? CursorShape.HResize : CursorShape.VResize
            };

            _handles.Add(handle);
            AddChild(handle); // After the panes, so it gets the mouse first
        }

        InvalidateMeasure();
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize) {
        var boxes = Layout(availableSize);
        for (var i = 0; i < _panes.Count; i++)
            _panes[i].Control.Measure(boxes[i].Size);
        foreach (var handle in _handles)
            handle.Measure(Vector2.Zero);

        return availableSize;
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize) {
        var boxes = Layout(finalSize);
        for (var i = 0; i < _panes.Count; i++)
            _panes[i].Control.Arrange(boxes[i]);

        foreach (var handle in _handles) {
            var end = Along(boxes[handle.After].BottomRight);
            var start = MathF.Max(Along(boxes[handle.After].TopLeft), end - HandleSize);
            handle.Arrange(Vertical
                ? new UIBox2(start, 0, end, finalSize.Y)
                : new UIBox2(0, start, finalSize.X, end));
        }

        return finalSize;
    }

    /// <summary>Where each pane goes</summary>
    private List<UIBox2> Layout(Vector2 size) {
        var along = Along(size);
        var fixedTotal = 0f;
        var weightTotal = 0f;
        foreach (var pane in _panes) {
            if (pane.Weight > 0)
                weightTotal += pane.Weight;
            else
                fixedTotal += Along(pane.FixedSize);
        }

        var shared = MathF.Max(0f, along - fixedTotal);
        var boxes = new List<UIBox2>(_panes.Count);
        var position = 0f;
        foreach (var pane in _panes) {
            var paneSize = (pane.Weight > 0) ? shared * pane.Weight / weightTotal : Along(pane.FixedSize);

            boxes.Add(Vertical
                ? UIBox2.FromDimensions(position, 0, paneSize, size.Y)
                : UIBox2.FromDimensions(0, position, size.X, paneSize));
            position += paneSize;
        }

        return boxes;
    }

    private float Along(Vector2 vector) => Vertical ? vector.X : vector.Y;

    /// <summary>The next sharing pane after this one, if this one shares and there is one</summary>
    private int? Partner(int after) {
        if (!Draggable || after >= _panes.Count || _panes[after].Weight <= 0)
            return null;

        for (var i = after + 1; i < _panes.Count; i++) {
            if (_panes[i].Weight > 0)
                return i;
        }

        return null;
    }

    /// <summary>Moves the end of a sharing pane by an amount, taking it from (or giving it to) its partner</summary>
    private void Drag(int after, int partner, float startSize, float partnerStartSize, float moved) {
        var first = _panes[after];
        var second = _panes[partner];
        var total = startSize + partnerStartSize;
        if (total <= 0)
            return;

        var minSize = MathF.Min(MinPaneSize, total / 2f);
        var newSize = Math.Clamp(startSize + moved, minSize, total - minSize);
        var weights = first.Weight + second.Weight;

        first.Weight = weights * newSize / total;
        second.Weight = weights - first.Weight;
        InvalidateMeasure();
    }

    private float PaneSize(int index) => Along(_panes[index].Control.Size);

    private sealed class Handle(PaneStack owner, int after) : Control {
        public readonly int After = after;

        private bool _hovered;

        protected override void EnteredTree() {
            base.EnteredTree();
            MouseFilter = MouseFilterMode.Stop;
        }
        private (int Partner, float StartMouse, float StartSize, float PartnerStartSize)? _drag;

        protected override bool HasPoint(Vector2 point) {
            return owner.Partner(After) != null && base.HasPoint(point);
        }

        protected override void MouseEntered() {
            base.MouseEntered();
            _hovered = true;
        }

        protected override void MouseExited() {
            base.MouseExited();
            _hovered = false;
        }

        protected override void KeyBindDown(GUIBoundKeyEventArgs args) {
            base.KeyBindDown(args);
            if (args.Function != EngineKeyFunctions.UIClick || owner.Partner(After) is not { } partner)
                return;

            args.Handle();
            _drag = (partner, owner.Along(GlobalPosition + args.RelativePosition), owner.PaneSize(After), owner.PaneSize(partner));
        }

        protected override void MouseMove(GUIMouseMoveEventArgs args) {
            base.MouseMove(args);
            if (_drag is not { } drag)
                return;

            owner.Drag(After, drag.Partner, drag.StartSize, drag.PartnerStartSize,
                owner.Along(args.GlobalPosition) - drag.StartMouse);
        }

        protected override void KeyBindUp(GUIBoundKeyEventArgs args) {
            base.KeyBindUp(args);
            if (args.Function != EngineKeyFunctions.UIClick || _drag is not { } drag)
                return;

            _drag = null;
            owner.OnDragFinished?.Invoke(owner._panes[After], owner._panes[drag.Partner]);
        }

        protected override void Draw(DrawingHandleScreen handle) {
            if (!_hovered && _drag == null)
                return;

            // A thin line in the middle of the strip
            var box = UIBox2.FromDimensions(Vector2.Zero, PixelSize);
            var line = 2f * UIScale;
            box = owner.Vertical
                ? new UIBox2(box.Center.X - line / 2, box.Top, box.Center.X + line / 2, box.Bottom)
                : new UIBox2(box.Left, box.Center.Y - line / 2, box.Right, box.Center.Y + line / 2);
            handle.DrawRect(box, owner.HandleColor);
        }
    }
}
