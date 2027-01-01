using System.Linq;
using NUnit.Framework;
using OpenDreamRuntime.Rendering;
using OpenDreamShared.Rendering;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;
using Robust.UnitTesting;

namespace Content.Tests;

/// <summary>
/// Reading what a game tells the 3D view about itself, and picking map atoms with it
/// </summary>
[TestFixture]
public sealed class View3DRulesTests : ContentUnitTest {
    public override UnitTestProject Project => UnitTestProject.Server;

    private View3DRulesParser _parser = default!;

    [OneTimeSetUp]
    public void InitializeSerialization() {
        var serialization = IoCManager.Resolve<ISerializationManager>();
        serialization.Initialize(); // RobustUnitTest leaves it uninitialized
        _parser = new(serialization);
    }

    private View3DRules Parse(string yaml) {
        var rules = _parser.Parse(yaml, out var mistakes);
        Assert.That(mistakes, Is.Empty);
        return rules!;
    }

    private bool Match(string rules, int plane = 4, float layer = 5, string? name = "steel door", string? iconState = "door_closed") {
        return Parse($"boxes: [{rules}]").Boxes.Match(plane, layer, name, iconState);
    }

    [TestCase("", false)]
    [TestCase("{ plane: 4, layer: 5 }", true)]
    [TestCase("{ plane: 4, layer: 5.5 }", false)]
    [TestCase("{ plane: -4, layer: 5 }", false)]
    [TestCase("{ plane: 4 }", true)]
    [TestCase("{ layer: 5 }", true)]
    [TestCase("{ plane: 3, layer: 5 }, { plane: 4, layer: 5 }", true)]
    [TestCase("{ plane: 4, min_layer: 4.5, max_layer: 5.5 }", true)]
    [TestCase("{ plane: 4, min_layer: 5, max_layer: 6 }", true)]
    [TestCase("{ plane: 4, min_layer: 5.1 }", false)]
    [TestCase("{ plane: 4, layer: 5, state: door }", true)]
    [TestCase("{ plane: 4, layer: 5, not_state: open }", true)]
    [TestCase("{ plane: 4, layer: 5, state: open }", false)]
    [TestCase("{ plane: 4, layer: 6, name: door }", false, Description = "Everything has to match")]
    [TestCase("{ name: DOOR }", true)]
    [TestCase("{ name: window }", false)]
    [TestCase("{ name: door, state: closed }", true)]
    [TestCase("{ name: door, not_state: closed }", false)]
    [TestCase("{ name: door, except: true }", false, Description = "Leaves atoms out, but picks none")]
    [TestCase("{ plane: 4 }, { name: steel, except: true }", false)]
    [TestCase("{ name: steel, except: true }, { plane: 4 }", false, Description = "In any order")]
    [TestCase("{ plane: 4 }, { name: steel, state: open, except: true }", true, Description = "Only leaves out those with the icon state")]
    public void PicksAtoms(string rules, bool expected) {
        Assert.That(Match(rules), Is.EqualTo(expected));
    }

    [Test]
    public void AtomsWithoutANameOrIconState() {
        Assert.That(Match("{ name: door }", name: null), Is.False);
        Assert.That(Match("{ plane: 4 }, { name: door, except: true }", name: null), Is.True);
        Assert.That(Match("{ plane: 4, state: closed }", iconState: null), Is.False);
        Assert.That(Match("{ plane: 4, not_state: closed }", iconState: null), Is.True);
    }

    [TestCase("")]
    [TestCase("# Only a comment")]
    [TestCase("{}")]
    public void AnEmptyFileHasTheDefaults(string yaml) {
        var rules = Parse(yaml);
        var defaults = new View3DRules();

        Assert.Multiple(() => {
            Assert.That(rules.WallHeight, Is.EqualTo(defaults.WallHeight));
            Assert.That(rules.UprightLayer, Is.EqualTo(defaults.UprightLayer));
            Assert.That(rules.WindowLayer, Is.Null);
            Assert.That(rules.Boxes, Is.Empty);
            Assert.That(rules.VerbCategory, Is.Empty);
        });
    }

