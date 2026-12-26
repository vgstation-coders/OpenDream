using System;
using System.Collections.Generic;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using NUnit.Framework;
using OpenDreamRuntime.Replays;
using Robust.Shared.Replays;
using Robust.Shared.Utility;

namespace Content.IntegrationTests;

/// <summary>
/// Checks that a replay gets what the SS14 launcher needs to open it, see <see cref="ReplayContentBundle"/>
/// </summary>
[TestFixture]
public sealed class ReplayContentBundleTests {
    [Test]
    public void HasTheWholeClient() {
        var writer = new Writer();
        ReplayContentBundle.Write(writer, "1.2.3", true);

        Assert.That(writer.Files.Keys, Is.SupersetOf(new[] {
            "Assemblies/OpenDreamClient.dll",
            "Assemblies/OpenDreamShared.dll",
            "manifest.yml", // Tells the launcher to add the browser
            "keybinds.yml",
            "Shaders/light.swsl",
            "OpenDream/ReplayInterface.dmf"
        }));
        Assert.That(writer.Files.Keys.Where(path => path.StartsWith("Rsc/")), Is.Empty, "The replay has its own icons and sounds");
    }

    [Test]
    public void MetadataHasNoClientToDownload() {
        var writer = new Writer();
        ReplayContentBundle.Write(writer, "1.2.3", true);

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
