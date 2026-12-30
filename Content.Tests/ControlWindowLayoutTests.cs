using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using OpenDreamClient.Interface.Controls.UI;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Serialization.Manager;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// Laying out a pane and its controls in a headless client, through winsets and resizes
/// </summary>
[TestFixture]
public sealed class ControlWindowLayoutTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real one needs a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
    }

    [OneTimeSetUp]
    public void InitializeManagers() {
        // Parsing the DMF and winsets both go through it, and RobustUnitTest leaves it uninitialized
        IoCManager.Resolve<ISerializationManager>().Initialize();

        // Makes the root control, which the mouse is looked up in
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        uiManager.GetType().GetMethod("InitializeTesting")!.Invoke(uiManager, null);
    }

    // An anchored control in a pane, like vgstation13's rpanewindow in its rpane
    private const string Skin = """
                                window "pane"
                                	elem "pane"
                                		type = MAIN
                                		pos = 0,0
                                		size = 640x480
                                		anchor1 = none
                                		anchor2 = none
                                		is-pane = true
                                	elem "bar"
                                		type = BAR
                                		pos = 0,0
                                		size = 640x480
                                		anchor1 = 0,0
                                		anchor2 = 100,100
                                """;

    private ControlWindow CreatePane() {
        var serializationManager = IoCManager.Resolve<ISerializationManager>();
        var parser = new DMFParser(new DMFLexer(Skin), serializationManager);
        var descriptor = parser.Interface().WindowDescriptors.Single();
        Assert.That(parser.Errors, Is.Empty);

        var window = new ControlWindow(descriptor);
        window.CreateChildControls();
        return window;
    }

    /// <summary>
    /// Lays the pane out at a size. Twice, because anchoring sizes the controls when the pane resizes,
    /// and those sizes take another layout pass to apply.
    /// </summary>
    private static void Layout(ControlWindow window, Vector2 size) {
        for (var i = 0; i < 2; i++) {
            // A running client re-lays out invalidated controls from the UI manager's queue, which a unit test has no frames for
            InvalidateLayout(window.UIElement);
            window.UIElement.Measure(size);
            window.UIElement.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
        }
    }

    private static void InvalidateLayout(Control control) {
        control.InvalidateMeasure();
        foreach (var child in control.Children)
            InvalidateLayout(child);
    }

    [Test]
    public void SizeZeroWinsetStillFillsThePaneAfterAResize() {
        var window = CreatePane();
        var bar = window.ChildControls.Single();

        // vgstation13's info on-show does this to rpanewindow, at whatever size the pane is then
        Layout(window, new Vector2(528, 672));
        bar.SetProperty("pos", "0,30", manualWinset: true);
        bar.SetProperty("size", "0x0", manualWinset: true);
        Layout(window, new Vector2(528, 672));

        Assert.That(bar.UIElement.Position, Is.EqualTo(new Vector2(0, 30)));
        Assert.That(bar.UIElement.Size, Is.EqualTo(new Vector2(528, 642)));

        // It used to become a fixed 640x450 here: a gap below it when the pane grew, cut off when it shrank
        foreach (var paneSize in new Vector2[] { new(900, 1320), new(400, 500) }) {
            Layout(window, paneSize);

            Assert.That(bar.UIElement.Position, Is.EqualTo(new Vector2(0, 30)), $"position in a {paneSize} pane");
            Assert.That(bar.UIElement.Size, Is.EqualTo(paneSize - new Vector2(0, 30)), $"size in a {paneSize} pane");
        }

        // The skin's own value is kept; winget still reports the real size
        Assert.That(bar.Size, Is.EqualTo(new DMFPropertySize(0, 0)));
        Assert.That(bar.TryGetProperty("size", out var size), Is.True);
        Assert.That(size, Is.EqualTo(new DMFPropertySize(400, 470)));
    }

    /// <summary>
    /// A window made as vgstation13's html_interface makes the RPD's: winclone(usr, "window", id) when the skin has no
    /// "window", then a size, then a control that fills it, all before the window system has reported the window's size
    /// </summary>
    [Test]
    public void ControlAddedToAClonedWindowFillsIt() {
        var serializationManager = IoCManager.Resolve<ISerializationManager>();
        var window = new ControlWindow(new WindowDescriptor("cloned") { StatusBar = new DMFPropertyBool(false) });
        var osWindow = window.CreateWindow();

        // It was infinite, which made the size of anything anchored in the window NaN. CEF aborts on a browser of that size.
        Assert.That(float.IsFinite(osWindow.SetWidth) && float.IsFinite(osWindow.SetHeight), Is.True, $"{osWindow.SetSize}");

        window.SetProperty("size", "700x500", manualWinset: true);

        window.AddChild(window.WindowDescriptor.CreateChildDescriptor(serializationManager, new Dictionary<string, string> {
            ["id"] = "label",
            ["type"] = "label",
            ["pos"] = "0,0",
            ["size"] = "700x500",
            ["anchor1"] = "0,0",
            ["anchor2"] = "100,100"
        })!);
        var label = window.ChildControls.Single();
        window.UpdateAnchorPosition(label); // As winset() does for a control it makes

        foreach (var windowSize in new Vector2[] { new(700, 500), new(900, 600), new(300, 200) }) {
            Layout(window, windowSize);

            Assert.That(label.UIElement.Position, Is.EqualTo(Vector2.Zero), $"position in a {windowSize} window");
            Assert.That(label.UIElement.Size, Is.EqualTo(windowSize), $"size in a {windowSize} window");
        }
    }

    /// <summary>
    /// A window that was closed is hidden, and keeps the size it was given for when it's shown again
    /// </summary>
    [Test]
    public void ClosedWindowIsHiddenAndKeepsItsSize() {
        var window = new ControlWindow(new WindowDescriptor("closed"));
        window.CreateWindow();
        window.SetProperty("size", "700x500", manualWinset: true);
        window.SetProperty("is-visible", "true", manualWinset: true);

        window.CloseChildWindow();
        Assert.That(window.WindowDescriptor.IsVisible.Value, Is.False);

        window.SetProperty("is-visible", "true", manualWinset: true);
        Assert.That(window.WindowDescriptor.IsVisible.Value, Is.True);
        Assert.That(window.CreateWindow().SetSize, Is.EqualTo(new Vector2(700, 500 + 19))); // The status bar goes below

        window.CloseChildWindow();
        Assert.That(window.CreateWindow().SetSize, Is.EqualTo(new Vector2(700, 500 + 19)), "It grew when it was closed again");
    }

    /// <summary>
    /// The engine spends time on every OS window each frame, hidden or not. The windows a skin declares hidden, like
    /// vgstation13's telecomms editor, get theirs when they're first shown, at the size they were given meanwhile.
    /// </summary>
    [Test]
    public void HiddenWindowGetsItsOSWindowOnceShown() {
        var window = new ControlWindow(new WindowDescriptor("hidden") {
            IsVisible = new DMFPropertyBool(false),
            Size = new DMFPropertySize(500, 400)
        });
        Assert.That(window.GetClydeWindow(), Is.Null);

        window.SetProperty("title", "Still hidden", manualWinset: true);
        window.SetProperty("size", "700x500", manualWinset: true);
        Assert.That(window.GetClydeWindow(), Is.Null);

        window.SetProperty("is-visible", "true", manualWinset: true);
        Assert.That(window.GetClydeWindow(), Is.Not.Null);
        Assert.That(window.CreateWindow().SetSize, Is.EqualTo(new Vector2(700, 500 + 19))); // The status bar goes below

        // Nor does it get another one while it's closed
        window.CloseChildWindow();
        window.SetProperty("title", "Closed", manualWinset: true);
        Assert.That(window.GetClydeWindow(), Is.Null);
    }

    private static ControlWindow CreateHiddenWindow() {
        return new ControlWindow(new WindowDescriptor("hidden") {
            IsVisible = new DMFPropertyBool(false),
            StatusBar = new DMFPropertyBool(false),
            Size = new DMFPropertySize(500, 400)
        });
    }

    private static InterfaceControl AddControl(ControlWindow window, string type, string pos, string size, string anchor1, string anchor2) {
        var serializationManager = IoCManager.Resolve<ISerializationManager>();
        window.AddChild(window.WindowDescriptor.CreateChildDescriptor(serializationManager, new Dictionary<string, string> {
            ["id"] = type,
            ["type"] = type,
            ["pos"] = pos,
            ["size"] = size,
            ["anchor1"] = anchor1,
            ["anchor2"] = anchor2
        })!);

        return window.ChildControls.Single();
    }

    private static string? Get(InterfaceControl control, string property) {
        return control.TryGetProperty(property, out var value) ? value.AsRaw() : null;
    }

    /// <summary>
    /// A window that was never shown has the sizes and positions that it will have, for whatever reads them: winget(),
    /// a page, or a [[size]] in a command. So does one that was closed. Neither needs an OS window for that.
    /// </summary>
    [Test]
    public void HiddenWindowIsLaidOutWhenItsLayoutIsRead() {
        var window = CreateHiddenWindow();
        var label = AddControl(window, "label", "250,200", "100x40", "50,50", "70,60");

        Assert.That(Get(window, "size"), Is.EqualTo("500x400"));
        Assert.That(Get(window, "inner-size"), Is.EqualTo("500x400"));
        Assert.That(Get(window, "outer-size"), Is.EqualTo("500x400"));
        Assert.That(Get(label, "pos"), Is.EqualTo("250,200"));

        window.SetProperty("size", "1000x800", manualWinset: true);
        Assert.That(Get(window, "size"), Is.EqualTo("1000x800"));
        Assert.That(Get(label, "pos"), Is.EqualTo("500,400"));
        Assert.That(Get(label, "size"), Is.EqualTo("200x80"));
        Assert.That(window.GetClydeWindow(), Is.Null);

        window.SetProperty("is-visible", "true", manualWinset: true);
        window.CloseChildWindow();
        window.SetProperty("size", "500x400", manualWinset: true);
        label.SetProperty("pos", "10,20", manualWinset: true);
        Assert.That(Get(window, "size"), Is.EqualTo("500x400"));
        Assert.That(Get(label, "pos"), Is.EqualTo("10,20"));
        Assert.That(window.GetClydeWindow(), Is.Null);
    }

    /// <summary>
    /// A control placed in a window that was never laid out is placed in the window as it will be, also in a pane in it
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void ControlIsPlacedInAWindowNotLaidOutYet(bool shown) {
        var window = CreateHiddenWindow();
        var child = AddControl(window, "label", "0,0", "500x400", "0,0", "100,100");
        var pane = CreatePane();
        child.UIElement.AddChild(pane.UIElement);
        var bar = pane.ChildControls.Single();

        window.SetProperty("size", "1000x800", manualWinset: true);
        if (shown)
            window.SetProperty("is-visible", "true", manualWinset: true);
        bar.SetProperty("size", "200x100", manualWinset: true);

        Assert.That(bar.AnchorPosition, Is.EqualTo(new Vector2i(1000, 800)));
        Assert.That(Get(bar, "size"), Is.EqualTo("200x100"));
        Assert.That(window.GetClydeWindow()?.IsVisible, shown ? Is.True : Is.Null);
    }

    /// <summary>
    /// The pane that a CHILD's lock names has the size it has at the skin's size of the window, whatever size it's opened at
    /// </summary>
    [Test]
    public void LockedPaneKeepsItsSizeInAWindowResizedWhileHidden() {
        var window = CreateHiddenWindow();
        var splitter = new Splitter { Vertical = true, SplitterPercentage = 0.4f, Lock = Splitter.LockMode.Left, Left = new Control(), Right = new Control() };
        AddControl(window, "label", "0,0", "500x400", "0,0", "100,100").UIElement.AddChild(splitter);

        window.SetProperty("size", "1000x800", manualWinset: true);
        window.EnsureLaidOut();

        Assert.That(splitter.SplitterPercentage, Is.EqualTo(0.2f).Within(0.001f));
    }

    /// <summary>
    /// The bar of a disabled CHILD leaves the mouse to what's under it. A drag that disabling interrupts still ends when
    /// the button is released, and the splitter doesn't follow the mouse once it's enabled again.
    /// </summary>
    [Test]
    public void DisabledSplitterCannotBeDragged() {
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        var splitter = new Splitter { Vertical = true, ShowSplitter = true, Left = new Control(), Right = new Control() };
        uiManager.RootControl.AddChild(splitter);
        try {
            splitter.Measure(new Vector2(400, 100));
            splitter.Arrange(UIBox2.FromDimensions(Vector2.Zero, new Vector2(400, 100)));
            var bar = uiManager.MouseGetControl(Pointer(200));
            Assert.That(bar?.Parent, Is.SameAs(splitter));

            Call("HandleCanFocusDown", Pointer(200), null);
            Call("KeyBindDown", new BoundKeyEventArgs(EngineKeyFunctions.UIClick, BoundKeyState.Down, Pointer(200), true));
            MoveMouse(240);
            Assert.That(splitter.SplitterPercentage, Is.EqualTo(0.6f).Within(0.001f));

            splitter.Disabled = true;
            Assert.That(uiManager.MouseGetControl(Pointer(200)), Is.Not.SameAs(bar).And.Not.SameAs(splitter));

            Call("KeyBindUp", new BoundKeyEventArgs(EngineKeyFunctions.UIClick, BoundKeyState.Up, Pointer(240), true));
            Call("HandleCanFocusUp");
            splitter.Disabled = false;
            Assert.That(uiManager.MouseGetControl(Pointer(200)), Is.SameAs(bar));

            MoveMouse(201);
            Assert.That(splitter.SplitterPercentage, Is.EqualTo(0.6f).Within(0.001f));
        } finally {
            splitter.Orphan();
        }

        ScreenCoordinates Pointer(float x) => new(new Vector2(x, 50), uiManager.RootControl.Window.Id);
        void MoveMouse(float x) => Call("MouseMove", new MouseMoveEventArgs(Vector2.Zero, Pointer(x)));
        // What the input manager calls, which only the engine can see
        void Call(string method, params object?[] args) => uiManager.GetType().GetMethod(method)!.Invoke(uiManager, args);
    }

    /// <summary>
    /// A pane that keeps its size in a CHILD's panes gets the one it's winset, as when the player collapses vgstation13's
    /// quick settings. The panes that share the rest get what it leaves, and its controls stay where they are in it.
    /// </summary>
    [Test]
    public void StackedPaneGetsTheSizeItsGiven() {
        var pane = CreatePane();
        var bar = pane.ChildControls.Single();
        bar.SetProperty("anchor2", "100,0");
        bar.SetProperty("pos", "0,10");
        bar.SetProperty("size", "640x26");
        var sharing = new ControlWindow(new WindowDescriptor("sharing") {
            IsPane = new DMFPropertyBool(true),
            StackWeight = new DMFPropertyNum(100)
        });
        var stack = new PaneStack();
        stack.SetPanes([pane, sharing]);

        foreach (var (given, height) in new[] { ("640x480", 480), ("640x46", 46), ("640x480", 480) }) {
            pane.SetProperty("size", given, manualWinset: true);
            Assert.That(stack.IsMeasureValid, Is.False, $"Not laid out again at {given}");

            for (var i = 0; i < 2; i++) {
                InvalidateLayout(stack);
                stack.Measure(new Vector2(400, 900));
                stack.Arrange(UIBox2.FromDimensions(Vector2.Zero, new Vector2(400, 900)));
            }

            Assert.That(pane.UIElement.Size, Is.EqualTo(new Vector2(400, height)));
            Assert.That(sharing.UIElement.Position, Is.EqualTo(new Vector2(0, height)));
            Assert.That(sharing.UIElement.Size, Is.EqualTo(new Vector2(400, 900 - height)));
            Assert.That(bar.UIElement.Position, Is.EqualTo(new Vector2(0, 10)));
            Assert.That(bar.UIElement.Size, Is.EqualTo(new Vector2(400, 26)));
        }
    }

    /// <summary>
    /// A page runs in a hidden window, so that gets its OS window, like the one it would have had when it was shown.
    /// One that was closed doesn't.
    /// </summary>
    [Test]
    public void HiddenWindowGetsItsOSWindowForAPage() {
        var window = CreateHiddenWindow();
        window.EnsureLaidOut();

        window.EnsureOSWindow();
        Assert.That(window.GetClydeWindow()?.IsVisible, Is.False);

        window.CloseChildWindow();
        window.EnsureOSWindow();
        Assert.That(window.GetClydeWindow(), Is.Null);
    }

    /// <summary>
    /// A map in a hidden window was never drawn, and has a view size nevertheless. If reading it fails, the winget() that
    /// asked for it never returns.
    /// </summary>
    [Test]
    public void HiddenMapHasAViewSize() {
        var viewport = new ScalingViewport { ViewportSize = new Vector2i(320, 320) };
        viewport.Measure(new Vector2(500, 400));
        viewport.Arrange(UIBox2.FromDimensions(Vector2.Zero, new Vector2(500, 400)));

        Assert.That(viewport.GetDrawBox().Size, Is.EqualTo(new Vector2i(400, 400)));
    }

    /// <summary>
    /// A window in a CHILD that the skin didn't make a pane stays there
    /// </summary>
    [Test]
    public void WindowInAChildKeepsItsContentsThere() {
        var window = new ControlWindow(new WindowDescriptor("embedded") { IsVisible = new DMFPropertyBool(false) });
        var child = new Control();
        child.AddChild(window.UIElement);

        window.EnsureLaidOut();
        window.EnsureOSWindow();
        window.SetProperty("is-visible", "true", manualWinset: true);

        Assert.That(window.GetClydeWindow(), Is.Null);
        Assert.That(window.UIElement.Parent, Is.SameAs(child));
    }

    /// <summary>
    /// The default window is shown in the client's main window, so it needs none of its own
    /// </summary>
    [Test]
    public void DefaultWindowGetsNoOSWindowOfItsOwn() {
        var window = new ControlWindow(new WindowDescriptor("main") { IsDefault = new DMFPropertyBool(true) });
        Assert.That(window.GetClydeWindow(), Is.Null);

        var mainWindow = IoCManager.Resolve<IClyde>().MainWindow;
        window.RegisterOnClydeWindow(mainWindow);
        Assert.That(window.GetClydeWindow(), Is.SameAs(mainWindow));
    }

    /// <summary>
    /// A window that already has an OS window can still be moved to the client's main one. It has to stay visible.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void WindowMovedToTheMainWindowKeepsItsVisibility(bool isVisible) {
        var mainWindow = IoCManager.Resolve<IClyde>().MainWindow;
        var window = new ControlWindow(new WindowDescriptor("main") { IsVisible = new DMFPropertyBool(isVisible) });
        window.CreateWindow();

        window.RegisterOnClydeWindow(mainWindow);

        Assert.That(window.WindowDescriptor.IsVisible.Value, Is.EqualTo(isVisible));
        Assert.That(mainWindow.IsVisible, Is.EqualTo(isVisible));
    }

    [Test]
    public void RemovedControlLeavesThePane() {
        var window = CreatePane();
        var serializationManager = IoCManager.Resolve<ISerializationManager>();

        // As winset(usr, "label1", "parent=pane;type=label;pos=10.5,20.25;size=100.75x50.5") makes it
        var descriptor = window.WindowDescriptor.CreateChildDescriptor(serializationManager, new Dictionary<string, string> {
            ["id"] = "label1",
            ["type"] = "label",
            ["pos"] = "10.5,20.25",
            ["size"] = "100.75x50.5"
        });
        window.AddChild(descriptor!);

        var label = window.ChildControls.Single(control => control.Id.Value == "label1");
        Assert.That(label.Pos, Is.EqualTo(new DMFPropertyPos(10, 20)));
        Assert.That(label.Size, Is.EqualTo(new DMFPropertySize(100, 50)));
        Assert.That(label.UIElement.Parent, Is.Not.Null);
        Assert.That(label.Window, Is.SameAs(window));

        // As winset(usr, "label1", "parent=") takes it out
        window.RemoveChild(label);

        Assert.That(window.ChildControls.Select(control => control.Id.Value), Is.EqualTo(new[] { "bar" }));
        Assert.That(label.UIElement.Parent, Is.Null);

        // Reopening the window doesn't make it again
        Assert.That(window.WindowDescriptor.ControlDescriptors.Select(control => control.Id.Value), Is.EqualTo(new[] { "bar" }));
    }
}
