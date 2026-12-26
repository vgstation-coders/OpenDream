using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using OpenDreamClient;
using OpenDreamClient.Interface;
using OpenDreamClient.Interface.Controls;
using OpenDreamClient.Interface.Controls.UI;
using OpenDreamClient.Interface.Prompts;
using OpenDreamShared.Dream;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// What verb panels show, how they lay it out, and which object a verb's name runs it on or lets the user pick
/// </summary>
[TestFixture]
public sealed class VerbPanelTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Client;

    private static readonly ClientObjectReference Player = new(new NetEntity(1));

    protected override void OverrideIoC() {
        base.OverrideIoC();

        // The real one needs a running client
        IoCManager.Register<IDreamInterfaceManager, DummyDreamInterfaceManager>(overwrite: true);
    }

    [OneTimeSetUp]
    public void Setup() {
        IoCManager.Resolve<IUserInterfaceManager>().InitializeTesting(); // Gives lists and a menu's verbs a font
    }

    private static (int Id, ClientObjectReference Src, VerbSystem.VerbInfo VerbInfo) Verb(int id, ClientObjectReference src,
        string name, VerbSystem.VerbAccessibility accessibility, string category = "Object") {
        return (id, src, new VerbSystem.VerbInfo {Name = name, Category = category, Accessibility = accessibility, Arguments = []});
    }

    /// <summary>A verb of an object next to the player</summary>
    private static (int Id, ClientObjectReference Src, VerbSystem.VerbInfo VerbInfo) Verb(int id, int obj, string name, string category = "Object") {
        return Verb(id, new ClientObjectReference(new NetEntity(obj)), name, VerbSystem.VerbAccessibility.InOView, category);
    }

    private static IEnumerable<string?> GetShown(VerbPanel panel) {
        var grid = (VerbPanelGrid)panel.Children.OfType<ScrollContainer>().Single().Children.Single(child => child is VerbPanelGrid);

        return grid.Children.Select(button => ((Button)button).Text);
    }

    [Test]
    public void VerbOfSeveralObjectsIsShownOnce() {
        var panel = new VerbPanel("Object");
        var nearThree = new[] {
            Verb(0, 10, "Rotate Clockwise"), Verb(1, 10, "Rotate Counter Clockwise"),
            Verb(0, 11, "Rotate Clockwise"), Verb(1, 11, "Rotate Counter Clockwise"),
            Verb(2, 12, "Rotate Clockwise"), // Another type's
            Verb(3, 12, "Rotate Clockwise", "Other"),
            Verb(4, 12, "flip"), Verb(5, 12, "Flip")
        };

        panel.RefreshVerbs(nearThree);
        Assert.That(GetShown(panel), Is.EqualTo(new[] { "Flip", "Rotate Clockwise", "Rotate Counter Clockwise", "flip" }));

        // It stays until the last object that has it is out of reach
        panel.RefreshVerbs(nearThree[2..5]);
        Assert.That(GetShown(panel), Is.EqualTo(new[] { "Rotate Clockwise", "Rotate Counter Clockwise" }));

        panel.RefreshVerbs(nearThree[4..5]);
        Assert.That(GetShown(panel), Is.EqualTo(new[] { "Rotate Clockwise" }));

        panel.RefreshVerbs([]);
        Assert.That(GetShown(panel), Is.Empty);
    }

    [Test]
    public void VerbsStaySortedAsObjectsComeAndGo() {
        var panel = new VerbPanel("Object");

        panel.RefreshVerbs([Verb(0, 10, "Buckle In/Out"), Verb(1, 10, "Flip table"), Verb(2, 1, "Point To")]);
        panel.RefreshVerbs([Verb(3, 11, "Rotate Clockwise"), Verb(4, 11, "Eject"), Verb(2, 1, "Point To")]);
        Assert.That(GetShown(panel), Is.EqualTo(new[] { "Eject", "Point To", "Rotate Clockwise" }));
    }

    /// <summary>BYOND fits as many columns as it can, and doesn't spread them over the rest of the width</summary>
    [TestCase(950, 6)]
    [TestCase(700, 4)]
    [TestCase(400, 2)]
    [TestCase(150, 1)]
    public void ColumnsAreAsWideAsTheWidestVerb(int width, int columns) {
        var grid = new VerbPanelGrid();
        for (int i = 0; i < 8; i++)
            grid.AddChild(new Control {MinSize = new Vector2(i == 5 ? 149 : 60, 19)});

        grid.Measure(new Vector2(width, float.PositiveInfinity));
        grid.Arrange(UIBox2.FromDimensions(Vector2.Zero, new Vector2(width, 250)));

        Assert.That(grid.Children.Select(child => child.Position), Is.EqualTo(
            Enumerable.Range(0, 8).Select(i => new Vector2(i % columns * 149, i / columns * 19))));
    }

    /// <summary>Otherwise the last ones are below where the menu stops scrolling, out of the user's reach</summary>
    [TestCase(1)]
    [TestCase(27)]
    [TestCase(64)]
    public void EveryVerbInAMenuFitsInItsPanel(int count) {
        var panel = new VerbPanel("Admin", inMenu: true);
        panel.RefreshVerbs(Enumerable.Range(0, count).Select(i => Verb(i, 10, $"Verb {i}", "Admin")).ToArray());
        panel.Measure(new Vector2(340, float.PositiveInfinity));
        panel.Arrange(UIBox2.FromDimensions(Vector2.Zero, new Vector2(340, panel.DesiredSize.Y)));

        var rows = panel.Children.Single().Children.ToArray();
        Assert.That(rows, Has.Length.EqualTo(count));
        Assert.That(rows.Max(row => row.Position.Y + row.Size.Y), Is.LessThanOrEqualTo(panel.DesiredSize.Y));
        Assert.That(rows.Max(row => row.Position.X + row.Size.X), Is.LessThanOrEqualTo(340));
    }

    /// <param name="distances">How far objects 10 to 13 are from the player</param>
    private static int[] GetChoices(int[] distances, params (int, ClientObjectReference, VerbSystem.VerbInfo)[] verbs) {
        string[] names = ["solar panel", "solar panel", "Solar Panel", "chair"];

        return ClientVerbSystem.GetChoices(verbs,
                src => src.Equals(Player) ? -1 : distances[src.Entity.Id - 10],
                src => src.Equals(Player) ? "player" : names[src.Entity.Id - 10])
            .Select(choice => choice.Src.Type == ClientObjectReference.RefType.Client ? 0 : choice.Src.Entity.Id)
            .ToArray();
    }

    [Test]
    public void UserPicksBetweenObjectsByName() {
        const string name = "Rotate Clockwise";
        int[] near = [1, 1, 1, 1];

        Assert.Multiple(() => {
            Assert.That(GetChoices(near), Is.Empty);
            Assert.That(GetChoices(near, Verb(0, 11, name)), Is.EqualTo(new[] { 11 }));
            Assert.That(GetChoices(near, Verb(1, 13, name), Verb(0, 11, name), Verb(0, 10, name)), Is.EqualTo(new[] { 10, 13 }));
            Assert.That(GetChoices(near, Verb(0, 11, name), Verb(1, Player, name, VerbSystem.VerbAccessibility.InView)), Is.EqualTo(new[] { 1, 11 }));
        });
    }

    /// <summary>There's nothing to tell them apart by in the list</summary>
    [TestCase(1, 1, 1, 10, TestName = "The oldest of those equally near")]
    [TestCase(2, 1, 1, 11, TestName = "The nearest")]
    [TestCase(1, 1, 0, 12, TestName = "On the player's tile")]
    [TestCase(0, -2, 1, 11, TestName = "Carried")]
    public void NearestObjectWithTheSameNameIsUsed(int first, int second, int third, int expected) {
        const string name = "Buckle In/Out";
        int[] distances = [first, second, third, 0];

        Assert.Multiple(() => {
            Assert.That(GetChoices(distances, Verb(0, 11, name), Verb(0, 10, name), Verb(0, 12, name)), Is.EqualTo(new[] { expected }));
            Assert.That(GetChoices(distances, Verb(0, 13, name), Verb(0, 12, name), Verb(0, 11, name), Verb(0, 10, name)),
                Is.EqualTo(new[] { expected, 13 }), "The list is in the order of each name's oldest object");
        });
    }

    [Test]
    public void SomeVerbsRunWithoutPicking() {
        const string name = "Hide";
        int[] distances = [0, 1, 2, 1];
        var near = new[] { Verb(0, 10, name), Verb(0, 13, name) };
        var oldest = Verb(1, new ClientObjectReference(new NetEntity(12)), name, VerbSystem.VerbAccessibility.View); // set src = view()
        var nearest = Verb(1, new ClientObjectReference(new NetEntity(13)), name, VerbSystem.VerbAccessibility.View);
        var client = Verb(2, ClientObjectReference.Client, name, VerbSystem.VerbAccessibility.Usr);
        var own = Verb(3, Player, name, VerbSystem.VerbAccessibility.Usr);

        Assert.Multiple(() => {
            Assert.That(GetChoices(distances, [..near, nearest, oldest]), Is.EqualTo(new[] { 12 }));
            Assert.That(GetChoices(distances, [..near, oldest, client]), Is.EqualTo(new[] { 0 }));
            Assert.That(GetChoices(distances, [client, ..near, oldest, own]), Is.EqualTo(new[] { 1 }));
        });
    }

    private static ItemList? FindList(Control control) {
        return control as ItemList ?? control.Children.Select(FindList).FirstOrDefault(list => list != null);
    }

    /// <summary>Otherwise OK does nothing</summary>
    [Test]
    public void ListAlwaysHasOneSelected() {
        var prompt = new ListPrompt("", "", "", true, ["solar panel", "chair"], null);
        var list = FindList(prompt)!;

        list[0].Selected = false; // What clicking it does
        Assert.That(list.Select(item => item.Selected), Is.EqualTo(new[] { true, false }));

        list[1].Selected = true;
        Assert.That(list.Select(item => item.Selected), Is.EqualTo(new[] { false, true }));

        list.ClearSelected();
        Assert.That(list.Select(item => item.Selected), Is.EqualTo(new[] { false, true }));
    }
}
