using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using OpenDreamRuntime.Replays;
using Robust.Packaging;
using Robust.Shared.Replays;
using Robust.Shared.Utility;

namespace Content.IntegrationTests;

/// <summary>
/// Checks that a replay gets what the SS14 launcher needs to open it, see <see cref="ReplayContentBundle"/>
/// </summary>
[TestFixture]
public sealed class ReplayContentBundleTests {
    // A server built from source, like this one, has the repository two folders up
    private static readonly string ResourcesDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "Resources"));

    [Test]
    public void HasTheWholeClient() {
        var writer = new Writer();
        ReplayContentBundle.Write(writer, AppContext.BaseDirectory, "1.2.3", true);

        var ignored = RobustClientPackaging.ClientIgnoredResources.Union(RobustSharedPackaging.SharedIgnoredResources).ToHashSet();
        var resources = Directory.EnumerateFiles(ResourcesDir, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(ResourcesDir, file).Replace('\\', '/'))
            .Where(path => !ignored.Contains(path.Split('/')[0]))
            .ToArray();

        Assert.That(resources, Has.Length.GreaterThan(50));
        Assert.That(writer.Files.Keys, Is.SupersetOf(resources));
        Assert.That(writer.Files.Keys, Is.SupersetOf(new[] {
            "Assemblies/OpenDreamClient.dll",
            "Assemblies/OpenDreamShared.dll",
            "manifest.yml" // Tells the launcher to add the browser
        }));
        Assert.That(writer.Files.Keys.Where(path => path.StartsWith("Rsc/")), Is.Empty, "The replay has its own icons and sounds");
    }

    /// <summary>
    /// A packaged server has the client as a zip, and no repository
    /// </summary>
    [Test]
    public void HasAPackagedServersClient() {
        var serverDir = Directory.CreateTempSubdirectory("opendream-replay-test-");
        try {
            using (var zip = ZipFile.Open(Path.Combine(serverDir.FullName, "Content.Client.zip"), ZipArchiveMode.Create)) {
                zip.CreateEntry("Assemblies/"); // A directory, which some tools add
                foreach (var name in new[] {"Assemblies/OpenDreamClient.dll", "manifest.yml"}) {
                    using var entry = zip.CreateEntry(name).Open();
                    entry.Write(Encoding.UTF8.GetBytes(name));
                }
            }

            var writer = new Writer();
            ReplayContentBundle.Write(writer, serverDir.FullName, "1.2.3", true);

            Assert.That(writer.Files.Keys, Is.EquivalentTo(new[] {
                "Assemblies/OpenDreamClient.dll", "manifest.yml", ReplayContentBundle.MetadataFile
            }));
            Assert.That(Encoding.UTF8.GetString(writer.Files["manifest.yml"]), Is.EqualTo("manifest.yml"));
        } finally {
            serverDir.Delete(true);
        }
    }

    [Test]
    public void MetadataHasNoClientToDownload() {
        var writer = new Writer();
        ReplayContentBundle.Write(writer, AppContext.BaseDirectory, "1.2.3", true);

        using var metadata = JsonDocument.Parse(writer.Files["rt_content_bundle.json"]);
        Assert.That(metadata.RootElement.GetProperty("engine_version").GetString(), Is.EqualTo("1.2.3"));
        Assert.That(metadata.RootElement.GetProperty("server_gc").GetBoolean(), Is.True);
        Assert.That(metadata.RootElement.TryGetProperty("base_build", out _), Is.False);
    }

    private sealed class Writer : IReplayFileWriter {
        public readonly Dictionary<string, byte[]> Files = new();

        public ResPath BaseReplayPath => ReplayConstants.ReplayZipFolder;

        public void WriteBytes(ResPath path, ReadOnlyMemory<byte> bytes, CompressionLevel compressionLevel) {
            Files.Add(path.ToString(), bytes.ToArray()); // Throws for a file that's there twice
        }
    }
}
