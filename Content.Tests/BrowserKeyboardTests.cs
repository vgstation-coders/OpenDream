using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Moq;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using OpenDreamShared.Interface.Descriptors;
using OpenDreamShared.Interface.DMF;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.WebView;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Serialization.Manager;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// A page in a window of its own gets the keyboard without being clicked, and one in the main window doesn't.
/// What a page's script says takes a browser to test, so these say it themselves.
/// </summary>
[TestFixture, TestOf(typeof(ControlBrowser))]
public sealed class BrowserKeyboardTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    private int _lastId = 4000;
    private IUserInterfaceManager _uiManager = default!;
    private ControlBrowser _browser = default!;
    private IClydeWindow _window = default!;
    private bool _takesText;
    private bool _isInFront;

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real one needs a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
    }

    [OneTimeSetUp]
    public void Initialize() {
        IoCManager.Resolve<ISerializationManager>().Initialize();
        _uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        _uiManager.GetType().GetMethod("InitializeTesting")!.Invoke(_uiManager, null);

        // The engine only makes this for a whole client. Headless, its browsers show nothing and run no scripts.
        var webViewManager = Activator.CreateInstance(typeof(WebViewControl).Assembly.GetType("Robust.Client.WebView.WebViewManager")!)!;
        var preInitialize = webViewManager.GetType().GetMethod("PreInitialize")!;
        preInitialize.Invoke(webViewManager, [IoCManager.Instance, Enum.Parse(preInitialize.GetParameters()[1].ParameterType, "Headless")]);
        IoCManager.BuildGraph();
    }

    [SetUp]
    public void OpenWindow() {
        _uiManager.ReleaseKeyboardFocus();
        _takesText = _isInFront = false;
        (_browser, _window) = Open();
    }

    [TearDown]
    public void CloseWindow() {
        ChangeFocus(false);
        _browser.Shutdown();
    }

    [Test]
    public void PageGetsTheKeyboardWithItsWindow() {
        Assert.That(_uiManager.KeyboardFocused, Is.Null); // The window opened in the background

        ChangeFocus(true);
        Assert.That(PageHasKeyboard, Is.True);

        ChangeFocus(false);
        Assert.That(_uiManager.KeyboardFocused, Is.Null);
    }

    [Test]
    public void HiddenPageTakesNothing() {
        _browser.UIElement.Visible = false;
        ChangeFocus(true);

        Assert.That(_uiManager.KeyboardFocused, Is.Null);
    }

    [Test]
    public void ExplicitFocusSkipsHiddenPage([Values] bool inFront) {
        _isInFront = inFront;
        _browser.UIElement.Visible = false;
        var field = new LineEdit();
        var root = inFront ? _uiManager.GetWindowRoot(_window)! : _uiManager.RootControl;
        root.AddChild(field);
        field.GrabKeyboardFocus();

        try {
            _browser.SetProperty("focus", "true");
            Assert.That(_uiManager.KeyboardFocused, Is.SameAs(field));
        } finally {
            field.Orphan();
        }
    }

    [Test]
    public void PageHiddenBeforeItsWindowGetsFocusTakesNothing() {
        _browser.SetProperty("focus", "true");
        Mock.Get(_window).SetupGet(window => window.IsVisible).Returns(false);
        ChangeFocus(true);

        Assert.That(_uiManager.KeyboardFocused, Is.Null);
    }

    [TestCase("opening", false)]
    [TestCase("opening", true)]
    [TestCase("returning", false)]
    [TestCase("returning", true)]
    [TestCase("in front", true)]
    public void ExplicitMapFocusLeavesKeysToMacrosUntilTheWindowReturns(string state, bool osHasFocus) {
        var window = _browser.Window!;
        window.AddChild(new ControlDescriptorMap {
            Id = new DMFPropertyString("map"),
            Type = new DMFPropertyString("MAP"),
            Size = new DMFPropertySize(100, 100)
        });
        var map = window.ChildControls.OfType<ControlMap>().Single();
        IoCManager.Resolve<MainWindowFocus>().WasShown(_window);
        if (state != "opening") {
            _isInFront = true;
            ChangeFocus(true);
            Assert.That(PageHasKeyboard, Is.True);
            if (state == "returning") {
                _isInFront = false;
                ChangeFocus(false); // The engine will restore the page when the window returns
            }
        }

        _isInFront = osHasFocus; // The window's own focus can change before the engine delivers its event
        map.SetProperty("focus", "true");
        if (state != "in front") {
            _isInFront = true;
            ChangeFocus(true);
        }

        _browser.OnPageTextInput(true);
        Assert.That(_uiManager.KeyboardFocused, Is.Null);
        Assert.That(_takesText, Is.False);

        ChangeFocus(false);
        ChangeFocus(true);
        Assert.That(PageHasKeyboard, Is.True);
    }

    [Test]
    public void PageInTheMainWindowTakesNothing() {
        var clyde = new Mock<IClyde>();
        clyde.SetupGet(mock => mock.MainWindow).Returns(_window);
        typeof(ControlBrowser).GetField("_clyde", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(_browser, clyde.Object);

        ChangeFocus(true);
        _browser.OnPageTextInput(true);

        Assert.That(_uiManager.KeyboardFocused, Is.Null);
        Assert.That(_takesText, Is.False);
    }

    /// <summary>
    /// A winset with focus=true. Behind another window, the page gets the keyboard once its own has come to the front.
    /// </summary>
    [Test]
    public void PageGetsTheKeyboardWhenTheGameSaysSo([Values] bool isInFront) {
        _isInFront = isInFront;

        _browser.SetProperty("focus", "false");
        Assert.That(PageHasKeyboard, Is.False);

        _browser.SetProperty("focus", "true");
        Assert.That(PageHasKeyboard, Is.EqualTo(isInFront));

        ChangeFocus(true);
        Assert.That(PageHasKeyboard, Is.True);
    }

    [Test]
    public void TypingElsewhereInTheWindowGoesOn() {
        var textBox = new LineEdit();
        _uiManager.GetWindowRoot(_window)!.AddChild(textBox);
        ChangeFocus(true);
        textBox.GrabKeyboardFocus();
        ChangeFocus(false);
        ChangeFocus(true);

        Assert.That(_uiManager.KeyboardFocused, Is.EqualTo(textBox));
    }

    /// <summary>
    /// Without the window's text input, a text field would hear the keys but nothing would be typed in it
    /// </summary>
    [Test]
    public void TextFieldCanBeTypedIn() {
        ChangeFocus(true);
        Assert.That(_takesText, Is.False);

        _browser.OnPageTextInput(true);
        Assert.That(_takesText, Is.True);

        _browser.OnPageTextInput(false);
        Assert.That(_takesText, Is.False);
    }

    /// <summary>
    /// The engine doesn't take the keyboard from a control in the main window when the first other window opens
    /// </summary>
    [Test]
    public void TypingInAnotherWindowIsOver() {
        var otherWindow = Open().Item2;
        var textBox = new LineEdit();
        _uiManager.GetWindowRoot(otherWindow)!.AddChild(textBox);
        textBox.GrabKeyboardFocus();

        ChangeFocus(true);
        Assert.That(PageHasKeyboard, Is.True);
    }

    /// <summary>
    /// What had the focus in the page gets it back with the window. A prompt has the keyboard before the window below hears
    /// that it lost the focus, so typing in a page's text field stopped after one.
    /// </summary>
    [TestCase("prompt", true)]
    [TestCase("nothing", true)]
    [TestCase("text box beside it", false)]
    public void PageGetsItsFocusBack(string lostTo, bool getsIt) {
        _isInFront = true;
        ChangeFocus(true);
        CheckFocus();

        if (lostTo == "nothing") {
            _uiManager.ReleaseKeyboardFocus();
        } else {
            var textBox = new LineEdit();
            _uiManager.GetWindowRoot(lostTo == "prompt" ? Open().Item2 : _window)!.AddChild(textBox);
            textBox.GrabKeyboardFocus();
        }

        CheckFocus();
        Assert.That(typeof(ControlBrowser).GetField("_refocusOnReturn", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_browser), Is.EqualTo(getsIt));

        void CheckFocus() => typeof(ControlBrowser).GetMethod("CheckFocus", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(_browser, []);
    }

    [Test]
    public void EveryPageTellsWhetherItTakesText() {
        Assert.That(ControlBrowser.AddScripts("<html><body></body></html>", ""), Does.Contain("fetch('/opendream-text-input?'"));
    }

    private bool PageHasKeyboard => _uiManager.KeyboardFocused is WebViewControl page && page.Root?.Window == _window;

    /// <summary>In the order the client hears of it: the engine's UI first</summary>
    private void ChangeFocus(bool focused, IClydeWindow? window = null) {
        var args = new WindowFocusedEventArgs(focused, window ?? _window);

        foreach (var (type, target, name) in new (Type, object, string)[] {
                     (_uiManager.GetType(), _uiManager, "ClydeOnWindowFocused"),
                     (typeof(MainWindowFocus), IoCManager.Resolve<MainWindowFocus>(), "OnWindowFocused")
                 })
            type.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, [args]);
    }

    private (ControlBrowser, IClydeWindow) Open() {
        var element = new ControlWindow(new WindowDescriptor("popup", [
            new ControlDescriptorBrowser {
                Id = new DMFPropertyString("browser"),
                Type = new DMFPropertyString("BROWSER"),
                Size = new DMFPropertySize(100, 100)
            }
        ]));
        element.CreateChildControls();

        var window = new Mock<IClydeWindow>();
        window.SetupGet(mock => mock.Id).Returns(new WindowId(_lastId++));
        window.SetupGet(mock => mock.Size).Returns(new Vector2i(640, 480));
        window.SetupGet(mock => mock.RenderTarget.Size).Returns(new Vector2i(640, 480));
        window.SetupGet(mock => mock.ContentScale).Returns(Vector2.One);
        window.SetupGet(mock => mock.IsFocused).Returns(() => _isInFront);
        window.SetupGet(mock => mock.IsVisible).Returns(true);
        window.Setup(mock => mock.TextInputStart()).Callback(() => _takesText = true);
        window.Setup(mock => mock.TextInputStop()).Callback(() => _takesText = false);
        element.UIElement.Orphan();
        _uiManager.CreateWindowRoot(window.Object).AddChild(element.UIElement);

        return ((ControlBrowser)element.ChildControls.Single(), window.Object);
    }
}
