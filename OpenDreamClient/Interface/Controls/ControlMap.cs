using System.Diagnostics.CodeAnalysis;
using OpenDreamClient.Input;
using OpenDreamClient.Interface.Controls.UI;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using OpenDreamClient.Rendering;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;

namespace OpenDreamClient.Interface.Controls;

public sealed partial class ControlMap(ControlDescriptor controlDescriptor, ControlWindow window) : InterfaceControl(controlDescriptor, window) {
    public ScalingViewport Viewport { get; private set; }

    [Dependency] private IEntitySystemManager _entitySystemManager = default!;
    private MouseInputSystem? _mouseInput;
    private ClientAppearanceSystem? _appearanceSystem;

    private ControlDescriptorMap MapDescriptor => (ControlDescriptorMap)ElementDescriptor;

    /// <summary>The map's style parameter: the CSS that classes in maptext refer to</summary>
    public string Style => MapDescriptor.Style.Value;

    /// <summary>The map's style sheet and its font-family, font-size and font-style parameters, which maptext is drawn with by default</summary>
    public MapTextDefaults MapTextDefaults =>
        new(Style, MapDescriptor.FontFamily.Value, MapDescriptor.FontSize.Value, MapDescriptor.FontStyle.Value);

    private ClientObjectReference? _atomUnderMouse;

    /// <summary>
    /// The control argument of the mouse procs, as in "mapwindow.map"
    /// </summary>
    private string FullId => Window != null ? $"{Window.Id.Value}.{Id.Value}" : Id.Value;

    /// <summary>
    /// What this map shows if it isn't the default one: only the screen objects whose screen_loc names it,
    /// like a camera console's view. Null for the default map.
    /// </summary>
    public SecondaryMapView? SecondaryView { get; private set; }

    /// <summary>The size of the view a secondary map shows, in tiles</summary>
    private Vector2i _secondaryViewSize = Vector2i.One;

    private DMISpriteSystem? _spriteSystem;

    protected override void UpdateElementDescriptor() {
        base.UpdateElementDescriptor();

        if (MapDescriptor.IsDefault.Value) {
            RemoveSecondaryView();
        } else if (SecondaryView == null && _entitySystemManager.TryGetEntitySystem(out _spriteSystem)) {
            SecondaryView = _spriteSystem.AddSecondaryMap(this);
        }

        Viewport.StretchMode = MapDescriptor.ZoomMode.Value switch {
            "distort" => ScalingViewportStretchMode.Nearest,

            // "tries to keep the look of individual pixels,
            //    but will adjust to non-integer zooms (like 1.1x) by blending neighboring pixels"
            // The viewport is drawn at the next whole scale up, so bilinear sampling only blends where pixels meet.
            // Nearest sampling makes some pixels wider than others, which shows on small details like eyes.
            // TODO: "blur" should also blur at integer zooms
            "blur" or "normal" or _ => ScalingViewportStretchMode.Bilinear
        };

        UpdateViewRange(InterfaceManager.View);
    }

    /// <summary>
    /// Sizes the view of the default map, which is the client's view
    /// </summary>
    public void UpdateViewRange(ViewRange view) {
        if (SecondaryView != null) {
            SetViewSize(_secondaryViewSize.X, _secondaryViewSize.Y);
            return;
        }

        SetViewSize(view.Width, view.Height);
    }

    /// <summary>
    /// Sizes the view of a secondary map, which fits its screen objects
    /// </summary>
    public void SetSecondaryViewSize(Vector2i tiles) {
        if (tiles == _secondaryViewSize)
            return;

        _secondaryViewSize = tiles;
        SetViewSize(tiles.X, tiles.Y);
    }

    private void SetViewSize(int width, int height) {
        var viewWidth = Math.Max(width, 1);
        var viewHeight = Math.Max(height, 1);

        var viewportSize = new Vector2i(viewWidth, viewHeight) * InterfaceManager.IconSize;
        var reshaped = viewportSize != Viewport.ViewportSize;
        Viewport.ViewportSize = viewportSize;

        // A CHILD that fits the map takes its new shape. Not while it's being made: no window is laid out yet.
        if (reshaped && Viewport.Parent != null) {
            foreach (var window in InterfaceManager.Windows.Values)
                window.UpdateAnchors();
        }

        if (MapDescriptor.IconSize.Value != 0) {
            // BYOND supports a negative number here (flips the view), but we're gonna enforce a positive number instead
            var iconSize = Math.Max(MapDescriptor.IconSize.Value, 1);

            Viewport.SetWidth = iconSize * viewWidth;
            Viewport.SetHeight = iconSize * viewHeight;
        } else {
            // icon-size of 0 means stretch to fit the available space
            Viewport.SetWidth = float.NaN;
            Viewport.SetHeight = float.NaN;
        }
    }

    protected override Control CreateUIElement() {
        Viewport = new ScalingViewport { MouseFilter = Control.MouseFilterMode.Stop };
        Viewport.OnKeyBindDown += OnViewportKeyBindEvent;
        Viewport.OnKeyBindUp += OnViewportKeyBindEvent;
        Viewport.OnMouseMove += OnViewportMouseMoveEvent;
        Viewport.OnMouseExited += OnViewportMouseExitedEvent;
        Viewport.OnMouseWheel += OnViewportMouseWheelEvent;
        Viewport.OnDrawOver += OnViewportDrawOver;
        Viewport.OnVisibilityChanged += (args) => {
            if (args.Visible) {
                OnShowEvent();
            } else {
                OnHideEvent();
            }
        };

        if(ControlDescriptor.IsVisible.Value)
            OnShowEvent();
        else
            OnHideEvent();

        UpdateViewRange(InterfaceManager.View);

        return new PanelContainer { StyleClasses = {"MapBackground"}, Children = { Viewport } };
    }

