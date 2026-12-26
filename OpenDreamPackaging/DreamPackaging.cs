using Robust.Packaging;
using Robust.Packaging.AssetProcessing;
using Robust.Packaging.AssetProcessing.Passes;

namespace OpenDreamPackaging;

public static class DreamPackaging {
    public static async Task WriteResources(
        string contentDir,
        string dreamRootDir,
        string[] resources,
        AssetPass pass,
        IPackageLogger logger,
        CancellationToken cancel)
    {
        var graph = new RobustClientAssetGraph();
        pass.Dependencies.Add(new AssetPassDependency(graph.Output.Name));

        AssetGraph.CalculateGraph(graph.AllPasses.Append(pass).ToArray(), logger);

        var inputPass = graph.Input;

        await WriteClient(contentDir, inputPass, cancel);

        WriteRscResources(dreamRootDir, resources, null, inputPass);

        inputPass.InjectFinished();
    }

    /// <summary>
    /// Writes the client's assemblies and resources, without the game's icons and sounds
    /// </summary>
    public static async Task WriteClient(string contentDir, AssetPass inputPass, CancellationToken cancel) {
        await RobustSharedPackaging.WriteContentAssemblies(
            inputPass,
            contentDir,
            "Content.Client",
            new[] { "OpenDreamClient", "OpenDreamShared" },
            cancel: cancel);

        await RobustClientPackaging.WriteClientResources(contentDir, inputPass, cancel);
    }

    public static void WriteRscResources(string dreamRootDir, string[] resources,
        Dictionary<int, byte[]>? extraResources, AssetPassPipe inputPass) {
        for (var i = 0; i < resources.Length; i++) {
            var resource = resources[i].Replace('\\', Path.DirectorySeparatorChar);
            // The game client only knows a resource ID, so that's what we name the files.
            // (0 is special and taken, so we start counting at 1)
            var path = $"Rsc/{i + 1}";
            var diskPath = Path.Combine(dreamRootDir, resource);

            // A GIF or JPEG icon goes to clients as a DMI, which is all they can decode
            if (OtherIconFormats.TryConvertFile(diskPath, out var dmi))
                inputPass.InjectFileFromMemory(path, dmi);
            else
                inputPass.InjectFileFromDisk(path, diskPath);
        }

        if (extraResources == null)
            return;

        foreach (var (resourceId, data) in extraResources) {
            var path = $"Rsc/{resourceId}";

            inputPass.InjectFileFromMemory(path, data);
        }
    }
}
