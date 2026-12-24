using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Utility;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenDreamClient.Interface.Controls.UI;

/// <summary>
///     Viewport control that has a fixed viewport size and scales it appropriately.
/// </summary>
public sealed partial class ScalingViewport : Control, IViewportControl {
    public delegate void MouseMoveHandler(GUIMouseMoveEventArgs args);

    public event MouseMoveHandler? OnMouseMove;
    public event Action<GUIMouseWheelEventArgs>? OnMouseWheel;

    /// <summary>
    ///     Draws over the finished view, at the resolution it's shown at instead of the viewport's.
    ///     Gets a handle and where the view is for it.
    /// </summary>
    public event Action<DrawingHandleScreen, UIBox2i>? OnDrawOver;

    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IEntityManager _entityManager = default!;

    // Internal viewport creation is deferred.
    private IClydeViewport? _viewport;
    private IEye? _eye;
    private Vector2i _viewportSize;
    private int _curRenderScale;
    private ScalingViewportStretchMode _stretchMode = ScalingViewportStretchMode.Bilinear;
    private ScalingViewportRenderScaleMode _renderScaleMode = ScalingViewportRenderScaleMode.CeilInt;
    private int _fixedRenderScale = 1;

    private readonly List<CopyPixelsDelegate<Rgba32>> _queuedScreenshots = new();

    public int CurrentRenderScale => _curRenderScale;

    /// <summary>
    ///     The eye to render.
    /// </summary>
    public IEye? Eye {
        get => _eye;
        set {
            _eye = value;

            if (_viewport != null)
                _viewport.Eye = value;
        }
    }

    /// <summary>
    ///     The size, in unscaled pixels, of the internal viewport.
    /// </summary>
    /// <remarks>
    ///     The actual viewport may have render scaling applied based on parameters.
    /// </remarks>
    public Vector2i ViewportSize {
        get => _viewportSize;
        set {
            _viewportSize = value;
            InvalidateViewport();
        }
    }

    // Do not need to InvalidateViewport() since it doesn't affect viewport creation.

    [ViewVariables(VVAccess.ReadWrite)] public Vector2i? FixedStretchSize { get; set; }

    [ViewVariables(VVAccess.ReadWrite)]
    public ScalingViewportStretchMode StretchMode {
        get => _stretchMode;
        set {
            _stretchMode = value;
            InvalidateViewport();
        }
    }

    [ViewVariables(VVAccess.ReadWrite)]
    public ScalingViewportRenderScaleMode RenderScaleMode {
        get => _renderScaleMode;
        set {
            _renderScaleMode = value;
            InvalidateViewport();
        }
    }

    [ViewVariables(VVAccess.ReadWrite)]
    public int FixedRenderScale {
        get => _fixedRenderScale;
        set {
            _fixedRenderScale = value;
            InvalidateViewport();
        }
    }

    public ScalingViewport() {
        IoCManager.InjectDependencies(this);
        RectClipContent = true;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args) {
        base.KeyBindDown(args);

        if (args.Handled)
            return;

        _inputManager.ViewportKeyEvent(this, args);
    }

    protected override void KeyBindUp(GUIBoundKeyEventArgs args) {
        base.KeyBindUp(args);

        if (args.Handled)
            return;

        _inputManager.ViewportKeyEvent(this, args);
    }

    protected override void Draw(IRenderHandle handle) {
        EnsureViewportCreated();

        DebugTools.AssertNotNull(_viewport);

        _viewport!.Render();

        var screenshot = _queuedScreenshots.Count != 0;
        if (screenshot) {
            var callbacks = _queuedScreenshots.ToArray();

            // It's of the viewport, so what goes over the view is drawn onto that this time
            handle.DrawingHandleScreen.RenderInRenderTarget(_viewport.RenderTarget,
                () => OnDrawOver?.Invoke(handle.DrawingHandleScreen, UIBox2i.FromDimensions(Vector2i.Zero, _viewport.Size)), null);

            _viewport.RenderTarget.CopyPixelsToMemory<Rgba32>(image => {
                foreach (var callback in callbacks) {
                    callback(image);
                }
            });

            _queuedScreenshots.Clear();
        }

        var drawBox = GetDrawBox();
        var drawBoxGlobal = drawBox.Translated(GlobalPixelPosition);
        _viewport.RenderScreenOverlaysBelow(handle, this, drawBoxGlobal);
        handle.DrawingHandleScreen.DrawTextureRect(_viewport.RenderTarget.Texture, drawBox);
        if (!screenshot)
            DrawOver(handle, drawBox, drawBoxGlobal);
        _viewport.RenderScreenOverlaysAbove(handle, this, drawBoxGlobal);
    }

