using System.Diagnostics.CodeAnalysis;
using System.Linq;
using OpenDreamClient.Interface.Controls.UI;
using OpenDreamShared.Dream;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace OpenDreamClient.Interface.Controls;

public sealed partial class ControlWindow : InterfaceControl, PaneStack.IPane {
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IUserInterfaceManager _uiMgr = default!;
    [Dependency] private MainWindowFocus _mainWindowFocus = default!;
    [Dependency] private IInputManager _inputManager = default!;

    private readonly ISawmill _sawmill = Logger.GetSawmill("opendream.window");

    // NOTE: a "window" in BYOND does not necessarily map 1:1 to OS windows.
    // Just like in win32 (which is definitely what this is inspired by let's be real),
    // windows can be embedded into other windows as a way to do nesting.

    /// <summary>The size of a window that isn't given one, as in BYOND's skin editor</summary>
    private static readonly Vector2i DefaultSize = new(640, 480);

    /// <summary>
    /// The size in pixels given to a hidden window. The engine misses that the size of a hidden window changes, and once
    /// it's shown would go on drawing it at its old size, stretched to the new one.
    /// </summary>
    private Vector2i? _sizeWhenShown;

    /// <summary>
    /// The size to open the window at, without its status bar: the skin's, what it was given while it had no OS window,
    /// or what it had when it was last closed. A pane without a stack-weight has this size in a CHILD's panes.
    /// </summary>
    private Vector2i _sizeToOpenAt;

    private Vector2i OpeningSize {
        get {
            // A window cloned from nothing has no size. It can't be infinite: that makes the size of anything anchored in
            // the window NaN, and CEF takes the whole client down when a browser's is.
            var size = _sizeToOpenAt;
            if (size.X == 0)
                size.X = DefaultSize.X;
            if (size.Y == 0)
                size.Y = DefaultSize.Y;

            return size with { Y = size.Y + (_statusBar.Visible ? StatusBarHeight : 0) };
        }
    }

    public readonly List<InterfaceControl> ChildControls = new();

    /// <summary>The main window's title while there's neither a world's name nor a title from the skin to show</summary>
    public const string DefaultMainTitle = "OpenDream";

    /// <summary>The longest world.name shown, which is more than fits in a title bar</summary>
    private const int MaxWorldNameLength = 512;

    public string Title => WindowDescriptor.Title.Value;
    public InterfaceMacroSet? Macro => InterfaceManager.MacroSets.GetValueOrDefault(WindowDescriptor.Macro.AsRaw());

    public WindowDescriptor WindowDescriptor => (WindowDescriptor)ElementDescriptor;

    private PanelContainer _background = default!;
    private PanelContainer _menuContainer = default!;
    private LayoutContainer _canvas = default!;
    private PanelContainer _statusBar = default!;
    private Label _statusLabel = default!;

    /// <summary>More than the windows that a skin has in one another</summary>
    private const int MaxLayoutPasses = 16;

    /// <summary>The height of BYOND's status bar, which it adds below the size the skin gives a window</summary>
    private const int StatusBarHeight = 19;

    /// <summary>The size in pixels asked of the window system, until it reports the one the window got</summary>
    private Vector2i? _requestedSize;

    private (OSWindow? osWindow, IClydeWindow? clydeWindow) _myWindow;

    /// <summary>
    /// Whether the game is closing the window, as browse(null) does, rather than the player
    /// </summary>
    private bool _closingForGame;

    /// <summary>
    /// Whether it had an OS window that was closed
    /// </summary>
    private bool _wasClosed;

    /// <summary>
    /// Whether anchored controls in it, or in a pane in it, were moved since they were last laid out
    /// </summary>
    private bool _movedControls;

    private string _currentStatus = string.Empty;
    private string _worldName = string.Empty;

    public ControlWindow(WindowDescriptor windowDescriptor) : base(windowDescriptor, null) {
        IoCManager.InjectDependencies(this);
    }

    public IClydeWindow? GetClydeWindow() {
        return _myWindow.osWindow is null ? _myWindow.clydeWindow : _myWindow.osWindow.ClydeWindow;
    }

    // As a pane in a CHILD's panes
    Control PaneStack.IPane.Control => UIElement;
    Vector2 PaneStack.IPane.FixedSize => _sizeToOpenAt; // Not the skin's, which its controls stay anchored by

    float PaneStack.IPane.Weight {
        get => WindowDescriptor.StackWeight.Value;
        set => WindowDescriptor.StackWeight = new DMFPropertyNum(value);
    }

