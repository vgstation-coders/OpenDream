using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Moq;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.WebView;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.UnitTesting;
using Key = Robust.Client.Input.Keyboard.Key;

namespace Content.Tests;

/// <summary>
/// Pages can tell which key was pressed. What a page's script does takes a browser to test, so these only cover what it's told.
/// </summary>
[TestFixture, TestOf(typeof(BrowserKeys))]
public sealed class BrowserKeysTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    private IUserInterfaceManager _uiManager = default!;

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

    [TearDown]
    public void ClosePage() => _uiManager.StateRoot.RemoveAllChildren();

    [Test]
    public void EveryPageGetsKeyCodes() {
        var page = ControlBrowser.AddScripts("<html><body></body></html>", "");

        Assert.That(page, Does.Contain(BrowserKeys.PageScript));
        Assert.That(BrowserKeys.PageScript, Does.Contain("get('code'").And.Contain("get('repeat'")
            .And.Contain("124:['ShiftRight',16,true,'']").And.Contain("121:['CapsLock',20,false,'CapsLock']")
            .And.Contain("111:['AltRight',18,true,'AltGraph']"));
    }

    /// <summary>
    /// A page hears of two releases before a key that it can't tell from its keyCode. Each has a press that's handled
    /// already, which goes to no one but makes the macros leave the release alone.
    /// </summary>
    [TestCase(Key.Shift, 229, Key.F13)]
    [TestCase(Key.Control, 228, Key.F14)]
    [TestCase(Key.Alt, 230, Key.F15)]
    [TestCase(Key.Return, 88, Key.Pause)]
    [TestCase(Key.CapsLock, 57, Key.F10)]
    [TestCase(Key.F24, 115, Key.F9)]
    [TestCase(Key.Shift, 225, null)]
    [TestCase(Key.Return, 40, null)]
    [TestCase(Key.A, 4, null)]
    public void PageHearsWhichKeyComesNext(Key key, int scanCode, Key? sign) {
        var heard = new List<(Key, KeyEventType, bool)>();
        var inputManager = new Mock<IInputManager>();
        inputManager.Setup(mock => mock.KeyDown(It.IsAny<KeyEventArgs>())).Callback((KeyEventArgs args) => heard.Add((args.Key, KeyEventType.Down, args.Handled)));
        inputManager.Setup(mock => mock.KeyUp(It.IsAny<KeyEventArgs>())).Callback((KeyEventArgs args) => heard.Add((args.Key, KeyEventType.Up, args.Handled)));
        BrowserKeys.Initialize(inputManager.Object, _uiManager);

        Press();
        Assert.That(heard, Is.Empty); // The keys don't go to a page

        GiveKeysToPage();
        Press();
        Assert.That(heard, Is.EqualTo(sign is { } name
            ? new[] {
                (Key.MouseButton9, KeyEventType.Down, true), (Key.MouseButton9, KeyEventType.Up, false),
                (name, KeyEventType.Down, true), (name, KeyEventType.Up, false)
            }
            : []));

        if (sign is not { } held)
            return;

        heard.Clear();
        inputManager.Setup(mock => mock.IsKeyDown(held)).Returns(true);
        Press();
        Assert.That(heard, Is.Empty); // It would let go of that key

        void Press() => inputManager.Raise(mock => mock.FirstChanceOnKeyEvent += null,
            new KeyEventArgs(key, false, false, false, false, false, scanCode), KeyEventType.Down);
    }

    /// <summary>
    /// The right Alt is an AltGr on most layouts other than the US one
    /// </summary>
    [TestCase("", "", false, Key.F15)]
    [TestCase("Q", "Q", false, Key.F15)]
    [TestCase("Q", "input-key-Q", false, Key.F15)] // The engine doesn't know the label
    [TestCase("Q", "A", false, Key.NumpadDivide)] // French
    [TestCase("BackSlash", "#", false, Key.NumpadDivide)] // British
    [TestCase("", "", true, Key.NumpadDivide)] // The engine can tell on Linux
    [TestCase("", "", true, Key.F15, true)] // On Windows, that's a Ctrl that's held as well
    [TestCase("Q", "A", true, Key.NumpadDivide, true)]
    public void PageHearsWhetherTheRightAltIsAltGr(string labelledKey, string label, bool engineTells, Key sign, bool onWindows = false) {
        var engineKnows = BrowserKeys.EngineKnowsAltGr;
        BrowserKeys.EngineKnowsAltGr = !onWindows;
        var heard = new List<Key>();
        var inputManager = new Mock<IInputManager>();
        inputManager.Setup(mock => mock.GetKeyName(It.IsAny<Key>())).Returns((Key key) => key.ToString() == labelledKey ? label : "");
        inputManager.Setup(mock => mock.KeyUp(It.IsAny<KeyEventArgs>())).Callback((KeyEventArgs args) => heard.Add(args.Key));
        BrowserKeys.Initialize(inputManager.Object, _uiManager);
        GiveKeysToPage();

        foreach (var scanCode in new[] { 226, 230 }) // The left one is an Alt everywhere
            inputManager.Raise(mock => mock.FirstChanceOnKeyEvent += null,
                new KeyEventArgs(Key.Alt, false, true, false, false, false, scanCode, altGr: engineTells), KeyEventType.Down);

        BrowserKeys.EngineKnowsAltGr = engineKnows;
        Assert.That(heard, Is.EqualTo(new[] { BrowserKeys.Escape, sign }));
    }

    /// <summary>
    /// If this fails after an update of RT, it may give pages more of the keys by itself
    /// </summary>
    [Test]
    public void KeyCodesAreTheOnesTheEngineSends() {
        var control = typeof(WebViewControl).Assembly.GetType("Robust.Client.WebView.Cef.WebViewManagerCef+ControlImpl")!;
        var keyMap = (IDictionary)control.GetField("KeyMap", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

        Assert.That(keyMap.Contains(BrowserKeys.Escape), Is.False);
        foreach (var key in BrowserKeys.WithoutKeyCode.Keys)
            Assert.That(keyMap.Contains(key), Is.False, $"{key}");

        var names = BrowserKeys.AllNamed.ToList();
        foreach (var name in names)
            Assert.That((int)keyMap[name.Sign.Key]!, Is.EqualTo(name.Sign.KeyCode), name.Code);
        Assert.That(names.Select(name => name.Sign.Key), Is.Unique);
    }

    private void GiveKeysToPage() {
        var page = new WebViewControl { CanKeyboardFocus = true };
        _uiManager.StateRoot.AddChild(page);
        page.GrabKeyboardFocus();
    }
}