    [Test]
    public void ReadsEverySetting() {
        var rules = Parse("""
                          upright_plane: -4
                          upright_layer: 0.5
                          window_layer: 5
                          wall_height: 2
                          table_height: 0.5
                          table_front: 6
                          under_floor_plane: -4
                          floor_plane: -1
                          under_floor_depth: 0.125
                          bare_floors: [{ state: plating }]
                          clear_floors: [{ name: glass }, { name: catwalk }]
                          water: [{ name: water }, { name: shallows }]
                          deep_water: [{ name: deep water }]
                          water_surfaces: [{ plane: 7, state: water5 }]
                          water_depth: 0.25
                          deep_water_depth: 0.5
                          wade_plane: 10
                          turn_verbs: [MoveKey]
                          lobby_verbs:
                          - new-player-panel
                          - join
                          verb_category: OOC
                          tables:
                          - { plane: 4, layer: 0.5 } # Tables
                          """);

        Assert.Multiple(() => {
            Assert.That(rules.UprightPlane, Is.EqualTo(-4));
            Assert.That(rules.UprightLayer, Is.EqualTo(0.5f));
            Assert.That(rules.WindowLayer, Is.EqualTo(5));
            Assert.That(rules.WallHeight, Is.EqualTo(2));
            Assert.That(rules.TableHeight, Is.EqualTo(0.5f));
            Assert.That(rules.TableFront, Is.EqualTo(6));
            Assert.That(rules.UnderFloorPlane, Is.EqualTo(-4));
            Assert.That(rules.FloorPlane, Is.EqualTo(-1));
            Assert.That(rules.UnderFloorDepth, Is.EqualTo(0.125f));
            Assert.That(rules.BareFloors, Has.Count.EqualTo(1));
            Assert.That(rules.ClearFloors, Has.Count.EqualTo(2));
            Assert.That(rules.Water, Has.Count.EqualTo(2));
            Assert.That(rules.DeepWater, Has.Count.EqualTo(1));
            Assert.That(rules.WaterSurfaces, Has.Count.EqualTo(1));
            Assert.That(rules.WaterDepth, Is.EqualTo(0.25f));
            Assert.That(rules.DeepWaterDepth, Is.EqualTo(0.5f));
            Assert.That(rules.WadePlane, Is.EqualTo(10));
            Assert.That(rules.TurnVerbs, Is.EqualTo(new[] { "MoveKey" }));
            Assert.That(rules.LobbyVerbs, Is.EqualTo(new[] { "new-player-panel", "join" }));
            Assert.That(rules.VerbCategory, Is.EqualTo("OOC"));
            Assert.That(rules.Tables, Has.Count.EqualTo(1));
        });
    }

    [TestCase("doors: 5", "line 2: doors: there's a list where one value should be, or the other way around")]
    [TestCase("doors:", "line 2: doors")]
    [TestCase("doors: [5]", "line 2: doors")]
    [TestCase("doors: [~]", "line 2: doors")]
    [TestCase("doors: [[{ name: door }]]", "line 2: doors")]
    [TestCase("doors:\n- { name: door }\n- { nam: door }", "line 4: doors: there's no such thing as \"nam\"")]
    [TestCase("doors:\n- { name: [door] }", "line 2: doors: there's a list where one value should be, or the other way around")]
    [TestCase("doors:\n- { plane: four }", "line 3: doors")]
    [TestCase("doors:\n- { name: }", "line 3: doors: this doesn't say which atoms it's about")]
    [TestCase("doors:\n- {}", "line 3: doors: this doesn't say which atoms it's about")]
    [TestCase("doors:\n- { except: true }", "line 3: doors: this doesn't say which atoms it's about")]
    [TestCase("doros:\n- { name: door }", "line 2: doros: there's no such thing as \"doros\"")]
    [TestCase("table_height: -1", "line 2: table_height: it has to be more than 0 and at most 10 tiles")]
    [TestCase("table_height: NaN", "line 2: table_height: it has to be more than 0 and at most 10 tiles")]
    [TestCase("table_height: tall", "line 2: table_height")]
    [TestCase("under_floor_depth: -0.25", "line 2: under_floor_depth: it has to be from 0 to 1 tiles")]
    [TestCase("under_floor_depth: 8", "line 2: under_floor_depth: it has to be from 0 to 1 tiles")]
    [TestCase("water_depth: -0.25", "line 2: water_depth: it has to be from 0 to 1 tiles")]
    [TestCase("deep_water_depth: 1.5", "line 2: deep_water_depth: it has to be from 0 to 1 tiles")]
    [TestCase("table_front: -1", "line 2: table_front: it can't be less than 0")]
    [TestCase("table_front: 99999999999", "line 2: table_front")]
    [TestCase("verb_category: [OOC]", "line 2: verb_category")]
    [TestCase("[a, b]: c", "line 2: the name of a setting can't be a list")]
    public void LeavesOutOnlyTheSettingsWithMistakes(string yaml, string mistake) {
        var rules = _parser.Parse($"wall_height: 2\n{yaml}\nboxes: [{{ name: window }}]", out var mistakes)!;

        Assert.Multiple(() => {
            Assert.That(mistakes, Has.Count.EqualTo(1));
            Assert.That(mistakes.FirstOrDefault(), Does.StartWith(mistake));
            Assert.That(rules.WallHeight, Is.EqualTo(2));
            Assert.That(rules.Boxes, Has.Count.EqualTo(1));
            Assert.That(rules.Doors, Is.Empty);
            Assert.That(rules.TableHeight, Is.EqualTo(new View3DRules().TableHeight));
            Assert.That(rules.TableFront, Is.EqualTo(new View3DRules().TableFront));
        });
    }

    [TestCase("boxes: [", "line ")]
    [TestCase("boxes: []\n\tdoors: []", "line ")]
    [TestCase("boxes: []\nboxes: []", "line 2")]
    [TestCase("boxes: *unknown", "line 1")]
    [TestCase("- boxes", "it has to be a list of settings")]
    [TestCase("boxes", "it has to be a list of settings")]
    public void SaysWhatIsWrongWithAFileItCannotRead(string yaml, string mistake) {
        Assert.That(_parser.Parse(yaml, out var mistakes), Is.Null);
        Assert.That(mistakes, Has.Count.EqualTo(1));
        Assert.That(mistakes[0], Does.StartWith(mistake));
    }
}