    /// <summary>Has the stack it's in, if any, lay it out again by its stack-weight and size</summary>
    private void InvalidateStack() {
        if (UIElement?.Parent is PaneStack stack) // No UIElement yet while the constructor gives it the skin's size
            stack.InvalidateMeasure();
    }

    protected override void UpdateElementDescriptor() {
        // Don't call base.UpdateElementDescriptor();

        InvalidateStack();

        _menuContainer.RemoveAllChildren();
        if (InterfaceManager.Menus.TryGetValue(WindowDescriptor.Menu.Value, out var menu)) {
            _menuContainer.AddChild(menu.MenuBar);
            _menuContainer.Visible = true;
        } else {
            _menuContainer.Visible = false;
        }

        // A pane has none, whatever it says: it passes its status on to the window it's in
        var showStatusBar = WindowDescriptor.StatusBar.Value && !WindowDescriptor.IsPane.Value;
        if (showStatusBar != _statusBar.Visible) {
            _statusBar.Visible = showStatusBar;

            // The window grows or shrinks by the bar, so that its contents keep their size
            if (_myWindow.osWindow is { ClydeWindow: { } clydeWindow } osWindow) {
                var size = _requestedSize ?? clydeWindow.Size;
                var barHeight = (int)(StatusBarHeight * osWindow.UIScale);
                ResizeWindow(osWindow, clydeWindow, size with { Y = size.Y + (showStatusBar ? barHeight : -barHeight) });
            }
        }

        UpdateThemeColors();
        UpdateColors();

        if(!WindowDescriptor.IsPane.Value)
            UpdateWindowAttributes(_myWindow);

        if (WindowDescriptor.IsDefault.Value) {
            InterfaceMacroSet.SetActive(_inputManager, Macro);
        }
    }

    /// <summary>
    /// Applies background-color and text-color to the window's own surface and its menu bar.
    /// A pane has no OS window to color, so without this its background-color did nothing.
    /// </summary>
    private void UpdateColors() {
        var background = WindowDescriptor.BackgroundColor.Value;
        if (background == Color.Transparent) {
            // The theme's panes have its color, which the player can change, rather than whatever is behind them
            _background.PanelOverride = (DreamStylesheet.IsNanotrasen && WindowDescriptor.IsPane.Value)
                ? new StyleBoxFlat(DreamStylesheet.DefaultBackgroundColor)
                : null;
            // The theme styles its menu bar itself
            _menuContainer.PanelOverride = DreamStylesheet.IsNanotrasen ? null : new StyleBoxFlat(Color.White);
            _menuContainer.Stylesheet = null;
            _menuTheme = null;
            _statusBar.PanelOverride = new StyleBoxFlat(DreamStylesheet.DefaultBackgroundColor);
            _statusLabel.FontColorOverride = DreamStylesheet.IsNanotrasen ? null : Color.Black;
            return;
        }

        _background.PanelOverride = new StyleBoxFlat(background);

        // text-color defaults to black, which is unreadable on a dark background the skin didn't pair a text color with
        var textColor = WindowDescriptor.TextColor.Value;
        if (textColor == Color.Black || textColor == Color.Transparent)
            textColor = DreamStylesheet.ContrastingTextColor(background);

        _statusBar.PanelOverride = new StyleBoxFlat(background);
        _statusLabel.FontColorOverride = textColor;

        _menuContainer.PanelOverride = new StyleBoxFlat(background);
        if (_menuTheme != (background, textColor)) {
            _menuTheme = (background, textColor);
            _menuContainer.Stylesheet = DreamStylesheet.Extend(DreamStylesheet.MakeThemedMenuBarRules(background, textColor));
        }
    }

    private (Color, Color)? _menuTheme;

    public override void ApplyTheme() {
        _menuTheme = null; // Its stylesheet is made again from the theme's
        UpdateColors();
    }

    /// <summary>
    /// For the default window: the theme's colors and fonts, which the skin or the player can change from Space Station 14's
    /// </summary>
    private void UpdateThemeColors() {
        if (!WindowDescriptor.IsDefault.Value)
            return;

        var changed = DreamStylesheet.SetThemeSettings(_uiMgr, DreamStylesheet.ThemeSettingsOf(WindowDescriptor));

        if (changed && InterfaceManager.DefaultWindow == this) {
            InterfaceManager.ApplyTheme();
            InterfaceManager.SaveParams(this); // If the skin saves them, they're kept even if the client crashes
        }
    }

