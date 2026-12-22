using System.IO;
using System.Text.Json;
using DMCompiler.Json;
using NUnit.Framework;
using OpenDreamRuntime.Resources;
using Robust.Shared.IoC;
using Robust.Shared.Serialization.Manager;

namespace Content.Tests;

public sealed partial class DMTests {
    /// <summary>
    /// The images of a skin don't take the resource IDs of the files compiled after it, such as another skin.
    /// Clients find those files by ID in the package they download, which numbers them by their place in the compiled list.
    /// </summary>
    [Test]
    public void SkinImagesDontShiftResourceIds() {
        string initialDirectory = Directory.GetCurrentDirectory();
        string icon = Path.Join(initialDirectory, TestsDirectory, "Icon", "hanoi.dmi");
        string project = Directory.CreateTempSubdirectory("SkinImages").FullName;
        var serializationManager = IoCManager.Resolve<ISerializationManager>();
        serializationManager.Initialize(); // Reads the skins, and these tests don't otherwise start it

        try {
            File.Copy(icon, Path.Join(project, "first.dmi"));
            File.Copy(icon, Path.Join(project, "second.dmi"));
            File.WriteAllText(Path.Join(project, "skin.dmf"), Skin("first.dmi", "second.dmi"));
            File.WriteAllText(Path.Join(project, "other_skin.dmf"), Skin());
            File.WriteAllText(Path.Join(project, "game.dm"), "#include \"skin.dmf\"\n#include \"other_skin.dmf\"\n");

            string? compiledFile = Compile(new DMCompiler.DMCompiler(), Path.Join(project, "game.dm"));
            Assert.That(compiledFile, Is.Not.Null, "Failed to compile the game");
            string[] compiled = JsonSerializer.Deserialize<DreamCompiledJson>(File.ReadAllText(compiledFile!))!.Resources!;
            Assert.That(compiled, Is.EqualTo(new[] { "skin.dmf", "other_skin.dmf" }), "The images shouldn't be in the compiled list");

            Assert.That(_dreamMan.LoadJson(compiledFile), "Failed to load the game");
            var resourceManager = IoCManager.Resolve<DreamResourceManager>();
            for (var i = 0; i < compiled.Length; i++) {
                Assert.That(resourceManager.TryLoadResource(compiled[i], out var resource), $"{compiled[i]} wasn't loaded");
                Assert.That(resource!.Id, Is.EqualTo(i + 1), $"{compiled[i]} has the wrong ID"); // 0 is the console
            }

            // The images are still there for clients to ask for, after the compiled files
            foreach (var image in new[] { "first.dmi", "second.dmi" }) {
                Assert.That(resourceManager.TryLoadResource(image, out var resource), $"{image} wasn't loaded");
                Assert.That(resource!.Id, Is.GreaterThan(compiled.Length), $"{image} has a compiled file's ID");
            }
        } finally {
            serializationManager.Shutdown();
            Directory.SetCurrentDirectory(initialDirectory); // Loading the game changed it
            Directory.Delete(project, true);
        }
    }

    /// <summary>A skin with a button for each of these images</summary>
    private static string Skin(params string[] images) {
        var skin = "window \"mainwindow\"\n\telem \"mainwindow\"\n\t\ttype = MAIN\n\t\tis-default = true\n";
        foreach (var image in images)
            skin += $"\telem \"{Path.GetFileNameWithoutExtension(image)}\"\n\t\ttype = BUTTON\n\t\timage = '{image}'\n";

        return skin;
    }
}
