using JetBrains.Annotations;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;

namespace OpenDreamClient.Interface.Controls.UI;

/// <summary>
/// A splitter control that gives 2 children a resizable amount of space.
/// Equivalent to BYOND's CHILD control.
/// </summary>
/// <remarks>Do not add children directly! Use <see cref="Left"/> and <see cref="Right"/>.</remarks>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class Splitter : Container {
    /// <summary>
    /// Which pane keeps its pixel size when the splitter itself is resized.
    /// Equivalent to the CHILD control's "lock" attribute.
    /// </summary>
    public enum LockMode {
        None,
        Left,
        Right
    }

    /// <summary>The default width of the bar between the two panes, in virtual pixels</summary>
    public const float DefaultSplitterWidth = 4f;

    /// <summary>How far past the drawn bar the mouse can still grab it, on each side</summary>
    private const float GrabMargin = 3f;

    /// <summary>The smallest size, in virtual pixels, a pane can be dragged down to</summary>
    private const float MinPaneSize = 16f;

    public bool ShowSplitter {
        get;
        set {
            field = value;
            _drag.Visible = field;
            InvalidateMeasure();
        }
    }

    public float SplitterWidth {
        get;
        set {
            field = value;
            InvalidateMeasure();
        }
    } = DefaultSplitterWidth;

    public Control? Left {
        get => _left;
        set {
            if (_left == value)
                return;

            if (_left != null)
                RemoveChild(_left);

            _left = value;
            if (_left != null) {
                _left.Orphan();
                AddChild(_left);
            }

            // The drag bar has to be the last child so it gets the mouse before the panes do
            _drag.SetPositionLast();
        }
    }

    public Control? Right {
        get => _right;
        set {
            if (_right == value)
                return;

            if (_right != null)
                RemoveChild(_right);

            _right = value;
            if (_right != null) {
                _right.Orphan();
                AddChild(_right);
            }

            _drag.SetPositionLast();
        }
    }

    /// <summary>The fraction of the space given to the left (or top) pane, from 0 to 1</summary>
    public float SplitterPercentage {
        get;
        set {
            field = Math.Clamp(value, 0f, 1f);
            InvalidateMeasure();
        }
    } = 0.5f;

    public bool Vertical {
        get;
        set {
            field = value;
            _drag.DefaultCursorShape = value ? CursorShape.HResize : CursorShape.VResize;
            InvalidateMeasure();
        }
    }

    public LockMode Lock { get; set; } = LockMode.None;

    /// <summary>
    /// Whether it leaves the mouse to what's under it, and can't be dragged. Its panes take the mouse as they did.
    /// A drag that has begun lasts until the button is released.
    /// </summary>
    public bool Disabled { get; set; }

    public StyleBox? DragStyleBoxOverride {
        get => _drag.StyleBoxOverride;
        set => _drag.StyleBoxOverride = value;
    }

    /// <summary>
    /// Raised when the user drags the splitter, or a lock changes its percentage.
    /// The argument is the new <see cref="SplitterPercentage"/>.
    /// </summary>
    public event Action<float>? OnSplitterMoved;

    /// <summary>Raised when the user lets go of the splitter after dragging it</summary>
    public event Action? OnDragFinished;

    private readonly DragControl _drag;

    private bool _dragging;
    private Control? _left, _right;
    private float _lastAxisSize;

    public Splitter() {
        MouseFilter = MouseFilterMode.Stop;

        _drag = new DragControl(this);
        _drag.OnMouseMove += MouseMove;
        _drag.OnMouseDown += StartDragging;
        _drag.OnMouseUp += StopDragging;
        AddChild(_drag);
    }

    // Not by MouseFilter: a control that ignores the mouse doesn't hear of the release that ends a drag either
    protected override bool HasPoint(Vector2 point) => !Disabled && base.HasPoint(point);

    protected override Vector2 MeasureOverride(Vector2 availableSize) {
        var space = CalculateSpace(availableSize);

        _left?.Measure(space.LeftBox.Size);
        _drag.Measure(space.DragBox.Size);
        _right?.Measure(space.RightBox.Size);

        // Always take the full space
        return availableSize;
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize) {
        ApplyLock(finalSize);

        var space = CalculateSpace(finalSize);

        _left?.Arrange(space.LeftBox);
        _drag.Arrange(space.DragBox);
        _right?.Arrange(space.RightBox);

        // Always take the full space
        return finalSize;
    }

    /// <summary>
    /// When locked, keeps the locked pane at the same pixel size after the splitter is resized
    /// by moving the split point instead of scaling both panes.
    /// </summary>
    private void ApplyLock(Vector2 finalSize) {
        var axisSize = Vertical ? finalSize.X : finalSize.Y;
        var lastAxisSize = _lastAxisSize;

        _lastAxisSize = axisSize;
        if (Lock == LockMode.None || _dragging || lastAxisSize <= 0f || axisSize <= 0f ||
            MathHelper.CloseTo(lastAxisSize, axisSize))
            return;

        float newPercentage;
        if (Lock == LockMode.Left) {
            var leftSize = lastAxisSize * SplitterPercentage;

            newPercentage = leftSize / axisSize;
        } else {
            var rightSize = lastAxisSize * (1f - SplitterPercentage);

            newPercentage = 1f - (rightSize / axisSize);
        }

        newPercentage = Math.Clamp(newPercentage, 0f, 1f);
        if (MathHelper.CloseTo(newPercentage, SplitterPercentage))
            return;

        // Re-measures next frame; the size is unchanged by then, so this only runs once per resize
        SplitterPercentage = newPercentage;
        OnSplitterMoved?.Invoke(SplitterPercentage);
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args) {
        if (!_dragging)
            return;

        var relative = args.GlobalPosition - GlobalPosition;
        var axisSize = Vertical ? Size.X : Size.Y;
        if (axisSize <= 0f)
            return;

        var position = Vertical ? relative.X : relative.Y;
        var minSize = Math.Min(MinPaneSize, axisSize / 2f);

        position = Math.Clamp(position, minSize, axisSize - minSize);
        SplitterPercentage = position / axisSize;
        OnSplitterMoved?.Invoke(SplitterPercentage);
    }

    private void StartDragging(GUIBoundKeyEventArgs args) {
        if (_dragging)
            return;

        _dragging = true;
        DefaultCursorShape = Vertical ? CursorShape.HResize : CursorShape.VResize;
    }

    private void StopDragging(GUIBoundKeyEventArgs args) {
        if (!_dragging)
            return;

        _dragging = false;
        DefaultCursorShape = CursorShape.Arrow;
        OnDragFinished?.Invoke();
    }

    /// <summary>
    /// Lets go of a pane another CHILD took, which a winset can do by naming the pane there.
    /// Holding on would arrange a control that isn't ours, and fail when this splitter next changes panes.
    /// </summary>
    protected override void ChildRemoved(Control child) {
        base.ChildRemoved(child);

        if (child == _left)
            _left = null;
        else if (child == _right)
            _right = null;
        else
            return;

        InvalidateMeasure();
    }

    private (UIBox2 LeftBox, UIBox2 DragBox, UIBox2 RightBox) CalculateSpace(Vector2 available) {
        var splitterWidth = ShowSplitter ? SplitterWidth : 0f;

        if (_left != null && _right == null)
            return (UIBox2.FromDimensions(Vector2.Zero, available), default, default);
        if (_left == null && _right != null)
            return (default, default, UIBox2.FromDimensions(Vector2.Zero, available));
        if (_left == null && _right == null)
            return (default, default, default);

        var leftSize = Vertical
            ? available with { X = MathF.Max(0f, available.X * SplitterPercentage - splitterWidth/2) }
            : available with { Y = MathF.Max(0f, available.Y * SplitterPercentage - splitterWidth/2) };
        var rightSize = Vertical
            ? available with { X = MathF.Max(0f, available.X * (1f - SplitterPercentage) - splitterWidth/2) }
            : available with { Y = MathF.Max(0f, available.Y * (1f - SplitterPercentage) - splitterWidth/2) };
        var dragSize = ShowSplitter
            ? Vertical
                ? available with { X = splitterWidth }
                : available with { Y = splitterWidth }
            : Vector2.Zero;
        var dragPos = Vertical
            ? leftSize with { Y = 0f }
            : leftSize with { X = 0f };
        var rightPos = Vertical
            ? new Vector2(leftSize.X + splitterWidth, 0f)
            : new Vector2(0f, leftSize.Y + splitterWidth);

        return (
            UIBox2.FromDimensions(Vector2.Zero, leftSize),
            UIBox2.FromDimensions(dragPos, dragSize),
            UIBox2.FromDimensions(rightPos, rightSize)
        );
    }

    private sealed class DragControl : Control {
        private static readonly StyleBox DragControlStyleBoxDefault = new StyleBoxFlat(Color.DarkGray) {
            BorderColor = Color.Gray,
            BorderThickness = new(1)
        };

        private const float HoverTintAlpha = 0.15f;
        private const float DragTintAlpha = 0.3f;

        public event Action<GUIBoundKeyEventArgs>? OnMouseDown;
        public event Action<GUIBoundKeyEventArgs>? OnMouseUp;
        public event Action<GUIMouseMoveEventArgs>? OnMouseMove;

        public StyleBox? StyleBoxOverride;

        private readonly Splitter _owner;
        private bool _hovered;
        private bool _pressed;

        public DragControl(Splitter owner) {
            _owner = owner;
            MouseFilter = MouseFilterMode.Stop;
        }

        /// <summary>
        /// The bar is only a few pixels wide, so let the mouse grab it from a little further away
        /// </summary>
        protected override bool HasPoint(Vector2 point) {
            var marginX = _owner.Vertical ? GrabMargin : 0f;
            var marginY = _owner.Vertical ? 0f : GrabMargin;

            return !_owner.Disabled &&
                   point.X >= -marginX && point.X < Size.X + marginX &&
                   point.Y >= -marginY && point.Y < Size.Y + marginY;
        }

        protected override void MouseEntered() {
            base.MouseEntered();
            _hovered = true;
        }

        protected override void MouseExited() {
            base.MouseExited();
            _hovered = false;
        }

        protected override void MouseMove(GUIMouseMoveEventArgs args) {
            base.MouseMove(args);
            OnMouseMove?.Invoke(args);
        }

        protected override void KeyBindDown(GUIBoundKeyEventArgs args) {
            base.KeyBindDown(args);
            if (args.Function != EngineKeyFunctions.UIClick)
                return;

            _pressed = true;
            args.Handle();
            OnMouseDown?.Invoke(args);
        }

        protected override void KeyBindUp(GUIBoundKeyEventArgs args) {
            base.KeyBindUp(args);
            if (args.Function != EngineKeyFunctions.UIClick)
                return;

            _pressed = false;
            OnMouseUp?.Invoke(args);
        }

        protected override void Draw(DrawingHandleScreen handle) {
            var styleBox = StyleBoxOverride ?? DragControlStyleBoxDefault;
            var box = UIBox2.FromDimensions(Vector2.Zero, PixelSize);

            styleBox.Draw(handle, box, UIScale);
            if (!_pressed && !_hovered)
                return;

            // Darken a light bar and lighten a dark one, so the highlight shows on either
            var barColor = (styleBox as StyleBoxColoredTexture)?.BackgroundColor ?? Color.DarkGray;
            var tint = DreamStylesheet.ContrastingTextColor(barColor);

            handle.DrawRect(box, tint.WithAlpha(_pressed ? DragTintAlpha : HoverTintAlpha));
        }
    }
}