    /// <summary>
    /// Closes the window if it is a child window. No effect if it is either a default window or a pane
    /// </summary>
    /// <remarks>
    /// The game is closing it, so its on-close command doesn't run: BYOND runs that only when the player closes the window.
    /// tgui's on-close tells the server that its pooled window was closed, and the server closes whatever UI is in it.
    /// Sent back after browse(null), it closed the next UI the server had opened in that window meanwhile.
    /// </remarks>
    public void CloseChildWindow() {
        if (_myWindow.osWindow is not { } osWindow)
            return;

        _closingForGame = true;
        try {
            osWindow.Close();
        } finally {
            _closingForGame = false;
        }
    }

    public OSWindow CreateWindow() {
        if(_myWindow.osWindow is not null)
            return _myWindow.osWindow;

        OSWindow window = new();
        if(UIElement.Parent is not null)
            UIElement.Orphan();
        window.Children.Add(UIElement);

        window.SetSize = OpeningSize;

        window.Closing += _ => {
            // A window can have a command set to be run when the player closes it
            if (!_closingForGame && !string.IsNullOrWhiteSpace(WindowDescriptor.OnClose.Value)) {
                InterfaceManager.RunCommand(WindowDescriptor.OnClose.Value);
            }

            // Showing it again makes it anew. It's hidden until then, and comes back at the size it had.
            WindowDescriptor.IsVisible = new DMFPropertyBool(false);
            WindowDescriptor.Focus = new DMFPropertyBool(false);
            _sizeToOpenAt = new Vector2i((int)window.SetWidth, (int)window.SetHeight - (_statusBar.Visible ? StatusBarHeight : 0));
            _sizeWhenShown = null;
            _wasClosed = true;
            _myWindow = (null, _myWindow.clydeWindow);
        };
        window.StartupLocation = WindowStartupLocation.CenterOwner;
        window.Owner = _clyde.MainWindow;
        _mainWindowFocus.ReturnAfterClosing(window);

        _myWindow = (window, _myWindow.clydeWindow);
        window.Create();
        _requestedSize = null;
        window.ClydeWindow!.Resized += _ => _requestedSize = null;
        UpdateWindowAttributes(_myWindow);
        return window;
    }

    /// <summary>
    /// Not the default window, which gets the client's main one, nor one that a CHILD shows, which would lose its contents
    /// </summary>
    private bool CanGetOSWindow => !WindowDescriptor.IsDefault.Value && UIElement.Parent is (null or OSWindow);

    /// <summary>The window this is a pane in, if it's in one, or this window</summary>
    private ControlWindow OutermostWindow {
        get {
            var window = this;
            for (var control = UIElement.Parent; control != null; control = control.Parent) {
                if (control is WindowContents contents)
                    window = contents.OwnerWindow;
            }

            return window;
        }
    }

    /// <summary>
    /// Whether it's a hidden window without an OS window, so that the engine doesn't lay it out
    /// </summary>
    private bool IsDetached => _myWindow is (null, null) && !WindowDescriptor.IsPane.Value && CanGetOSWindow;

    /// <summary>
    /// Lays out the window this is, or is a pane in, if the engine has yet to do that at the size it was given, or won't
    /// because it's hidden. For what depends on where its controls are.
    /// </summary>
    public void EnsureLaidOut() {
        var window = OutermostWindow;

        if (window._myWindow.osWindow is { } osWindow) {
            if (osWindow.Size != osWindow.SetSize)
                window.LayOut(osWindow, osWindow.SetSize);
        } else if (window.IsDetached) {
            window.LayOut(window.UIElement, window.OpeningSize);
        }
    }

    private void LayOut(Control root, Vector2 size) {
        // Controls are placed by the size their window got, so it takes once more for each window in a window
        _movedControls = true;
        for (var pass = 0; _movedControls && pass < MaxLayoutPasses; pass++) {
            _movedControls = false;

            // A control that changed doesn't have those it's in laid out again: the engine does that later, or never
            // for one that's in no OS window
            InvalidateLayout(root);
            root.Measure(size);
            root.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
        }
    }

    private static void InvalidateLayout(Control control) {
        control.InvalidateMeasure();
        foreach (var child in control.Children)
            InvalidateLayout(child);
    }

    /// <summary>
    /// Makes the OS window of the window this is, or is a pane in, if it's hidden and never had one. For what depends on
    /// that one's UI scale: a page, which runs and measures itself before it's shown, and the size of a map in pixels.
    /// </summary>
    public void EnsureOSWindow() {
        var window = OutermostWindow;

        if (window is { IsDetached: true, _wasClosed: false })
            window.CreateWindow();
    }