    private void DrawOver(IRenderHandle handle, UIBox2i drawBox, UIBox2i drawBoxGlobal) {
        // Cut off at the edges of the view, as everything on it is
        if (OnDrawOver == null || GetVisiblePart(drawBoxGlobal) is not { } visible)
            return;

        handle.SetScissor(visible);
        OnDrawOver(handle.DrawingHandleScreen, drawBox);
        handle.SetScissor(GetVisiblePart(GlobalPixelRect));
    }

    /// <summary>
    ///     The part of a box on the screen that this control and those it's in don't cut off, or null if it's none of it.
    /// </summary>
    private UIBox2i? GetVisiblePart(UIBox2i box) {
        for (Control? control = this; control != null; control = control.Parent) {
            if (!control.RectClipContent)
                continue;
            if (box.Intersection(control.GlobalPixelRect) is not { } visible)
                return null;

            box = visible;
        }

        return box;
    }

    /// <summary>
    ///     How many pixels of the screen a pixel of <see cref="ViewportSize"/> takes up.
    /// </summary>
    /// <param name="viewport">The viewport being drawn</param>
    /// <returns>Null if the viewport isn't this control's</returns>
    public float? GetScreenScale(IClydeViewport viewport) {
        if (_viewport == null || viewport != _viewport || ViewportSize.X <= 0)
            return null;

        return GetDrawBox().Width / (float)ViewportSize.X;
    }

    public void Screenshot(CopyPixelsDelegate<Rgba32> callback) {
        _queuedScreenshots.Add(callback);
    }

    // Draw box in pixel coords to draw the viewport at.
    public UIBox2i GetDrawBox() {
        EnsureViewportCreated(); // A map that has yet to be shown was never drawn

        var vpSize = _viewport!.Size;
        var ourSize = (Vector2)PixelSize;

        if (FixedStretchSize == null) {
            var (ratioX, ratioY) = ourSize / vpSize;
            var ratio = Math.Min(ratioX, ratioY);

            var size = vpSize * ratio;
            // Size
            var pos = (ourSize - size) / 2;

            return (UIBox2i)UIBox2.FromDimensions(pos, size);
        } else {
            // Center only, no scaling.
            var pos = (ourSize - FixedStretchSize.Value) / 2;
            return (UIBox2i)UIBox2.FromDimensions(pos, FixedStretchSize.Value);
        }
    }

    private void RegenerateViewport() {
        DebugTools.AssertNull(_viewport);

        var vpSizeBase = ViewportSize;

        // ViewportSize is 0 until the server sends the view size, and Clyde can't create an empty render target.
        // Use a 1x1 placeholder; setting ViewportSize replaces it.
        if (vpSizeBase.X <= 0 || vpSizeBase.Y <= 0)
            vpSizeBase = Vector2i.One;

        var ourSize = PixelSize;
        var (ratioX, ratioY) = ourSize / (Vector2) vpSizeBase;
        var ratio = Math.Min(ratioX, ratioY);
        var renderScale = 1;
        switch (_renderScaleMode) {
            case ScalingViewportRenderScaleMode.CeilInt:
                renderScale = (int) Math.Ceiling(ratio);
                break;
            case ScalingViewportRenderScaleMode.FloorInt:
                renderScale = (int) Math.Floor(ratio);
                break;
            case ScalingViewportRenderScaleMode.Fixed:
                renderScale = _fixedRenderScale;
                break;
        }

        // Always has to be at least one to avoid passing 0,0 to the viewport constructor
        renderScale = Math.Max(1, renderScale);

        _curRenderScale = renderScale;

        _viewport = _clyde.CreateViewport(
            vpSizeBase * renderScale,
            new TextureSampleParameters {
                Filter = StretchMode == ScalingViewportStretchMode.Bilinear,
            });

        _viewport.RenderScale = new Vector2(renderScale, renderScale);

        _viewport.Eye = _eye;
    }

