using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamRuntime.Replays;
using Robust.Shared.ContentPack;
using Robust.Shared.Replays;
using Robust.Shared.Utility;

namespace Content.IntegrationTests;

public sealed partial class GameTests {
    /// <summary>
    /// The server doesn't wait for the disk when a recording stops. RobustToolbox's queue for it never empties once a
    /// write has failed, so with a full disk the server would wait forever.
    /// </summary>
    [Test]
    public async Task StoppingAReplayDoesntWaitForTheDisk() {
        var replay = _server.ResolveDependency<IReplayRecordingManager>();
        using var disk = new StalledDisk();

        await _server.WaitAssertion(() => Assert.That(replay.TryStartRecording(disk, "stalled")));
        await RunTicksSync(_client, _server, 5);

        var stop = _server.WaitPost(() => replay.StopRecording());
        var stopped = await Task.WhenAny(stop, Task.Delay(TimeSpan.FromSeconds(20))) == stop;
        disk.Resume(); // Before the assertion, or the other tests would be without a server
        await stop;
        Assert.That(stopped, "The server waited for the disk");

        // Everything still gets there
        var path = await disk.Written.WaitAsync(TimeSpan.FromSeconds(20));
        using var zip = new ZipArchive(disk.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read), ZipArchiveMode.Read);
        Assert.That(zip.Entries.Select(entry => entry.FullName), Is.SupersetOf(new[] {
            ReplayContentBundle.MetadataFile,
            "Assemblies/OpenDreamClient.dll",
            (ReplayConstants.ReplayZipFolder / ReplayConstants.FileMetaFinal).ToString()
        }));
    }

    /// <summary>
    /// A folder in memory whose files take no writes until <see cref="Resume"/>
    /// </summary>
    private sealed class StalledDisk : IWritableDirProvider, IDisposable {
        private readonly VirtualWritableDirProvider _files = new();
        private readonly ManualResetEventSlim _running = new();
        private readonly TaskCompletionSource<ResPath> _written = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>The file, once it's written and closed</summary>
        public Task<ResPath> Written => _written.Task;

        public string RootDir => null;

        public void Resume() => _running.Set();

        public void Dispose() => _running.Set(); // Not disposed, as the thread that writes may still be waiting for it

        public Stream Open(ResPath path, FileMode fileMode, FileAccess access, FileShare share) {
            var file = _files.Open(path, fileMode, access, share);
            return access == FileAccess.Read ? file : new StalledStream(file, _running, () => _written.TrySetResult(path));
        }

        public void CreateDir(ResPath path) => _files.CreateDir(path);
        public void Delete(ResPath path) => _files.Delete(path);
        public bool Exists(ResPath path) => _files.Exists(path);
        public (IEnumerable<ResPath> files, IEnumerable<ResPath> directories) Find(string pattern, bool recursive = true) => _files.Find(pattern, recursive);
        public IEnumerable<string> DirectoryEntries(ResPath path) => _files.DirectoryEntries(path);
        public bool IsDir(ResPath path) => _files.IsDir(path);
        public IWritableDirProvider OpenSubdirectory(ResPath path) => throw new NotSupportedException();
        public void Rename(ResPath oldPath, ResPath newPath) => _files.Rename(oldPath, newPath);
        public void OpenOsWindow(ResPath path) => throw new NotSupportedException();
    }

    private sealed class StalledStream(Stream file, ManualResetEventSlim running, Action closed) : Stream {
        public override bool CanRead => false;
        public override bool CanSeek => file.CanSeek;
        public override bool CanWrite => true;
        public override long Length => file.Length;
        public override long Position { get => file.Position; set => file.Position = value; }

        public override void Write(byte[] buffer, int offset, int count) {
            running.Wait();
            file.Write(buffer, offset, count);
        }

        public override void Flush() => file.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => file.Seek(offset, origin);
        public override void SetLength(long value) => file.SetLength(value);

        protected override void Dispose(bool disposing) {
            if (disposing) {
                file.Dispose();
                closed();
            }

            base.Dispose(disposing);
        }
    }
}