    /// <param name="osWindow">The window to resize</param>
    /// <param name="clydeWindow">The same window, as the window system has it</param>
    /// <param name="size">The new size in pixels, with the status bar if it's shown</param>
    private void ResizeWindow(OSWindow osWindow, IClydeWindow clydeWindow, Vector2i size) {
        _requestedSize = size;
        osWindow.SetSize = size / osWindow.UIScale; // The window system tells us its new size only later

        if (clydeWindow.IsVisible)
            clydeWindow.Size = size;
        else
            _sizeWhenShown = size;
    }

    public void RegisterOnClydeWindow(IClydeWindow window) {
        // todo: listen for closed.
        if(_myWindow.osWindow is not null){
            // Closing a window hides it, but this one only moves
            var isVisible = WindowDescriptor.IsVisible;
            _myWindow.osWindow.Close();
            WindowDescriptor.IsVisible = isVisible;
            UIElement.Orphan();
        }

        _myWindow = (null, window);
        UpdateWindowAttributes(_myWindow);
    }

    /// <summary>
    /// Gives the default window world.name, which is its title if it's the main window
    /// </summary>
    public void SetWorldName(string worldName) {
        worldName = StringFormatDecoder.RemoveFormatting(worldName);
        if (worldName.Length > MaxWorldNameLength)
            worldName = worldName[..MaxWorldNameLength];
        if (worldName == _worldName)
            return;

        _worldName = worldName;
        if (_myWindow.clydeWindow != null)
            _myWindow.clydeWindow.Title = GetMainTitle();
    }

    /// <summary>
    /// The title of the main window. The DM reference says that world.name takes precedence over the default window's title.
    /// </summary>
    private string GetMainTitle() {
        if (!string.IsNullOrWhiteSpace(_worldName))
            return _worldName;

        return string.IsNullOrWhiteSpace(Title) ? DefaultMainTitle : Title;
    }

    public void UpdateAnchors() {
        var layouts = new List<AnchoredLayout>(ChildControls.Count);

        for (int i = 0; i < ChildControls.Count; i++) {
            InterfaceControl control = ChildControls[i];
            if (!control.Anchor1.HasValue)
                continue;

            var anchor1 = control.Anchor1.Value.Vector;
            var anchor2 = control.Anchor2?.Vector;
            if (anchor2 is { } a2 && (a2.X < anchor1.X || a2.Y < anchor1.Y)) {
                _sawmill.Warning($"Invalid anchor2 value in DMF for element {control.Id}. Ignoring.");
                anchor2 = null;
            }

            // Defaults to anchoring relative to the DMF-defined size
            var anchorSpace = control.AnchorPosition;
            if (anchorSpace.X == 0)
                anchorSpace.X = Size.X;
            if (anchorSpace.Y == 0)
                anchorSpace.Y = Size.Y;

            var (position, size) = CalculateAnchoredLayout(control.Pos.Vector, control.Size.Vector,
                anchor1, anchor2, anchorSpace, _canvas.Size);

            layouts.Add(new AnchoredLayout(control, position, size));
        }

        foreach (var layout in layouts) {
            if (layout.Control is ControlChild { FitsMap: true } child)
                FitMap(layouts, layout, child);
        }

        foreach (var layout in layouts) {
            var element = layout.Control.UIElement;

            LayoutContainer.SetMarginLeft(element, layout.Position.X);
            LayoutContainer.SetMarginTop(element, layout.Position.Y);
            if (layout.Size is { } newSize) {
                element.SetWidth = newSize.X;
                element.SetHeight = newSize.Y;
            }
        }
    }

    /// <summary>Where an anchored control goes, and its size if it has one</summary>
    private sealed class AnchoredLayout(InterfaceControl control, Vector2 position, Vector2? size) {
        public readonly InterfaceControl Control = control;
        public Vector2 Position = position;
        public Vector2? Size = size;
    }

    /// <summary>
    /// Narrows (or shortens) a fit-map CHILD to the shape of its map's view, and gives the space it doesn't use to the
    /// controls beside it: the ones whose edges meet its edges, and those whose edges meet theirs, and so on, so
    /// that columns side by side share it. With some on both sides, each side gets half.
    /// With none, it keeps the space, and the map puts black bars around its view as it would.
    /// </summary>
    private static void FitMap(List<AnchoredLayout> layouts, AnchoredLayout fitting, ControlChild child) {
        if (fitting.Size is not { } size || child.MapViewSize is not { } view)
            return;

        var spareWidth = size.X - size.Y * view.X / view.Y;
        if (spareWidth >= 1) {
            GiveSpace(layouts, fitting, spareWidth, horizontal: true);
            return;
        }

        var spareHeight = size.Y - size.X * view.Y / view.X;
        if (spareHeight >= 1)
            GiveSpace(layouts, fitting, spareHeight, horizontal: false);
    }

