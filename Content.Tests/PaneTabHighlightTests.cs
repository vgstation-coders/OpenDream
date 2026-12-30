using System.Linq;
using System.Numerics;
using Moq;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using OpenDreamShared.Interface.DMF;
using OpenDreamShared.Network.Messages;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.IoC;
using Robust.Shared.Network;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// A pane that's a tab of an info control has its tab highlighted when there's new text in it, and flashed by a winset
/// of its flash, as vgstation13 does with its Special tab for messages from admins
/// </summary>
[TestFixture]
public sealed class PaneTabHighlightTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    private const string Skin = """
                                window "infowindow"
                                	elem "infowindow"
                                		type = MAIN
                                		size = 640x480
                                		is-pane = true
                                	elem "info"
                                		type = INFO
                                		size = 640x480
                                		anchor1 = 0,0
                                		anchor2 = 100,100
                                		pane-tabs = "special"
                                window "special"
                                	elem "special"
                                		type = MAIN
                                		size = 640x480
                                		title = "Special"
                                		is-pane = true
                                	elem "messages"
                                		type = OUTPUT
                                		size = 640x480
                                """;

    private ControlInfo _info = default!;
    private ControlWindow _pane = default!;
    private ControlOutput _output = default!;
    private PaneTab _tab = default!;

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real ones need a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
        IoCManager.RegisterInstance<IClientNetManager>(new Mock<IClientNetManager>().Object, true);
    }

    [OneTimeSetUp]
    public void Setup() {
        // RobustUnitTest leaves it uninitialized
        IoCManager.Resolve<ISerializationManager>().Initialize();

        // An empty one, as there's nothing to load it with
        IoCManager.Resolve<IResourceCache>().CacheResource("/Textures/Interface/PanelBorder.png", new TextureResource());

        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        uiManager.InitializeTesting();
        uiManager.Stylesheet = new Stylesheet([]);
    }

    [SetUp]
    public void CreateInfo() {
        var parser = new DMFParser(new DMFLexer(Skin), IoCManager.Resolve<ISerializationManager>());
        var windows = parser.Interface().WindowDescriptors.Select(descriptor => new ControlWindow(descriptor)).ToArray();
        _pane = windows[1];
        IoCManager.Resolve<IDreamInterfaceManager>().Windows["special"] = _pane;
        foreach (var window in windows)
            window.CreateChildControls();

        _info = (ControlInfo)windows[0].ChildControls.Single();
        _output = (ControlOutput)_pane.ChildControls.Single();
        _tab = (PaneTab)_pane.UIElement.Parent!;

        windows[0].UIElement.SetSize = new Vector2(400, 300);
        IoCManager.Resolve<IUserInterfaceManager>().RootControl.AddChild(windows[0].UIElement);
        _info.UpdateStatPanels(new MsgUpdateStatPanels(new() { ["Status"] = [] }));
        Pass(0f);
    }

    [TearDown]
    public void RemoveInfo() {
        IoCManager.Resolve<IUserInterfaceManager>().RootControl.RemoveAllChildren();
    }

    private static void Pass(float seconds) {
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        uiManager.GetType().GetMethod("FrameUpdate")!.Invoke(uiManager, [new FrameEventArgs(seconds)]);
    }

    /// <returns>Whether the tab is highlighted at each half second from now</returns>
    private bool[] Watch(int halfSeconds) {
        return Enumerable.Range(0, halfSeconds).Select(_ => {
            var highlighted = _tab.IsHighlighted;
            Pass(0.5f);
            return highlighted;
        }).ToArray();
    }

    [Test]
    public void NewTextHighlightsUntilOpened() {
        Assert.That(_tab.IsHighlighted, Is.False);

        _output.Output("A prayer", null);
        Assert.That(Watch(4), Is.EqualTo(new[] { true, true, true, true }));

        _info.SelectStatPanel("Special");
        Pass(0.5f);
        Assert.That(_tab.IsHighlighted, Is.False, "It's on top");

        _output.Output("Another", null);
        _info.SelectStatPanel("Status");
        Assert.That(Watch(2), Is.EqualTo(new[] { false, false }), "It was on top when the text came");
    }

    [Test]
    public void FlashesUntilOpened() {
        _output.Output("A private message", null);
        _pane.SetProperty("flash", "1", manualWinset: true);
        Assert.That(Watch(6), Is.EqualTo(new[] { true, false, true, false, true, false }));

        _info.SelectStatPanel("Special");
        Pass(0.5f);
        _info.SelectStatPanel("Status");
        Assert.That(Watch(4), Is.EqualTo(new[] { false, false, false, false }));
    }

    /// <summary>vgstation13 opens the tab for a player that an admin messages</summary>
    [Test]
    public void FlashesThatManyTimesWhenOpen() {
        _output.Output("A private message", null);
        _info.SelectStatPanel("Special");
        _pane.SetProperty("flash", "2", manualWinset: true);
        Assert.That(Watch(6), Is.EqualTo(new[] { true, false, true, false, false, false }));
    }
}
