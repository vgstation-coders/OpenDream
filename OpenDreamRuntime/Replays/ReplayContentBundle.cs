using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Threading;
using OpenDreamPackaging;
using Robust.Packaging.AssetProcessing;
using Robust.Server.ServerStatus;
using Robust.Shared.Replays;
using Robust.Shared.Utility;

namespace OpenDreamRuntime.Replays;

/// <summary>
/// Puts the client into a replay. That makes the replay a "content bundle", which the SS14 launcher's
/// "Run content bundle/replay" button can open without a server.
/// </summary>
/// <remarks>
/// RobustToolbox can make a replay a content bundle too, but one that has the launcher download the client. It needs an
/// address where this version of the client stays up, and a server that hosts its own client only has the current one.
/// Without the game's icons and sounds, which a replay has already, the client is under 2 MB.
/// </remarks>
public static class ReplayContentBundle {
    /// <summary>
    /// What the launcher reads to run a content bundle. Without a "base_build" in it, the bundle has all of the client.
    /// </summary>
    public const string MetadataFile = "rt_content_bundle.json";

    /// <param name="writer">Where to write</param>
    /// <param name="serverDir">Where the server's executable is</param>
    /// <param name="engineVersion">The RobustToolbox version the launcher should run the client with</param>
    /// <param name="serverGC">Whether the replay is big enough for the client to need .NET's server garbage collector</param>
    /// <exception cref="IOException">The client's files aren't there. Nothing was written then.</exception>
    public static void Write(IReplayFileWriter writer, string serverDir, string engineVersion, bool serverGC) {
        var client = ReadClient(serverDir);
        foreach (var (path, data) in client.Files)
            writer.WriteBytes(new ResPath(path), data);

        writer.WriteBytes(new ResPath(MetadataFile), JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object> {
            ["server_gc"] = serverGC,
            ["engine_version"] = engineVersion
        }));
    }

    /// <summary>
    /// Reads the client that this server gives to players, from the same places as RobustToolbox's status host
    /// </summary>
    private static CollectFilesPass ReadClient(string serverDir) {
        var pass = new CollectFilesPass();

        // A packaged server has it as a zip
        var zipPath = Path.Combine(serverDir, "Content.Client.zip");
        if (File.Exists(zipPath)) {
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var entry in zip.Entries) {
                if (entry.Name == "") // A directory
                    continue;

                using var stream = entry.Open();
                pass.InjectFileFromMemory(entry.FullName, stream.CopyToArray());
            }

            return pass;
        }

        // One built from source has it in the repository. The files go straight to the pass and not through an
        // AssetGraph, which works on other threads: an exception there would end the server before the replay is written.
        var contentDir = DefaultMagicAczProvider.FindContentRootPath(IoCManager.Instance!);
        DreamPackaging.WriteClient(contentDir, pass, CancellationToken.None).GetAwaiter().GetResult();
        return pass;
    }

    private sealed class CollectFilesPass : AssetPass {
        public readonly List<(string Path, byte[] Data)> Files = new();

        protected override AssetFileAcceptResult AcceptFile(AssetFile file) {
            using var stream = file.Open();
            Files.Add((file.Path, stream.CopyToArray()));
            return AssetFileAcceptResult.Consumed;
        }
    }
}
