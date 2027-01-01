using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Threading;
using Moq;
using NUnit.Framework;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls.UI;
using OpenDreamClient.Interface.Prompts;
using OpenDreamShared.Dream;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// The windows input() opens. What they do was measured with BYOND 516.1689.
/// </summary>
[TestFixture]
public sealed class PromptTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    private readonly List<(DreamValueType Type, object? Value)> _answers = new();

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real one needs a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
    }

    /// <summary>Gives the controls a font. ItemList needs one for its items.</summary>
    [OneTimeSetUp]
    public void InitializeUserInterface() {
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        uiManager.GetType().GetMethod("InitializeTesting")!.Invoke(uiManager, null);
    }

    /// <summary>Loads what draws the color prompt's sliders</summary>
    [OneTimeSetUp]
    public void InitializeColorPrompts() {
        ClientResources.Mount();

        IoCManager.Resolve<ISerializationManager>().Initialize();
        var prototypes = IoCManager.Resolve<IPrototypeManager>();
        prototypes.Initialize();
        prototypes.LoadString("""
                              - type: shader
                                id: ColorPicker
                                kind: canvas
                              """);
        prototypes.ResolveResults();

        DreamStylesheet.Make();
    }

    [SetUp]
    public void ClearAnswers() {
        _answers.Clear();
    }

    /// <summary>The default number is 100</summary>
    private LineEdit CreateNumberPrompt() =>
        GetLineEdit(new NumberPrompt("Title", "Message", "100", false, (type, value) => _answers.Add((type, value))));

    private static LineEdit GetLineEdit(PromptWindow prompt) => Descendants(prompt).OfType<LineEdit>().Single();

    private static IEnumerable<Control> Descendants(Control control) =>
        control.Children.SelectMany(child => Descendants(child).Prepend(child));

    private static void Type(LineEdit lineEdit, string text) {
        foreach (var character in text) {
            lineEdit.InsertAtCursor(character.ToString());
        }
    }

    [TestCase("50", 50f)]
    [TestCase("-1", -1f)]
    [TestCase(".5", 0.5f)]
    [TestCase("-.5", -0.5f)]
    [TestCase("1.5.2", 1.52f)]
    [TestCase("5a", 5f)]
    [TestCase("abc", 100f)]
    public void TypingReplacesTheDefaultNumber(string typed, float expected) {
        var lineEdit = CreateNumberPrompt();

        Type(lineEdit, typed);
        lineEdit.ForceSubmitText();

        Assert.That(_answers, Is.EqualTo(new[] { (DreamValueType.Num, (object)expected) }));
    }

    [TestCase("")]
    [TestCase("-")]
    [TestCase(".")]
    public void NumberPromptWaitsForNumber(string text) {
        var lineEdit = CreateNumberPrompt();

        lineEdit.Text = text;
        Assert.That(lineEdit.Text, Is.EqualTo(text));
        lineEdit.ForceSubmitText();
        Assert.That(_answers, Is.Empty);

        lineEdit.Text = "7";
        lineEdit.ForceSubmitText();
        Assert.That(_answers, Is.EqualTo(new[] { (DreamValueType.Num, (object)7f) }));
    }

    [Test]
    public void TypingReplacesTheDefaultText() {
        var lineEdit = GetLineEdit(new TextPrompt("Title", "Message", "hello", false, (type, value) => _answers.Add((type, value))));

        Type(lineEdit, "bye");
        lineEdit.ForceSubmitText();

        Assert.That(_answers, Is.EqualTo(new[] { (DreamValueType.Text, (object)"bye") }));
    }

    /// <summary>
    /// Text copied in Windows has "\r\n" line breaks, and the game gets "\n". In vgstation13 a pasted song's lines of 50
    /// characters, the most an instrument takes, were one too long.
    /// </summary>
    [Test]
    public void PastedLineBreaks() {
        var prompt = new MessagePrompt("Title", "Message", "default", true, (type, value) => _answers.Add((type, value)));

        Descendants(prompt).OfType<TextEdit>().Single().InsertAtCursor("BPM: 150\r\nC4,D4\r\n\r\nE4");
        Call(prompt, "ButtonClicked", "Ok");

        Assert.That(_answers, Is.EqualTo(new[] { (DreamValueType.Message, (object)"BPM: 150\nC4,D4\n\nE4") }));
    }

    /// <summary>
    /// The window is as high as what's in it needs, so a message of several lines left no room for a list without a height
    /// of its own. With vgstation13's bank security setting only the explanation showed, and nothing could be chosen.
    /// </summary>
    [Test]
    public void ListAndMultiLineTextKeepRoomForThemselves() {
        Control[] controls = [
            Descendants(new ListPrompt("Title", "Message", "", true, ["Zero", "One", "Two"], null)).OfType<ItemList>().Single(),
            Descendants(new MessagePrompt("Title", "Message", "", true, null)).OfType<TextEdit>().Single()
        ];

        foreach (var control in controls) {
            // They ask for no height at all themselves
            Assert.That(control.MinHeight, Is.GreaterThanOrEqualTo(72), control.GetType().Name);
        }
    }

    /// <summary>
    /// Cancelling a verb's argument doesn't run the verb, so leaving the argument out has its own button
    /// </summary>
    [TestCase("None", DreamValueType.Anything)]
    [TestCase("Cancel", DreamValueType.Null)]
    public void NoneIsNotCancel(string button, DreamValueType expected) {
        var prompt = new ListPrompt("Title", "Message", "", true, ["Zero"], (type, value) => _answers.Add((type, value)));

        prompt.AddNoneButton();
        Assert.That(Descendants(prompt).OfType<Button>().SelectMany(Descendants).OfType<Label>().Select(label => label.Text),
            Is.SupersetOf(new[] { "Ok", "Cancel", "None" }));

        typeof(PromptWindow).GetMethod("ButtonClicked", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(prompt, [button]);
        Assert.That(_answers, Is.EqualTo(new[] { (expected, (object?)null) }));
    }

    private ColorPrompt CreateColorPrompt(string defaultValue) =>
        new("Title", "Message", defaultValue, true, (type, value) => _answers.Add((type, value)));

    /// <summary>
    /// The color prompt had white text on the window's light background, and a box darker than the color in it
    /// </summary>
    [Test]
    public void ColorPromptIsReadableAndShowsItsColor() {
        var prompt = CreateColorPrompt("#7a7173");
        prompt.ForceRunStyleUpdate();

        var sliders = Descendants(prompt).OfType<ColorSelectorSliders>().Single();
        foreach (var label in Descendants(sliders).OfType<Label>()) {
            Assert.That(label.TryGetStyleProperty(Label.StylePropertyFontColor, out Color color), Is.True, label.Text);
            Assert.That(color, Is.EqualTo(Color.Black), label.Text);
        }

        var preview = Descendants(prompt).OfType<PanelContainer>().Select(panel => panel.PanelOverride).OfType<StyleBoxFlat>().Single();
        Assert.That(preview.BackgroundColor, Is.EqualTo(Color.FromHex("#7a7173")));

        var hex = Descendants(prompt).OfType<LineEdit>().Last();
        hex.Text = "#00ff00";
        hex.ForceSubmitText();
        Assert.That(sliders.Color, Is.EqualTo(Color.FromHex("#00ff00")));
        Assert.That(preview.BackgroundColor, Is.EqualTo(Color.FromHex("#00ff00")));
        Assert.That(Descendants(prompt).OfType<ColorWheel>().Single().Color, Is.EqualTo(Color.FromHex("#00ff00")));
    }

    /// <summary>The sliders have a hex code of their own, which had an alpha channel the answer doesn't</summary>
    [Test]
    public void ColorPromptShowsOneHexCode() {
        var prompt = CreateColorPrompt("#7a7173");

        Assert.That(VisibleDescendants(prompt).OfType<LineEdit>().Select(lineEdit => lineEdit.Text).Where(text => text.StartsWith('#')),
            Is.EqualTo(new[] { "#7A7173" }));

        static IEnumerable<Control> VisibleDescendants(Control control) =>
            control.Children.Where(child => child.Visible).SelectMany(child => VisibleDescendants(child).Prepend(child));
    }

    /// <summary>
    /// The wheel's middle is at (95, 95), and its radius is 88. The brightness bar is right of it, as high as the wheel.
    /// </summary>
    [TestCase("#ffffff", new[] { 183f, 95f }, "#FF0000")] // The right of the wheel is red
    [TestCase("#ffffff", new[] { 139f, 95f }, "#FF8080")] // Half as much saturation
    [TestCase("#ffffff", new[] { 7f, 95f }, "#00FFFF")] // The other side is the opposite color
    [TestCase("#ffffff", new[] { 95f, -400f }, "#80FF00")] // The mouse can leave the wheel
    [TestCase("#804040", new[] { 7f, 95f }, "#008080")] // The brightness stays the same
    [TestCase("#804040", new[] { 95f, 95f }, "#808080")] // The middle is grey
    [TestCase("#000000", new[] { 183f, 95f }, "#FF0000")] // With no brightness the wheel would do nothing
    [TestCase("#804040", new[] { 210f, 7f }, "#FF8080")] // Full brightness
    [TestCase("#804040", new[] { 210f, 95f, 210f, 900f }, "#000000")]
    [TestCase("#ff0000", new[] { 210f, 183f, 210f, 95f }, "#800000")] // Black doesn't lose the hue
    [TestCase("#ff0000", new[] { 183f, 95f, 210f, 95f }, "#FF0000")] // The bar isn't part of the wheel
    public void ColorWheelPicksColors(string defaultValue, float[] path, string expected) {
        var prompt = CreateColorPrompt(defaultValue);
        var wheel = Descendants(prompt).OfType<ColorWheel>().Single();

        MouseButton(BoundKeyState.Down);
        for (var i = 2; i < path.Length; i += 2) {
            var position = new Vector2(path[i], path[i + 1]);
            Call(wheel, "MouseMove", new GUIMouseMoveEventArgs(default, wheel, position, default, position, position));
        }

        MouseButton(BoundKeyState.Up);
        Call(wheel, "MouseMove", new GUIMouseMoveEventArgs(default, wheel, default, default, default, default)); // It was let go

        Assert.That(wheel.Color.ToHexNoAlpha(), Is.EqualTo(expected));
        Assert.That(Descendants(prompt).OfType<ColorSelectorSliders>().Single().Color, Is.EqualTo(wheel.Color));
        Assert.That(Descendants(prompt).OfType<LineEdit>().Last().Text, Is.EqualTo(expected));

        Call(prompt, "ButtonClicked", "Ok");
        Assert.That(_answers, Is.EqualTo(new[] { (DreamValueType.Color, (object)Color.FromHex(expected)) }));

        void MouseButton(BoundKeyState state) {
            var position = new Vector2(path[0], path[1]);
            Call(wheel, state == BoundKeyState.Down ? "KeyBindDown" : "KeyBindUp",
                new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state, default, true, position, position));
        }
    }

    /// <summary>Nothing in the prompt's window covers the wheel</summary>
    [Test]
    public void ColorWheelIsUnderTheMouse() {
        var prompt = CreateColorPrompt("#ffffff");
        Descendants(prompt).OfType<ColorSelectorSliders>().Single().Stylesheet = null; // Its fonts can't be measured here

        var wheel = Descendants(LayOut(prompt)).OfType<ColorWheel>().Single();
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        var pointer = new ScreenCoordinates(wheel.GlobalPosition + new Vector2(182, 95), uiManager.RootControl.Window.Id);

        uiManager.GetType().GetMethod("KeyBindDown")!
            .Invoke(uiManager, [new BoundKeyEventArgs(EngineKeyFunctions.UIClick, BoundKeyState.Down, pointer, false)]);
        Assert.That(wheel.Color.ToHexNoAlpha(), Is.EqualTo("#FF0303"));
    }

    [TestCase("Ok", DreamValueType.Color, "#7a7173")]
    [TestCase("Cancel", DreamValueType.Null, null)]
    public void ColorPromptAnswers(string button, DreamValueType type, string? color) {
        Call(CreateColorPrompt("#7a7173"), "ButtonClicked", button);

        Assert.That(_answers, Is.EqualTo(new[] { (type, color == null ? null : (object?)Color.FromHex(color)) }));
    }

    private const string LongEntry = "/obj/item/weapon/storage/backpack/satchel_norm/with/a/very/long/typename";

    /// <summary>
    /// A list prompt, laid out as in its window, with characters 10 pixels wide
    /// </summary>
    private ListPrompt CreateListPrompt(string[] entries, string defaultValue = "", string message = "Message") =>
        LayOut(new ListPrompt("Title", message, defaultValue, true, entries, (type, value) => _answers.Add((type, value))));

    /// <summary>
    /// Lays out a prompt as in its window, with characters 10 pixels wide
    /// </summary>
    private static T LayOut<T>(T prompt) where T : PromptWindow {
        prompt.Stylesheet = CreateStylesheet();

        // As PromptHostWindow does it
        prompt.Measure(Vector2Helpers.Infinity);
        prompt.SetSize = prompt.DesiredSize;
        prompt.HorizontalAlignment = Control.HAlignment.Left;
        prompt.VerticalAlignment = Control.VAlignment.Top;

        var root = IoCManager.Resolve<IUserInterfaceManager>().RootControl;
        foreach (var previous in root.Children.OfType<PromptWindow>().ToArray())
            previous.Orphan();
        root.AddChild(prompt);
        UpdateFrame();
        return prompt;
    }

    private static Stylesheet CreateStylesheet() {
        return new Stylesheet([
            StylesheetHelpers.Element().Prop("font", new TestFont()),
            StylesheetHelpers.Element<VScrollBar>().Prop(ScrollBar.StylePropertyGrabber, CreateScrollBarStyle()),
            StylesheetHelpers.Element<HScrollBar>().Prop(ScrollBar.StylePropertyGrabber, CreateScrollBarStyle())
        ]);

        StyleBox CreateScrollBarStyle() => new StyleBoxFlat { ContentMarginLeftOverride = 10, ContentMarginTopOverride = 10 };
    }

    private static void UpdateFrame() {
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        uiManager.GetType().GetMethod("FrameUpdate")!.Invoke(uiManager, [new FrameEventArgs(0.01f)]);
    }

    private static void Scroll(ScrollBar scrollBar, float value) {
        scrollBar.Value = value;
        UpdateFrame();
    }

    private static ItemList GetList(PromptWindow prompt) => Descendants(prompt).OfType<ItemList>().Single();
    private static VScrollBar GetVerticalBar(PromptWindow prompt) => GetList(prompt).Children.OfType<VScrollBar>().Single();

    private static HScrollBar? GetHorizontalBar(PromptWindow prompt) =>
        Descendants(prompt).OfType<HScrollBar>().SingleOrDefault(bar => bar.Visible);

    /// <summary>The part of the window the list is seen in</summary>
    private static UIBox2 GetVisibleBox(PromptWindow prompt) {
        Control control = GetList(prompt);
        var box = control.GlobalRect;
        for (; control != prompt; control = control.Parent!) {
            if (!control.RectClipContent)
                continue;

            var clip = control.GlobalRect;
            box = new UIBox2(Vector2.Max(box.TopLeft, clip.TopLeft), Vector2.Min(box.BottomRight, clip.BottomRight));
        }

        return box;
    }

    /// <summary>Calls an input or drawing method the UI manager would call</summary>
    private static void Call(Control control, string method, object argument) =>
        control.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic, [argument.GetType()])!
            .Invoke(control, [argument]);

    /// <summary>Draws the list, and returns where its characters went in the window</summary>
    private static List<(string Character, UIBox2 Box)> Draw(PromptWindow prompt) {
        var list = GetList(prompt);
        var font = (TestFont)list.ActualFont;

        font.Drawn.Clear();
        Call(list, "Draw", new Mock<DrawingHandleScreen>(Texture.Transparent).Object);
        return font.Drawn.Select(drawn => (drawn.Character, drawn.Box.Translated(list.GlobalPosition))).ToList();
    }

    /// <summary>Clicks in the window, after the list was drawn</summary>
    private static void Click(PromptWindow prompt, Vector2 position) {
        var list = GetList(prompt);
        position -= list.GlobalPosition;
        Call(list, "KeyBindDown", new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, BoundKeyState.Down, default, true, position, position));
    }

    /// <summary>The UI manager gives the key to what's under the mouse</summary>
    private static void PressEnter(Vector2 mousePosition) {
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        var pointer = new ScreenCoordinates(mousePosition, uiManager.RootControl.Window.Id);
        uiManager.GetType().GetMethod("KeyBindDown")!
            .Invoke(uiManager, [new BoundKeyEventArgs(EngineKeyFunctions.TextSubmit, BoundKeyState.Down, pointer, false)]);
    }

    private static void TurnWheel(PromptWindow prompt, Vector2 delta) {
        var list = GetList(prompt);
        Call(list, "MouseWheel", new GUIMouseWheelEventArgs(delta, list, default, default, default, default));
    }

    private static int[] GetSelected(PromptWindow prompt) {
        var list = GetList(prompt);
        return list.GetSelected().Select(list.IndexOf).ToArray();
    }

    /// <summary>Admins couldn't read the ends of long type paths, as ItemList only scrolls up and down</summary>
    [TestCase(1)]
    [TestCase(3)]
    [TestCase(100)]
    public void ListScrollsSidewaysToTheEndOfLongEntries(int count) {
        var entries = Enumerable.Range(0, count).Select(i => $"/obj/{i}").ToArray();
        entries[0] = LongEntry;

        var prompt = CreateListPrompt(entries);
        var visible = GetVisibleBox(prompt);
        Assert.That(prompt.DesiredSize.X, Is.EqualTo(prompt.MinWidth), "The window doesn't grow");
        Assert.That(Draw(prompt)[0].Box.Left, Is.GreaterThanOrEqualTo(visible.Left));

        var bar = GetHorizontalBar(prompt);
        Assert.That(bar, Is.Not.Null);
        Assert.That(bar!.GlobalRect.Top, Is.GreaterThanOrEqualTo(GetList(prompt).GlobalRect.Bottom), "It doesn't cover an entry");
        Assert.That(GetList(prompt).Height, Is.GreaterThanOrEqualTo(GetList(prompt).MinHeight), "It doesn't take the list's room");

        Scroll(bar, bar.MaxValue);
        var drawn = Draw(prompt).Take(LongEntry.Length).ToArray();
        var verticalBar = GetVerticalBar(prompt);
        Assert.That(string.Concat(drawn.Select(character => character.Character)), Is.EqualTo(LongEntry));
        Assert.That(drawn[^1].Box.Right, Is.LessThanOrEqualTo(verticalBar.GlobalRect.Left));
    }

    [Test]
    public void VerticalScrollBarStaysAtTheRightEdge() {
        var prompt = CreateListPrompt(Enumerable.Repeat(LongEntry, 100).ToArray());
        var horizontalBar = GetHorizontalBar(prompt);
        Assert.That(horizontalBar, Is.Not.Null);

        foreach (var value in new[] { 0, 123, horizontalBar!.MaxValue, 0 }) {
            Scroll(horizontalBar, value);

            var verticalBar = GetVerticalBar(prompt);
            Assert.That(verticalBar.Visible);
            Assert.That(verticalBar.Width, Is.EqualTo(10));
            Assert.That(verticalBar.GlobalRect.Right, Is.EqualTo(GetVisibleBox(prompt).Right));
            Assert.That(verticalBar.MaxValue - verticalBar.Page, Is.EqualTo(100 * TestFont.Height - GetList(prompt).Height));
        }
    }

    [TestCase("Message")]
    [TestCase("A message\nof several\nlines")]
    public void ListWithoutLongEntriesHasNoHorizontalScrollBar(string message) {
        var prompt = CreateListPrompt(["Zero", "One", "Two"], message: message);

        Assert.That(GetHorizontalBar(prompt), Is.Null);
        Assert.That(GetVerticalBar(prompt).Visible, Is.False);
        Assert.That(GetList(prompt).GlobalRect, Is.EqualTo(GetVisibleBox(prompt)));
        Assert.That(GetList(prompt).Width, Is.EqualTo(prompt.Width - 10));

        // Nor does one that only fits because the message made the window wider
        var entry = LongEntry[..35];
        Assert.That(GetHorizontalBar(CreateListPrompt([entry, "One", "Two"])), Is.Not.Null);
        var height = GetList(CreateListPrompt(["Zero", "One", "Two"], message: LongEntry)).Height;
        prompt = CreateListPrompt([entry, "One", "Two"], message: LongEntry);
        Assert.That(GetHorizontalBar(prompt), Is.Null);
        Assert.That(GetList(prompt).Height, Is.EqualTo(height));
    }

    [Test]
    public void ListSelectsWhatIsClicked([Values] bool scrolled) {
        var prompt = CreateListPrompt(Enumerable.Repeat(LongEntry, 100).Append("Default").ToArray(), "Default");
        Assert.That(GetSelected(prompt), Is.EqualTo(new[] { 100 }));

        if (scrolled && GetHorizontalBar(prompt) is { } bar)
            Scroll(bar, bar.MaxValue);

        Draw(prompt);
        for (var i = 0; i < 2; i++) { // The second click is on the selected entry
            Click(prompt, GetVisibleBox(prompt).TopLeft + new Vector2(100, TestFont.Height * 2.5f));
            Assert.That(GetSelected(prompt), Is.EqualTo(new[] { 2 }));
        }

        PressEnter(GetVisibleBox(prompt).Center);
        Assert.That(_answers, Is.EqualTo(new[] { (DreamValueType.Num, (object)2f) }));
    }

    [Test]
    public void EnterAnswersOnceUnlessTheMouseIsOnAButton() {
        Func<PromptWindow, Control>[] places = [
            GetList,
            GetVerticalBar,
            prompt => GetHorizontalBar(prompt)!,
            prompt => Descendants(prompt).OfType<Label>().First() // The message
        ];

        foreach (var getPlace in places) {
            var prompt = CreateListPrompt(Enumerable.Repeat(LongEntry, 100).ToArray());
            var place = getPlace(prompt);
            var box = place is ItemList ? GetVisibleBox(prompt) : place.GlobalRect;

            _answers.Clear();
            PressEnter(box.Center);
            Assert.That(_answers, Is.EqualTo(new[] { (DreamValueType.Num, (object)0f) }), place.GetType().Name);
        }
    }

    [Test]
    public void WheelScrollsListBothWays() {
        var prompt = CreateListPrompt(Enumerable.Repeat(LongEntry, 100).ToArray());
        var vertical = GetVerticalBar(prompt);
        var horizontal = GetHorizontalBar(prompt);
        Assert.That(horizontal, Is.Not.Null);

        TurnWheel(prompt, new Vector2(0, -1));
        Assert.That(vertical.ValueTarget, Is.GreaterThan(0));
        Assert.That(horizontal!.ValueTarget, Is.Zero);

        TurnWheel(prompt, new Vector2(0, 1));
        TurnWheel(prompt, new Vector2(1, 0));
        Assert.That(vertical.ValueTarget, Is.Zero);
        Assert.That(horizontal.ValueTarget, Is.GreaterThan(0));

        TurnWheel(prompt, new Vector2(-1, 0));
        Assert.That(horizontal.ValueTarget, Is.Zero);

        var input = IoCManager.Resolve<IInputManager>();
        var shift = new KeyEventArgs(Keyboard.Key.Shift, false, false, false, true, false, 0);
        input.KeyDown(shift);
        TurnWheel(prompt, new Vector2(0, -1));
        input.KeyUp(shift);
        Assert.That(vertical.ValueTarget, Is.Zero);
        Assert.That(horizontal.ValueTarget, Is.GreaterThan(0));
    }

    private static readonly string[] Beards = [
        "Shaved", "Abraham Lincoln Beard", "Adam Jensen Beard", "Chinstrap", "Full Beard", "adam's apple", "Goatee"
    ];

    /// <summary>
    /// Puts a list prompt in a window of its own that has the focus, as it has when it's shown
    /// </summary>
    private void FocusWindowOf(PromptWindow prompt) {
        var window = new Mock<IClydeWindow>();
        window.SetupGet(mock => mock.Id).Returns(new WindowId(1000));
        window.SetupGet(mock => mock.RenderTarget.Size).Returns(new Vector2i(1000, 1000));
        window.SetupGet(mock => mock.ContentScale).Returns(Vector2.One);
        window.SetupGet(mock => mock.IsFocused).Returns(true);

        _promptWindow = window.Object;
        prompt.Orphan();
        IoCManager.Resolve<IUserInterfaceManager>().CreateWindowRoot(_promptWindow).AddChild(prompt);
        UpdateFrame();
    }

    [TearDown]
    public void CloseWindow() {
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        if (_promptWindow != null)
            uiManager.DestroyWindowRoot(_promptWindow);

        _promptWindow = null;
        uiManager.ReleaseKeyboardFocus();
    }

    private IClydeWindow? _promptWindow;

    private static void Type(string text) {
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        foreach (var character in text)
            uiManager.GetType().GetMethod("TextEntered")!.Invoke(uiManager, [new TextEnteredEventArgs(character.ToString())]);
    }

    /// <returns>Whether the prompt took it. If not, it goes on to macros.</returns>
    private static bool Press(Keyboard.Key key) {
        var input = IoCManager.Resolve<IInputManager>();
        var args = new KeyEventArgs(key, false, false, false, false, false, 0);
        input.KeyDown(args);
        input.KeyUp(new KeyEventArgs(key, false, false, false, false, false, 0));
        return args.Handled;
    }

    /// <summary>As in a Windows list box, which BYOND's list is</summary>
    [TestCase("a", 1)]
    [TestCase("A", 1)]
    [TestCase("ad", 2)]
    [TestCase("aDaM'", 5)]
    [TestCase("f", 4)]
    [TestCase("aa", 2, TestName = "The same letter again goes on to the next")]
    [TestCase("aaa", 5)]
    [TestCase("aaaa", 1, TestName = "And back to the first after the last")]
    [TestCase("azd", 2, TestName = "Letters that nothing has are left out")]
    [TestCase("z", 0)]
    [TestCase(" ", 0)]
    public void TypingSelectsEntry(string typed, int expected) {
        var prompt = CreateListPrompt(Beards);
        FocusWindowOf(prompt);

        Type(typed);
        Assert.That(GetSelected(prompt), Is.EqualTo(new[] { expected }));

        PressEnter(Vector2.Zero);
        Assert.That(_answers, Is.EqualTo(new[] { (DreamValueType.Num, (object)(float)expected) }));
    }

    [Test]
    public void TypingStartsOverAfterPauseOrMove() {
        var prompt = CreateListPrompt(Beards);
        FocusWindowOf(prompt);

        Type("a");
        Press(Keyboard.Key.Up);
        Type("g");
        Assert.That(GetSelected(prompt), Is.EqualTo(new[] { 6 }));

        Thread.Sleep(1100);
        Type("c");
        Assert.That(GetSelected(prompt), Is.EqualTo(new[] { 3 }));
    }

    [Test]
    public void KeysMoveSelectionAndShowIt() {
        var prompt = CreateListPrompt(Enumerable.Range(0, 5000).Select(i => $"Entry {i}").Append("Last").ToArray(), "Entry 2");
        FocusWindowOf(prompt);

        var page = (int)(GetList(prompt).Height / TestFont.Height) - 1;
        Assert.That(page, Is.GreaterThan(1));

        (Keyboard.Key Key, int Expected)[] presses = [
            (Keyboard.Key.Up, 1), (Keyboard.Key.Home, 0), (Keyboard.Key.Up, 0), (Keyboard.Key.Down, 1),
            (Keyboard.Key.PageDown, 1 + page), (Keyboard.Key.PageDown, 1 + 2 * page), (Keyboard.Key.PageUp, 1 + page),
            (Keyboard.Key.End, 5000), (Keyboard.Key.Down, 5000), (Keyboard.Key.PageDown, 5000), (Keyboard.Key.Up, 4999)
        ];
        foreach (var (key, expected) in presses) {
            Assert.That(Press(key), key.ToString());
            AssertSelectedAndShown(expected);
        }

        Type("e");
        AssertSelectedAndShown(0);
        Type("ntry 4321");
        AssertSelectedAndShown(4321);
        Assert.That(Press(Keyboard.Key.F1), Is.False);
        return;

        void AssertSelectedAndShown(int expected) {
            Assert.That(GetSelected(prompt), Is.EqualTo(new[] { expected }));

            UpdateFrame();
            Draw(prompt);
            var region = GetList(prompt)[expected].Region!.Value;
            Assert.That(region.Top, Is.GreaterThanOrEqualTo(0));
            Assert.That(region.Bottom, Is.LessThanOrEqualTo(GetList(prompt).PixelHeight));
        }
    }

    [Test]
    public void ListHasKeyboardOnlyWhileItsWindowDoes() {
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        var prompt = CreateListPrompt(Beards);
        var commandBar = new LineEdit();
        uiManager.RootControl.AddChild(commandBar);
        commandBar.GrabKeyboardFocus();

        // The main window hasn't lost it yet, and remembers what had it when it does
        FocusWindowOf(prompt);
        Assert.That(uiManager.KeyboardFocused, Is.EqualTo(commandBar));

        uiManager.ReleaseKeyboardFocus();
        UpdateFrame();
        Assert.That(uiManager.KeyboardFocused, Is.EqualTo(GetList(prompt)));

        // As after clicking its scroll bar
        uiManager.ReleaseKeyboardFocus();
        UpdateFrame();
        Assert.That(uiManager.KeyboardFocused, Is.EqualTo(GetList(prompt)));

        prompt.Orphan();
        UpdateFrame();
        Assert.That(uiManager.KeyboardFocused, Is.Null);
        Assert.That(Press(Keyboard.Key.Down), Is.False);
        commandBar.Orphan();
    }

    /// <summary>
    /// When the server restarts, the prompts that are still open are closed, also if the player went back to the game.
    /// The window remembered that its last prompt had the keyboard, and gave it to that one instead of to the next prompt.
    /// </summary>
    [Test]
    public void ReusedWindowForgetsPromptLeftOpen([Values] bool leftList, [Values] bool nextList) {
        var uiManager = IoCManager.Resolve<IUserInterfaceManager>();
        var focused = false;

        var window = new Mock<IClydeWindow>();
        window.SetupGet(mock => mock.Id).Returns(new WindowId(1000));
        window.SetupGet(mock => mock.RenderTarget.Size).Returns(new Vector2i(1000, 1000));
        window.SetupGet(mock => mock.ContentScale).Returns(Vector2.One);
        window.SetupGet(mock => mock.IsVisible).Returns(true);
        window.SetupGet(mock => mock.IsFocused).Returns(() => focused);
        _promptWindow = window.Object;

        var clyde = new Mock<IClyde>();
        clyde.Setup(mock => mock.CreateWindow(It.IsAny<WindowCreateParameters>())).Returns(_promptWindow);
        var host = new PromptHostWindow(new Mock<IClydeWindow>().Object);
        typeof(OSWindow).GetField("_clyde", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, clyde.Object);

        var left = CreatePrompt(leftList);
        host.ShowPrompt(left);
        SetFocused(true);
        Assert.That(Descendants(left), Does.Contain(uiManager.KeyboardFocused));

        SetFocused(false);
        left.Dismiss();
        Assert.That(host.IsFree);

        var next = CreatePrompt(nextList);
        host.ShowPrompt(next);
        SetFocused(true);
        Assert.That(Descendants(next), Does.Contain(uiManager.KeyboardFocused));

        Type("two");
        Assert.That(nextList ? GetList(next).GetSelected().Single().Text : GetLineEdit(next).Text, Is.EqualTo("two"));
        return;

        PromptWindow CreatePrompt(bool isList) => isList
            ? new ListPrompt("Title", "Message", "", false, ["zero", "one", "two"], null)
            : new TextPrompt("Title", "Message", "", false, null);

        void SetFocused(bool value) {
            focused = value;
            var args = new WindowFocusedEventArgs(value, _promptWindow);
            uiManager.GetType().GetMethod("ClydeOnWindowFocused", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(uiManager, [args]);
            typeof(MainWindowFocus).GetMethod("OnWindowFocused", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(IoCManager.Resolve<MainWindowFocus>(), [args]);
            UpdateFrame();
        }
    }

    /// <summary>
    /// X11 window managers don't give the focus to a window that's shown again, so the player couldn't type in it
    /// </summary>
    [Test]
    public void WindowIsReusedOnlyOnWindows([Values] bool isWindows) {
        var window = new Mock<IClydeWindow>();
        window.SetupGet(mock => mock.Id).Returns(new WindowId(1000));
        window.SetupGet(mock => mock.ContentScale).Returns(Vector2.One);
        window.SetupProperty(mock => mock.Size);
        window.SetupGet(mock => mock.RenderTarget.Size).Returns(() => window.Object.Size);
        _promptWindow = window.Object;

        var clyde = new Mock<IClyde>();
        clyde.Setup(mock => mock.CreateWindow(It.IsAny<WindowCreateParameters>())).Returns(_promptWindow);
        var host = new PromptHostWindow(new Mock<IClydeWindow>().Object);
        typeof(OSWindow).GetField("_clyde", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, clyde.Object);

        var focus = IoCManager.Resolve<MainWindowFocus>();
        var wasWindows = focus.IsWindows;
        focus.IsWindows = isWindows;

        try {
            var prompt = new TextPrompt("Title", "Message", "", false, null);
            host.ShowPrompt(prompt);
            prompt.Dismiss();

            Assert.That(host.IsOutdated, Is.EqualTo(!isWindows));
        } finally {
            focus.IsWindows = wasWindows;
        }
    }

    private const string TransmissionMessage =
        "Please choose a message to transmit to [ABNORMAL ROUTING CORDINATES] via quantum entanglement.  Please be aware " +
        "that this process is very expensive, and abuse will lead to... termination.  Transmission does not guarantee a " +
        "response. There is a 30 second delay before you may send another message, be clear, full and concise.";

    private static readonly Func<string, PromptWindow>[] PromptTypes = [
        message => new AlertWindow("Title", message, "Yes", "No", null, null),
        message => new TextPrompt("Title", message, "", true, null),
        message => new MessagePrompt("Title", message, "", true, null),
        message => new NumberPrompt("Title", message, "1", true, null),
        message => new ListPrompt("Title", message, "", true, ["Zero", "One"], null)
    ];

    private static Label GetMessage(PromptWindow prompt) => Descendants(prompt).OfType<Label>().First();

    private static void AssertButtonsAreShown(PromptWindow prompt) {
        foreach (var button in Descendants(prompt).OfType<Button>()) {
            Assert.That(button.Size, Is.EqualTo(button.DesiredSize - button.Margin.Inflate(Vector2.Zero)));
            Assert.That(button.GlobalRect.Left, Is.GreaterThanOrEqualTo(prompt.GlobalRect.Left));
            Assert.That(button.GlobalRect.Right, Is.LessThanOrEqualTo(prompt.GlobalRect.Right));
            Assert.That(button.GlobalRect.Bottom, Is.LessThanOrEqualTo(prompt.GlobalRect.Bottom));
        }
    }

    /// <summary>
    /// vgstation13's Communications Console made a window wider than the screen, with its buttons outside of it
    /// </summary>
    [Test]
    public void LongMessageWraps([ValueSource(nameof(PromptTypes))] Func<string, PromptWindow> create) {
        var oneLine = LayOut(create("Message"));
        var prompt = LayOut(create(TransmissionMessage));

        var lines = GetMessage(prompt).Text!.Split('\n');
        Assert.That(lines.Length, Is.GreaterThan(7));
        Assert.That(lines.Select(line => line.Length), Is.All.LessThanOrEqualTo(45));
        Assert.That(string.Concat(lines).Replace(" ", ""), Is.EqualTo(TransmissionMessage.Replace(" ", "")));
        Assert.That(lines, Has.None.StartsWith(" ").And.None.EndsWith(" "));

        Assert.That(oneLine.DesiredSize.X, Is.EqualTo(300));
        Assert.That(prompt.DesiredSize.X, Is.EqualTo(lines.Max(line => line.Length) * 10 + 20));
        Assert.That(GetMessage(prompt).Width, Is.EqualTo(prompt.Width - 20));
        Assert.That(GetMessage(prompt).Height, Is.EqualTo(lines.Length * TestFont.Height));
        AssertButtonsAreShown(oneLine);
        AssertButtonsAreShown(prompt);
    }

    [TestCase("", "")]
    [TestCase("Message", "Message")]
    [TestCase("[b]Bold[/b] <b>\n\n  Indented", "[b]Bold[/b] <b>\n\n  Indented")]
    [TestCase("123456789012345678901234567890123456789012345", "123456789012345678901234567890123456789012345")]
    [TestCase("123456789012345678901234567890123456789012345  ", "123456789012345678901234567890123456789012345")]
    [TestCase("12345678901234567890123456789012345678 012345 ", "12345678901234567890123456789012345678 012345")]
    [TestCase("123456789012345678901234567890123456789012345  6", "123456789012345678901234567890123456789012345\n6")]
    [TestCase("12345678901234567890123456789012345678901 34 6", "12345678901234567890123456789012345678901 34\n6")]
    [TestCase("12345678901234567890123456789012345678901 3456", "12345678901234567890123456789012345678901\n3456")]
    [TestCase("1234567890123456789012345678901234567890123456", "123456789012345678901234567890123456789012345\n6")]
    [TestCase("/obj 123456789012345678901234567890123456789012345", "/obj\n123456789012345678901234567890123456789012345")]
    [TestCase("  123456789012345678901234567890123456789012345", "  1234567890123456789012345678901234567890123\n45")]
    public void MessageLines(string message, string expected) {
        var prompt = LayOut(new TextPrompt("Title", message, "", true, null));

        Assert.That(GetMessage(prompt).Text, Is.EqualTo(expected));
        Assert.That(prompt.DesiredSize.X, Is.LessThanOrEqualTo(470));
    }

    [Test]
    public void NothingElseWidensTheWindow() {
        var text = string.Concat(Enumerable.Repeat(LongEntry, 20));

        foreach (var create in PromptTypes)
            Assert.That(LayOut(create(text)).DesiredSize.X, Is.EqualTo(480), "The scroll bar is 10 wide");

        Assert.That(LayOut(new TextPrompt(text, "Message", text, true, null)).DesiredSize.X, Is.EqualTo(300));
        Assert.That(LayOut(new MessagePrompt(text, "Message", text, true, null)).DesiredSize.X, Is.EqualTo(300));

        var alert = LayOut(new AlertWindow("Title", "Message", text, null, null, (type, value) => _answers.Add((type, value))));
        Assert.That(alert.DesiredSize.X, Is.LessThanOrEqualTo(500));
        Call(alert, "ButtonClicked", text);
        Assert.That(_answers, Is.EqualTo(new[] { (DreamValueType.Text, (object)text) }));
    }

    [Test]
    public void MessageOfManyLinesScrolls([ValueSource(nameof(PromptTypes))] Func<string, PromptWindow> create) {
        var message = string.Join('\n', Enumerable.Repeat(LongEntry[..45], 100));
        var prompt = LayOut(create(message));
        var scroll = Descendants(prompt).OfType<ScrollContainer>().First();
        var bar = scroll.Children.OfType<VScrollBar>().Single();

        Assert.That(scroll.Height, Is.EqualTo(300));
        Assert.That(prompt.DesiredSize.Y, Is.LessThan(600));
        Assert.That(bar.Visible);
        Assert.That(GetMessage(prompt).GlobalRect.Right, Is.LessThanOrEqualTo(bar.GlobalRect.Left));
        AssertButtonsAreShown(prompt);

        Scroll(bar, bar.MaxValue);
        Assert.That(GetMessage(prompt).GlobalRect.Bottom, Is.LessThanOrEqualTo(scroll.GlobalRect.Bottom));

        prompt = LayOut(create("Message"));
        Assert.That(Descendants(prompt).OfType<ScrollContainer>().First().Children.OfType<ScrollBar>().Select(b => b.Visible), Is.All.False);
    }

    [Test]
    public void ReusedWindowTakesTheSizeOfItsPrompt() {
        var window = new Mock<IClydeWindow>();
        window.SetupGet(mock => mock.Id).Returns(new WindowId(1000));
        window.SetupGet(mock => mock.RenderTarget.Size).Returns(new Vector2i(1000, 1000));
        window.SetupGet(mock => mock.ContentScale).Returns(Vector2.One);
        window.SetupProperty(mock => mock.Size);
        _promptWindow = window.Object;

        var clyde = new Mock<IClyde>();
        clyde.Setup(mock => mock.CreateWindow(It.IsAny<WindowCreateParameters>())).Returns(_promptWindow);
        var host = new PromptHostWindow(new Mock<IClydeWindow>().Object);
        typeof(OSWindow).GetField("_clyde", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, clyde.Object);

        var sizes = new List<Vector2i>();
        foreach (var message in new[] { "Message", TransmissionMessage, "Message", TransmissionMessage }) {
            var prompt = new TextPrompt("Title", message, "", false, null) { Stylesheet = CreateStylesheet() };
            host.ShowPrompt(prompt);
            UpdateFrame();
            sizes.Add(_promptWindow.Size);
            prompt.Dismiss();
        }

        Assert.That(sizes[1].X, Is.GreaterThan(sizes[0].X).And.LessThanOrEqualTo(470));
        Assert.That(sizes[1].Y, Is.GreaterThan(sizes[0].Y));
        Assert.That(sizes[2], Is.EqualTo(sizes[0]));
        Assert.That(sizes[3], Is.EqualTo(sizes[1]));
    }

    private sealed class TestFont : Font {
        public const int Height = 20;

        public readonly List<(string Character, UIBox2 Box)> Drawn = new();

        public override int GetAscent(float scale) => 15;
        public override int GetHeight(float scale) => Height;
        public override int GetDescent(float scale) => 5;
        public override int GetLineHeight(float scale) => Height;

        public override CharMetrics? GetCharMetrics(Rune rune, float scale, bool fallback = true) => new CharMetrics(0, 15, 10, 10, 15);

        public override float DrawChar(DrawingHandleBase handle, Rune rune, Vector2 baseline, float scale, Color color, bool fallback = true) {
            Drawn.Add((rune.ToString(), UIBox2.FromDimensions(baseline - new Vector2(0, 15), new Vector2(10, Height))));
            return 10;
        }

        public override float DrawCharOutline(DrawingHandleBase handle, Rune rune, Vector2 baseline, float scale, TextOutline outline, bool fallback = true) => 10;
    }
}
