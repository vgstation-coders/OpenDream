using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using OpenDreamShared.Interface.DMF;
using Robust.Client.UserInterface;
using Robust.Shared.IoC;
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
    public void InitializeSerialization() {
        // Parsing the DMF and winsets both go through it, and RobustUnitTest leaves it uninitialized
        IoCManager.Resolve<ISerializationManager>().Initialize();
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
}
