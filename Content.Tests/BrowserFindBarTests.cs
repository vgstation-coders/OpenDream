using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls.UI;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Shared.IoC;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// The keys of the bar that searches a page. Searching takes a browser to test.
/// </summary>
[TestFixture, TestOf(typeof(BrowserFindBar))]
public sealed class BrowserFindBarTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    private readonly List<(string Text, int Step)> _searches = new();
    private bool? _closedByPlayer;

    private static Control StateRoot => IoCManager.Resolve<IUserInterfaceManager>().StateRoot;
    private static BrowserFindBar Bar => StateRoot.Children.OfType<BrowserFindBar>().Single();

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real one needs a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
    }

    [OneTimeSetUp]
    public void InitializeUserInterface() {
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        uiManager.GetType().GetMethod("InitializeTesting")!.Invoke(uiManager, null);
    }

    [SetUp]
    public void OpenBar() {
        _searches.Clear();
        _closedByPlayer = null;
        var bar = new BrowserFindBar();
        bar.Searching += (text, step) => _searches.Add((text, step));
        bar.Closed += byPlayer => _closedByPlayer = byPlayer;
        StateRoot.AddChild(bar);

        bar.Open();
        bar.Input.InsertAtCursor("abc");
        Assert.That(_searches, Is.EqualTo(new[] { ("", 0), ("abc", 0) }));
        _searches.Clear();
    }

    [TearDown]
    public void RemoveBar() => StateRoot.RemoveAllChildren();

    [TestCase(Keyboard.Key.Return, false, 1)]
    [TestCase(Keyboard.Key.Return, true, -1)]
    [TestCase(Keyboard.Key.NumpadEnter, false, 1)]
    [TestCase(Keyboard.Key.F3, false, 1)]
    [TestCase(Keyboard.Key.F3, true, -1)]
    public void KeysGoToNextMatch(Keyboard.Key key, bool shift, int step) {
        Assert.That(Press(key, shift: shift));
        Assert.That(_searches, Is.EqualTo(new[] { ("abc", step) }));
    }

    [Test]
    public void EscapeClosesIt() {
        Assert.That(Press(Keyboard.Key.Escape));
        Assert.That(_closedByPlayer, Is.True);
        Assert.That(Bar.Visible, Is.False);
    }

    // tgui shows its next interface in the same window
    [Test]
    public void ClosesWhenItsPageIsHidden() {
        var bar = Bar;
        StateRoot.RemoveChild(bar);
        var page = new Control { Children = { bar } };
        StateRoot.AddChild(page);
        bar.Open();
        _closedByPlayer = null;

        page.Visible = false;
        Assert.That(_closedByPlayer, Is.False);
        Assert.That(bar.Visible, Is.False);
    }

    [Test]
    public void KeysAreLeftAloneElsewhere() {
        Assert.That(Press(Keyboard.Key.F), Is.False); // Typed, unlike Ctrl+F
        Assert.That(Press(Keyboard.Key.F, control: true));

        Bar.Input.ReleaseKeyboardFocus();
        Assert.That(Press(Keyboard.Key.Return), Is.False);
        Assert.That(Press(Keyboard.Key.Escape), Is.False);
        Assert.That(Press(Keyboard.Key.F, control: true), Is.False);
        Assert.That(_searches, Is.Empty);
    }

    /// <returns>Whether the bar took it. If not, it goes on to what has the focus, and to macros.</returns>
    private static bool Press(Keyboard.Key key, bool shift = false, bool control = false) {
        var input = IoCManager.Resolve<IInputManager>();
        var args = new KeyEventArgs(key, false, false, control, shift, false, 0);
        input.KeyDown(args);
        input.KeyUp(new KeyEventArgs(key, false, false, control, shift, false, 0));
        return args.Handled;
    }
}
