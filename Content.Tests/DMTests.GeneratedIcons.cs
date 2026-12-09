using System.IO;
using NUnit.Framework;
using OpenDreamRuntime;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Resources;
using OpenDreamShared.Dream;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using BlendType = OpenDreamRuntime.Objects.DreamIconOperationBlend.BlendType;

namespace Content.Tests;

public sealed partial class DMTests {
    /// <summary>
    /// An /icon made the same way as an earlier one reuses its generated DMI instead of drawing a new one
    /// </summary>
    [Test]
    public void GeneratedIconsAreReused() {
        string initialDirectory = Directory.GetCurrentDirectory();
        string? compiledFile = Compile(new DMCompiler.DMCompiler(), Path.Join(initialDirectory, TestsDirectory, "Icon", "GeneratedIconReuse.dm"));

        try {
            // Any world will do; this one sits next to hanoi.dmi
            Assert.That(compiledFile is not null && _dreamMan.LoadJson(compiledFile), "Failed to load a world");
            CheckGeneratedIconReuse();
        } finally {
            Cleanup(compiledFile);
            Directory.SetCurrentDirectory(initialDirectory);
        }
    }

    private void CheckGeneratedIconReuse() {
        var resourceManager = IoCManager.Resolve<DreamResourceManager>();
        var hanoi = (IconResource)resourceManager.LoadResource("hanoi.dmi");

        // Like `'hanoi.dmi' + color`
        DreamIcon Blended(string color) {
            var icon = new DreamIcon(_dreamMan, resourceManager);
            icon.InsertStates(hanoi, DreamValue.Null, DreamValue.Null, DreamValue.Null);
            icon.ApplyOperation(new DreamIconOperationBlendColor(BlendType.Add, 0, 0, Color.FromHex(color)));
            return icon;
        }

        var hits = resourceManager.GeneratedIcons.Hits;
        var red = Blended("#ff0000").GenerateDMI();
        Assert.That(Blended("#ff0000").GenerateDMI(), Is.SameAs(red));
        Assert.That(resourceManager.GeneratedIcons.Hits, Is.EqualTo(hits + 1));

        var green = Blended("#00ff00").GenerateDMI();
        Assert.That(green, Is.Not.SameAs(red));

        // The bottom left pixel of "gradient" is blue
        var gradient = red.DMI.States["gradient"].Directions[AtomDirection.South][0];
        Assert.That(red.Texture[gradient.X, gradient.Y + 31].ToHex(), Is.EqualTo("FF00FFFF"));
        gradient = green.DMI.States["gradient"].Directions[AtomDirection.South][0];
        Assert.That(green.Texture[gradient.X, gradient.Y + 31].ToHex(), Is.EqualTo("00FFFFFF"));

        // Changing an icon after generating it gives it a new DMI, and leaves the old one for icons made like it was
        var changed = Blended("#ff0000");
        Assert.That(changed.GenerateDMI(), Is.SameAs(red));
        changed.ApplyOperation(new DreamIconOperationBlendColor(BlendType.Add, 0, 0, Color.FromHex("#00ff00")));
        var changedDMI = changed.GenerateDMI();
        Assert.That(changedDMI, Is.Not.SameAs(red));
        Assert.That(changedDMI, Is.Not.SameAs(green));
        gradient = changedDMI.DMI.States["gradient"].Directions[AtomDirection.South][0];
        Assert.That(changedDMI.Texture[gradient.X, gradient.Y + 31].ToHex(), Is.EqualTo("FFFFFFFF"));
        Assert.That(Blended("#ff0000").GenerateDMI(), Is.SameAs(red));

        // A copy made before the change is unaffected by it
        var original = Blended("#ff0000");
        var copy = new DreamIcon(_dreamMan, resourceManager);
        copy.CopyFrom(original);
        original.ApplyOperation(new DreamIconOperationBlendColor(BlendType.Add, 0, 0, Color.FromHex("#00ff00")));
        Assert.That(copy.GenerateDMI(), Is.SameAs(red));
        Assert.That(original.GenerateDMI(), Is.SameAs(changedDMI));
    }
}