    public override void Shutdown() {
        RemoveSecondaryView();
        base.Shutdown();
    }

    private void RemoveSecondaryView() {
        if (SecondaryView == null)
            return;

        _spriteSystem?.RemoveSecondaryMap(SecondaryView);
        SecondaryView = null;
        Viewport.Eye = null;
    }

    private void OnViewportKeyBindEvent(GUIBoundKeyEventArgs e) {
        // Clicking what a secondary map shows isn't supported. It still keeps clicks from what's under it.
        if (SecondaryView != null)
            return;

        if (e.Function == EngineKeyFunctions.Use || e.Function == EngineKeyFunctions.TextCursorSelect ||
            e.Function == EngineKeyFunctions.UIRightClick || e.Function == OpenDreamKeyFunctions.MouseMiddle) {
            _entitySystemManager.Resolve(ref _mouseInput);

            if (_mouseInput.HandleViewportEvent(Viewport, e, ControlDescriptor, FullId)) {
                e.Handle();
            }
        }
    }

    private void OnViewportMouseMoveEvent(GUIMouseMoveEventArgs e) {
        if (SecondaryView != null || (_mouseInput == null && !_entitySystemManager.TryGetEntitySystem(out _mouseInput)))
            return;

        var underMouse = _mouseInput.GetAtomUnderMouse(Viewport, e.RelativePixelPosition, e.GlobalPixelPosition);
        _mouseInput.HandleMouseDrag(Viewport, e, underMouse, FullId);
        UpdateAtomUnderMouse(underMouse?.Atom, e.RelativePixelPosition, underMouse?.IconPosition ?? Vector2i.Zero);
    }

    private void OnViewportMouseExitedEvent(GUIMouseHoverEventArgs e) {
        UpdateAtomUnderMouse(null, Vector2.Zero, Vector2i.Zero);
    }

    private void OnViewportMouseWheelEvent(GUIMouseWheelEventArgs e) {
        if (SecondaryView != null)
            return;

        _entitySystemManager.Resolve(ref _mouseInput);
        _mouseInput.HandleMouseWheel(Viewport, e, Window != null ? $"{Window.Id.Value}.{Id.Value}" : Id.Value);
        e.Handle();
    }

    private void OnViewportDrawOver(DrawingHandleScreen handle, UIBox2i view) {
        if (SecondaryView == null && _entitySystemManager.TryGetEntitySystem(out DMISpriteSystem? spriteSystem))
            spriteSystem.DrawScreenTexts(handle, view);
    }

    public void OnShowEvent() {
        ControlDescriptorMap controlDescriptor = (ControlDescriptorMap)ControlDescriptor;
        if (!string.IsNullOrWhiteSpace(controlDescriptor.OnShowCommand.Value)) {
            InterfaceManager.RunCommand(controlDescriptor.OnShowCommand.AsRaw());
        }
    }

    public void OnHideEvent() {
        ControlDescriptorMap controlDescriptor = (ControlDescriptorMap)ControlDescriptor;
        if (!string.IsNullOrWhiteSpace(controlDescriptor.OnHideCommand.Value)) {
            InterfaceManager.RunCommand(controlDescriptor.OnHideCommand.AsRaw());
        }
    }

    public override bool TryGetProperty(string property, [NotNullWhen(true)] out IDMFProperty? value) {
        switch (property) {
            case "view-size": // Size of the final viewport (resized and all) rather than the whole container
                Window?.EnsureOSWindow();
                Window?.EnsureLaidOut();
                value = new DMFPropertyVec2(Viewport.GetDrawBox().Size);
                return true;
            case "mouse-pos":
            case "inner-mouse-pos":
                var mousePos = IoCManager.Resolve<IUserInterfaceManager>().MousePositionScaled.Position;
                mousePos -= Viewport.GlobalPosition;

                value = new DMFPropertyVec2(mousePos);
                return true;
            default:
                return base.TryGetProperty(property, out value);
        }
    }

    public override void SetProperty(string property, string value, bool manualWinset = false) {
        switch (property) {
            case "focus":
                // The map takes no keyboard input of its own. Without a focused control, every key goes to the macros.
                if (new DMFPropertyBool(value).Value)
                    IoCManager.Resolve<MainWindowFocus>().GiveKeyboard(UIElement, null);
                break;
            default:
                base.SetProperty(property, value, manualWinset);
                break;
        }
    }

    private void UpdateAtomUnderMouse(ClientObjectReference? atom, Vector2 relativePos, Vector2i iconPos) {
        if (!_atomUnderMouse.Equals(atom)) {
            _entitySystemManager.Resolve(ref _appearanceSystem);
            Window?.SetStatus(atom != null ? _appearanceSystem.GetStatusText(atom.Value) : string.Empty);

            if (_atomUnderMouse != null)
                _mouseInput?.HandleAtomMouseExited(Viewport, _atomUnderMouse.Value);
            if (atom != null) {
                _mouseInput?.HandleAtomMouseEntered(Viewport, relativePos, atom.Value, iconPos);
            }
        } else if (atom.HasValue) {
            _mouseInput?.HandleAtomMouseMove(Viewport, relativePos, atom.Value, iconPos);
        }

        _atomUnderMouse = atom;
    }
}