    protected override void Resized() {
        base.Resized();

        InvalidateViewport();
    }

    protected override void ExitedTree() {
        base.ExitedTree();

        // A map taken out (winset parent=) or in a closed window would keep its render target. Draw() makes another.
        InvalidateViewport();
    }

    private void InvalidateViewport() {
        _viewport?.Dispose();
        _viewport = null;
    }

    public MapCoordinates ScreenToMap(Vector2 coords) {
        if (_eye == null)
            return default;

        EnsureViewportCreated();

        Matrix3x2.Invert(LocalToScreenMatrix(), out var matrix);
        coords = Vector2.Transform(coords, matrix);

        return _viewport!.LocalToWorld(coords);
    }

    public MapCoordinates PixelToMap(Vector2 coords) {
        if (_eye == null)
            return default;

        EnsureViewportCreated();

        Matrix3x2.Invert(GetLocalToScreenMatrix(), out var matrix);
        coords = Vector2.Transform(coords, matrix);

        var ev = new PixelToMapEvent(coords, this, _viewport!);
        _entityManager.EventBus.RaiseEvent(EventSource.Local, ref ev);

        return _viewport!.LocalToWorld(ev.VisiblePosition);
    }

    public Vector2 WorldToScreen(Vector2 map) {
        if (_eye == null)
            return default;

        EnsureViewportCreated();

        var vpLocal = _viewport!.WorldToLocal(map);

        var matrix = LocalToScreenMatrix();

        return Vector2.Transform(vpLocal, matrix);
    }

    private Matrix3x2 LocalToScreenMatrix() {
        DebugTools.AssertNotNull(_viewport);

        var drawBox = GetDrawBox();
        var scaleFactor = drawBox.Size / (Vector2)_viewport!.Size;

        if (scaleFactor == Vector2.Zero)
            // Basically a nonsense scenario, at least make sure to return something that can be inverted.
            return Matrix3x2.Identity;

        var scale = Matrix3x2.CreateScale(scaleFactor);
        var translate = Matrix3x2.CreateTranslation(GlobalPixelPosition + drawBox.TopLeft);

        return scale * translate;
    }

    private void EnsureViewportCreated() {
        if (_viewport == null) {
            RegenerateViewport();
        }

        DebugTools.AssertNotNull(_viewport);
    }

    public Matrix3x2 GetWorldToScreenMatrix() {
        EnsureViewportCreated();
        return _viewport!.GetWorldToLocalMatrix() * GetLocalToScreenMatrix();
    }

    public Matrix3x2 GetLocalToScreenMatrix() {
        EnsureViewportCreated();

        var drawBox = GetDrawBox();
        var scaleFactor = drawBox.Size / (Vector2)_viewport!.Size;

        if (scaleFactor.X == 0 || scaleFactor.Y == 0)
            // Basically a nonsense scenario, at least make sure to return something that can be inverted.
            return Matrix3x2.Identity;

        return Matrix3Helpers.CreateTransform(GlobalPixelPosition + drawBox.TopLeft, 0, scaleFactor);
    }

    protected override void MouseMove(GUIMouseMoveEventArgs args) {
        OnMouseMove?.Invoke(args);
    }

    protected override void MouseWheel(GUIMouseWheelEventArgs args) {
        OnMouseWheel?.Invoke(args);
    }
}

/// <summary>
///     Defines how the viewport is stretched if it does not match the size of the control perfectly.
/// </summary>
public enum ScalingViewportStretchMode {
    /// <summary>
    ///     Bilinear sampling is used.
    /// </summary>
    Bilinear = 0,

    /// <summary>
    ///     Nearest neighbor sampling is used.
    /// </summary>
    Nearest
}

/// <summary>
///     Defines how the base render scale of the viewport is selected.
/// </summary>
public enum ScalingViewportRenderScaleMode {
    /// <summary>
    ///     <see cref="ScalingViewport.FixedRenderScale"/> is used.
    /// </summary>
    Fixed = 0,

    /// <summary>
    ///     Floor to the closest integer scale possible.
    /// </summary>
    FloorInt,

    /// <summary>
    ///     Ceiling to the closest integer scale possible.
    /// </summary>
    CeilInt
}