    private static void GiveSpace(List<AnchoredLayout> layouts, AnchoredLayout fitting, float spare, bool horizontal) {
        // Along is the direction it shrinks in, and across the other one
        float Along(Vector2 vector) => horizontal ? vector.X : vector.Y;
        float Across(Vector2 vector) => horizontal ? vector.Y : vector.X;
        Vector2 AlongBy(float amount) => horizontal ? new(amount, 0) : new(0, amount);

        var size = fitting.Size!.Value;
        var start = Along(fitting.Position);
        var end = start + Along(size);
        var acrossStart = Across(fitting.Position);
        var acrossEnd = acrossStart + Across(size);

        // Each control beside it, with how far out it is: 1 for those meeting its edge, 2 for those meeting theirs...
        var before = new Dictionary<AnchoredLayout, int>();
        var after = new Dictionary<AnchoredLayout, int>();
        bool Beside(AnchoredLayout other) {
            if (other == fitting || other.Size is not { } otherSize || !other.Control.UIElement.Visible)
                return false;

            // Not past one of its other edges
            var otherAcrossStart = Across(other.Position);
            return otherAcrossStart < acrossEnd && otherAcrossStart + Across(otherSize) > acrossStart;
        }

        void Collect(Dictionary<AnchoredLayout, int> found, float edge, bool isBefore, int level) {
            foreach (var other in layouts) {
                if (found.ContainsKey(other) || !Beside(other))
                    continue;

                var otherStart = Along(other.Position);
                var otherEnd = otherStart + Along(other.Size!.Value);
                if (MathF.Abs((isBefore ? otherEnd : otherStart) - edge) >= 1)
                    continue;

                found[other] = level;
                Collect(found, isBefore ? otherStart : otherEnd, isBefore, level + 1);
            }
        }

        Collect(before, start, isBefore: true, level: 1);
        Collect(after, end, isBefore: false, level: 1);
        if (before.Count == 0 && after.Count == 0)
            return;

        var toBefore = (after.Count == 0) ? spare : (before.Count == 0) ? 0 : spare / 2;
        var toAfter = spare - toBefore;

        // Every level gets an even share, and those nearer the map move out of the way of the ones further out
        if (before.Count > 0) {
            var levels = before.Values.Max();
            var share = toBefore / levels;
            foreach (var (other, level) in before) {
                other.Position += AlongBy(share * (levels - level));
                other.Size += AlongBy(share);
            }
        }

        if (after.Count > 0) {
            var levels = after.Values.Max();
            var share = toAfter / levels;
            foreach (var (other, level) in after) {
                other.Position -= AlongBy(share * (levels - level + 1));
                other.Size += AlongBy(share);
            }
        }

        fitting.Position += AlongBy(toBefore);
        fitting.Size = size - AlongBy(spare);
    }

    /// <summary>
    /// Where an anchored control goes in its window, the way BYOND lays it out: each corner keeps its distance
    /// from the point it's anchored to as the window resizes.
    /// </summary>
    /// <param name="pos">The control's pos, as the DMF or its last winset gave it</param>
    /// <param name="size">
    /// The control's size, as the DMF or its last winset gave it. A 0 reaches to the edge of
    /// <paramref name="anchorSpace"/>, e.g. a winset of "pos=0,30;size=0x0" fills everything below y=30.
    /// </param>
    /// <param name="anchor1">The anchor of the control's top-left corner, in percent of the window</param>
    /// <param name="anchor2">The anchor of its bottom-right corner, or null if it keeps its size</param>
    /// <param name="anchorSpace">
    /// The size of the window that <paramref name="pos"/> and <paramref name="size"/> were given in:
    /// its DMF size, or its size at the time they were winset
    /// </param>
    /// <param name="windowSize">The size of the window now</param>
    /// <returns>The control's top-left corner, and its new size if it has an <paramref name="anchor2"/></returns>
    public static (Vector2 Position, Vector2? Size) CalculateAnchoredLayout(Vector2i pos, Vector2i size,
        Vector2i anchor1, Vector2i? anchor2, Vector2i anchorSpace, Vector2 windowSize) {
        if (size.X == 0)
            size.X = Math.Max(anchorSpace.X - pos.X, 0);
        if (size.Y == 0)
            size.Y = Math.Max(anchorSpace.Y - pos.Y, 0);

        var offset1X = pos.X - (anchorSpace.X * anchor1.X / 100f);
        var offset1Y = pos.Y - (anchorSpace.Y * anchor1.Y / 100f);
        var left = (windowSize.X * anchor1.X / 100f) + offset1X;
        var top = (windowSize.Y * anchor1.Y / 100f) + offset1Y;
        var position = new Vector2(Math.Max(left, 0), Math.Max(top, 0));
        if (anchor2 is not { } a2)
            return (position, null);

        var offset2X = (pos.X + size.X) - (anchorSpace.X * a2.X / 100f);
        var offset2Y = (pos.Y + size.Y) - (anchorSpace.Y * a2.Y / 100f);
        var width = (windowSize.X * a2.X / 100f) + offset2X - left;
        var height = (windowSize.Y * a2.Y / 100f) + offset2Y - top;

        return (position, new Vector2(Math.Max(width, 0), Math.Max(height, 0)));
    }

