using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamRuntime.Replays;
using OpenDreamShared;
using Robust.Shared.Analyzers;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Player;
using Robust.Shared.Replays;
using Robust.Shared.Timing;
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

    /// <summary>The engine's player manager, but with as many players as a test wants</summary>
    [Virtual]
    public class CountingPlayerManager : DispatchProxy {
        public ISharedPlayerManager Engine;
        public int Players;

        protected override object Invoke(MethodInfo method, object[] args) {
            return method!.Name == "get_PlayerCount" ? Players : method.Invoke(Engine, args);
        }
    }

    /// <summary>
    /// A round is recorded while someone is connected and until they've been gone for a while. Whoever connects after
    /// that starts another recording.
    /// </summary>
    [Test]
    public async Task RecordsRoundsWhileSomeoneIsConnected() {
        var cfg = _server.ResolveDependency<IConfigurationManager>();
        var replay = _server.ResolveDependency<IReplayRecordingManager>();
        var second = (int)_server.ResolveDependency<IGameTiming>().TickRate;
        var recorder = _server.ResolveDependency<DreamReplayRecorder>();
        var playersField = typeof(DreamReplayRecorder).GetField("_playerManager", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var engine = (ISharedPlayerManager)playersField.GetValue(recorder);
        var proxy = DispatchProxy.Create<ISharedPlayerManager, CountingPlayerManager>();
        var players = (CountingPlayerManager)(object)proxy;
        players.Engine = engine;

        var finished = 0;
        void OnFinished(ReplayRecordingFinished _) => finished++;

        // Whether it's recording and how many recordings are finished, after some time with this many players
        async Task AssertAfter(int playerCount, int ticks, bool recording, int recordings, string when) {
            await _server.WaitPost(() => players.Players = playerCount);
            await RunTicksSync(_client, _server, ticks);
            Assert.That((replay.IsRecording, finished), Is.EqualTo((recording, recordings)), when);
        }

        // A recording's file is named after the second it starts in
        Task NextFileName() => Task.Delay(1100);

        await _server.WaitPost(() => {
            playersField.SetValue(recorder, proxy);
            replay.RecordingFinished += OnFinished;
            cfg.SetCVar(OpenDreamCVars.ReplayEmptyTimeout, 2f);
            cfg.SetCVar(OpenDreamCVars.ReplayRecordRounds, true);
        });

        try {
            await AssertAfter(0, 3 * second, false, 0, "Nobody has connected yet");
            await AssertAfter(1, 2, true, 0, "Someone connected");
            await AssertAfter(0, second, true, 0, "They only just left");
            await AssertAfter(1, 3 * second, true, 0, "They came back in time");
            await AssertAfter(0, 3 * second, false, 1, "They left for good");

            await NextFileName();
            await AssertAfter(2, 2, true, 1, "Others connected");
            await _server.WaitPost(() => replay.StopRecording());
            await NextFileName();
            await AssertAfter(2, second, false, 2, "An admin stopped it, or it got too big");
            await AssertAfter(0, 2, false, 2, "They left");
            await AssertAfter(1, 2, true, 2, "Someone connected after that");

            await _server.WaitPost(() => cfg.SetCVar(OpenDreamCVars.ReplayRecordRounds, false));
            await AssertAfter(1, second, true, 2, "Turned off, which leaves the current recording");
            await AssertAfter(0, 3 * second, false, 3, "That one stops too");
            await AssertAfter(1, 2, false, 3, "It's still off");

            await _server.WaitPost(() => {
                cfg.SetCVar(OpenDreamCVars.ReplayEmptyTimeout, -1f);
                cfg.SetCVar(OpenDreamCVars.ReplayRecordRounds, true);
            });
            await NextFileName();
            await AssertAfter(0, 3 * second, true, 3, "Recording empty rounds too");
        } finally {
            await _server.WaitPost(() => {
                cfg.SetCVar(OpenDreamCVars.ReplayRecordRounds, false);
                cfg.SetCVar(OpenDreamCVars.ReplayEmptyTimeout, OpenDreamCVars.ReplayEmptyTimeout.DefaultValue);
                replay.StopRecording();
                replay.RecordingFinished -= OnFinished;
                playersField.SetValue(recorder, engine);
            });
        }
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