    /// <summary>
    /// The window's current size, in the same units as the pos and size of its controls
    /// </summary>
    private Vector2i CanvasSize => new((int)MathF.Round(_canvas.Width), (int)MathF.Round(_canvas.Height));

    /// <summary>
    /// Updates the control's anchoring position to the window's current size.
    /// Also updates other controls' anchoring position if they have a size of 0.
    /// </summary>
    /// <param name="control">The control triggering the anchor update</param>
    public void UpdateAnchorPosition(InterfaceControl control) {
        // The window may have been given a size that it hasn't been laid out at yet
        EnsureLaidOut();

        // Not PixelSize: anchoring compares this to the canvas's Size, so at a UI scale other than 1
        // a control would jump away from the pos it was just winset to
        var canvasSize = CanvasSize;
        control.AnchorPosition = canvasSize;

        // Also update the anchor position for anything with a size of 0
        foreach (var child in ChildControls) {
            if (child.UIElement.SetWidth == 0)
                child.AnchorPosition = child.AnchorPosition with {X = canvasSize.X + child.Size.X};
            if (child.UIElement.SetHeight == 0)
                child.AnchorPosition = child.AnchorPosition with {Y = canvasSize.Y + child.Size.Y};
        }

        UpdateAnchors();
    }

    private void UpdateWindowAttributes((OSWindow? osWindow, IClydeWindow? clydeWindow) windowRoot) {
        // TODO: this would probably be cleaner if an OSWindow for MainWindow was available.
        var (osWindow, clydeWindow) = windowRoot;

        if (osWindow == null && clydeWindow == null) {
            // The engine updates, draws and waits for every OS window each frame, even a hidden one, so a window only gets
            // one once it's shown (see also EnsureOSWindow). The default window gets the client's main window.
            if (WindowDescriptor.IsVisible.Value && CanGetOSWindow)
                CreateWindow(); // Calls this again
            return;
        }

        if (osWindow != null) osWindow.Title = Title;
        else if (clydeWindow != null) clydeWindow.Title = GetMainTitle();

        WindowRoot? root = null;
        if (osWindow?.Window != null)
            root = _uiMgr.GetWindowRoot(osWindow.Window);
        else if (clydeWindow != null)
            root = _uiMgr.GetWindowRoot(clydeWindow);

        if (root != null) {
            root.BackgroundColor = (WindowDescriptor.BackgroundColor.Value != Color.Transparent)
                ? WindowDescriptor.BackgroundColor.Value
                : DreamStylesheet.DefaultBackgroundColor;
        }

        if (osWindow != null && osWindow.ClydeWindow != null) {
            if (WindowDescriptor.IsVisible.Value)
                osWindow.ClydeWindow.IsVisible = true;
            else
                _mainWindowFocus.Hide(osWindow.ClydeWindow);

            if (osWindow.ClydeWindow.IsVisible && _sizeWhenShown is { } size) {
                _sizeWhenShown = null;
                osWindow.ClydeWindow.Size = size;
            }
        } else if (clydeWindow != null) {
            clydeWindow.IsVisible = WindowDescriptor.IsVisible.Value;
        }
    }

    public void CreateChildControls() {
        foreach (ControlDescriptor controlDescriptor in WindowDescriptor.ControlDescriptors) {
            AddChild(controlDescriptor);
        }
    }

    public override void AddChild(ElementDescriptor descriptor) {
        if (descriptor is not ControlDescriptor controlDescriptor)
            throw new Exception($"Attempted to add {descriptor} to a window, but it was not a control");
        if (controlDescriptor is WindowDescriptor)
            throw new Exception("Cannot add a window to a window");

        InterfaceControl control = controlDescriptor switch {
            ControlDescriptorChild => new ControlChild(controlDescriptor, this),
            ControlDescriptorInput => new ControlInput(controlDescriptor, this),
            ControlDescriptorButton => new ControlButton(controlDescriptor, this),
            ControlDescriptorOutput => new ControlOutput(controlDescriptor, this),
            ControlDescriptorInfo => new ControlInfo(controlDescriptor, this),
            ControlDescriptorMap => new ControlMap(controlDescriptor, this),
            ControlDescriptorBrowser => new ControlBrowser(controlDescriptor, this),
            ControlDescriptorLabel => new ControlLabel(controlDescriptor, this),
            ControlDescriptorGrid => new ControlGrid(controlDescriptor, this),
            ControlDescriptorTab => new ControlTab(controlDescriptor, this),
            ControlDescriptorBar => new ControlBar(controlDescriptor, this),
            _ => throw new Exception($"Invalid descriptor {controlDescriptor.GetType()}")
        };

        // Can't have out-of-order components, so make sure they're ordered properly
        if (ChildControls.Count > 0) {
            var prevPos = ChildControls[^1].Pos;
            var curPos = control.Pos;
            if (prevPos.X <= curPos.X && prevPos.Y <= curPos.Y)
                ChildControls.Add(control);
            else {
                // BYOND doesn't care what order a window's elements are defined in
                _sawmill.Debug($"Out of order component {control.Id}, reordering it by position.");

                int i = 0;
                while (i < ChildControls.Count) {
                    prevPos = ChildControls[i].Pos;
                    if (prevPos.X <= curPos.X && prevPos.Y <= curPos.Y)
                        i++;
                    else
                        break;
                }

                ChildControls.Insert(i, control);
            }
        } else
            ChildControls.Add(control);

        _canvas.Children.Add(control.UIElement);
    }

    /// <summary>
    /// Takes a control out of this window, as winset(usr, id, "parent=") does
    /// </summary>
    public void RemoveChild(InterfaceControl control) {
        if (!ChildControls.Remove(control))
            return;

        // Or the window would make it again when it's next opened
        var id = control.Id.Value;
        WindowDescriptor.ControlDescriptors.RemoveAll(descriptor => descriptor.Id.Value == id);

        _canvas.Children.Remove(control.UIElement);
        control.Shutdown();
    }

    // Because of how windows are not always real windows,
    // UIControl contains the *contents* of the window, not the actual OS window itself.
    protected override Control CreateUIElement() {
        // The background panel paints the window's background-color, which matters for panes (they have no OS window)
        var container = new WindowContents(this) {
            RectClipContent = true,
            Children = {
                new BoxContainer {
                    Orientation = BoxContainer.LayoutOrientation.Vertical,
                    Children = {
                        (_menuContainer = new PanelContainer {
                            PanelOverride = new StyleBoxFlat(Color.White),
                            HorizontalExpand = true
                        }),
                        (_canvas = new LayoutContainer {
                            InheritChildMeasure = false,
                            VerticalExpand = true
                        }),
                        (_statusBar = new PanelContainer {
                            Visible = false,
                            SetHeight = StatusBarHeight,
                            Children = {
                                (_statusLabel = new Label {
                                    ClipText = true,
                                    Margin = new Thickness(4, 0),
                                    StyleClasses = { DreamStylesheet.StyleClassStatusBar }
                                })
                            }
                        })
                    }
                }
            }
        };

        _background = container;

        _canvas.OnResized += CanvasOnResized;

        return container;
    }

    private void CanvasOnResized() {
        UpdateAnchors();
        OutermostWindow._movedControls = true;
    }

    public override bool TryGetProperty(string property, [NotNullWhen(true)] out IDMFProperty? value) {
        switch (property) {
            case "size": // ControlWindow has its own getter for this because it doesn't use SetSize
                EnsureLaidOut();
                // Without the status bar, like the size the window is given
                value = new DMFPropertySize(UIElement.Size - new Vector2(0, _statusBar.Visible ? StatusBarHeight : 0));
                return true;
            case "inner-size":
                EnsureLaidOut();
                value = new DMFPropertySize((int)_canvas.Width, (int)_canvas.Height);
                return true;
            case "outer-size":
                EnsureLaidOut();
                if (_myWindow.osWindow is not null) {
                    value = new DMFPropertySize((int)_myWindow.osWindow.Width, (int)_myWindow.osWindow.Height);
                    return true;
                } else if (_myWindow.clydeWindow is not null) {
                    value = new DMFPropertySize(_myWindow.clydeWindow.Size);
                    return true;
                } else {
                    value = new DMFPropertySize(UIElement.Size);
                    return true;
                }
            case "is-minimized":
                if (_myWindow.osWindow?.ClydeWindow != null) {
                    value = new DMFPropertyBool(_myWindow.osWindow.ClydeWindow.IsMinimized);
                    return true;
                } else if (_myWindow.clydeWindow is not null) {
                    value = new DMFPropertyBool(_myWindow.clydeWindow.IsMinimized);
                    return true;
                } else {
                    value = new DMFPropertyBool(false);
                    return true;
                }
            case "is-maximized": //TODO this is currently "not isMinimised" because RT doesn't expose a maximised check
                if (_myWindow.osWindow?.ClydeWindow != null) {
                    value = new DMFPropertyBool(!_myWindow.osWindow.ClydeWindow.IsMinimized);
                    return true;
                } else if (_myWindow.clydeWindow is not null) {
                    value = new DMFPropertyBool(!_myWindow.clydeWindow.IsMinimized);
                    return true;
                } else {
                    value = new DMFPropertyBool(false);
                    return true;
                }
            default:
                return base.TryGetProperty(property, out value);
        }
    }

    public override void SetProperty(string property, string value, bool manualWinset = false) {
        switch (property) {
            case "size":
                if (_myWindow.osWindow is {ClydeWindow: { } clydeWindow}) {
                    var size = new DMFPropertySize(value);
                    var uiScale = _myWindow.osWindow.UIScale;
                    size.X = (int)(size.X * uiScale); // TODO: RT should probably do this itself
                    size.Y = (int)((size.Y + (_statusBar.Visible ? StatusBarHeight : 0)) * uiScale);
                    ResizeWindow(_myWindow.osWindow, clydeWindow, size.Vector);
                } else if (_myWindow.clydeWindow == null) {
                    if (manualWinset)
                        EnsureLaidOut(); // A CHILD's locked pane keeps the size it had before

                    _sizeToOpenAt = new DMFPropertySize(value).Vector;
                    InvalidateStack();
                }

                return;
            case "pos":
                // TODO: RT offers no ability to position windows
                return;
            case "flash":
                var flashes = (int)new DMFPropertyNum(value).Value;
                if (flashes != 0)
                    Flash(flashes);

                return;
        }

        base.SetProperty(property, value, manualWinset);
    }

    /// <summary>
    /// Flashes the game's icon on the taskbar until its window is focused, unless the player is already looking at this one.
    /// A pane that's a tab of an info control (pane-tabs), or in one, flashes that tab instead, which BYOND doesn't have.
    /// </summary>
    /// <remarks>
    /// The engine can't count flashes or stop them, and only flashes the main window. The others have no icon of their own.
    /// </remarks>
    private void Flash(int times) {
        if (WindowDescriptor.IsPane.Value) {
            PaneTab.Showing(UIElement)?.Flash(times);
            return;
        }

        if (GetClydeWindow() is not { IsFocused: false })
            return;

        _clyde.RequestWindowAttention();
    }

    /// <summary>
    /// Shows what the mouse is over in the status bar, and runs on-status.
    /// A pane's status is also that of each window it's in, from the inside out.
    /// </summary>
    public void SetStatus(string status) {
        for (Control? control = UIElement; control != null; control = control.Parent) {
            if (control is WindowContents contents)
                contents.OwnerWindow.SetOwnStatus(status);
        }
    }

    /// <summary>Clears the status bar, unless it shows something else by now</summary>
    public void ClearStatus(string status) {
        if (_currentStatus == status)
            SetStatus(string.Empty);
    }

    private void SetOwnStatus(string status) {
        if (_currentStatus == status)
            return;

        _currentStatus = status;
        _statusLabel.Text = status;

        var onStatusCommand = WindowDescriptor.OnStatus.AsRaw();
        if (string.IsNullOrWhiteSpace(onStatusCommand))
            return;

        onStatusCommand = onStatusCommand.Replace("[[*]]", new DMFPropertyString(status).AsArg());
        InterfaceManager.RunCommand(onStatusCommand);
    }

    /// <summary>
    /// The <see cref="Control"/> of a window, so that the windows a control is in can be found from its parents
    /// </summary>
    private sealed class WindowContents(ControlWindow window) : PanelContainer {
        public readonly ControlWindow OwnerWindow = window;
    }
}
