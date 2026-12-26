using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using OpenDreamClient.Replays;
using OpenDreamRuntime.Replays;
using OpenDreamShared;
using Robust.Shared;
using Robust.Shared.Analyzers;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Player;
using Robust.Shared.Replays;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Robust.UnitTesting;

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

    private static readonly FieldInfo RecorderPlayers =
        typeof(DreamReplayRecorder).GetField("_playerManager", BindingFlags.Instance | BindingFlags.NonPublic)!;

    /// <summary>Has the recorder count a test's players instead of the engine's</summary>
    private static CountingPlayerManager CountPlayers(DreamReplayRecorder recorder) {
        var proxy = DispatchProxy.Create<ISharedPlayerManager, CountingPlayerManager>();
        var players = (CountingPlayerManager)(object)proxy;
        players.Engine = (ISharedPlayerManager)RecorderPlayers.GetValue(recorder);
        RecorderPlayers.SetValue(recorder, proxy);
        return players;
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
        CountingPlayerManager players = null;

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
            players = CountPlayers(recorder);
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
                RecorderPlayers.SetValue(recorder, players.Engine);
            });
        }
    }

    /// <summary>
    /// A recording that can't start, as when the server can't write to the replay folder, is tried once for as long as
    /// someone is connected. RobustToolbox shuts the server down after 10 ticks in a row with an exception.
    /// </summary>
    [Test]
    public async Task TriesOnceToRecordARound() {
        var cfg = _server.ResolveDependency<IConfigurationManager>();
        var userData = _server.ResolveDependency<IResourceManager>().UserData;
        var recorder = _server.ResolveDependency<DreamReplayRecorder>();
        var sawmill = _server.ResolveDependency<ILogManager>().GetSawmill("opendream.replay");
        var errors = new SandboxTests.ErrorCollector();
        var notAFolder = new ResPath("/not_a_folder");
        var failureLevel = cfg.GetCVar(RTCVars.FailureLogLevel);
        CountingPlayerManager players = null;

        await _server.WaitPost(() => {
            players = CountPlayers(recorder);
            userData.WriteAllText(notAFolder, string.Empty);
            sawmill.AddHandler(errors);
            cfg.SetCVar(RTCVars.FailureLogLevel, LogLevel.Fatal); // The errors are what's tested
            cfg.SetCVar(CVars.ReplayDirectory, notAFolder.ToString());
            cfg.SetCVar(OpenDreamCVars.ReplayRecordRounds, true);
        });

        try {
            for (var visit = 1; visit <= 2; visit++) {
                await _server.WaitPost(() => players.Players = 0);
                await RunTicksSync(_client, _server, 5);
                await _server.WaitPost(() => players.Players = 1);
                await RunTicksSync(_client, _server, 20);

                Assert.That(_server.IsAlive);
                Assert.That(errors.Messages, Has.Count.EqualTo(visit), string.Join('\n', errors.Messages));
            }
        } finally {
            await _server.WaitPost(() => {
                cfg.SetCVar(OpenDreamCVars.ReplayRecordRounds, false);
                cfg.SetCVar(CVars.ReplayDirectory, CVars.ReplayDirectory.DefaultValue);
                cfg.SetCVar(RTCVars.FailureLogLevel, failureLevel);
                sawmill.RemoveHandler(errors);
                userData.Delete(notAFolder);
                RecorderPlayers.SetValue(recorder, players.Engine);
            });
        }
    }

    /// <summary>
    /// A server that stops doesn't wait for a replay that someone has moved or deleted since it was finished
    /// </summary>
    [Test]
    public async Task DoesntWaitForAMovedReplay() {
        var replay = _server.ResolveDependency<IReplayRecordingManager>();
        var userData = _server.ResolveDependency<IResourceManager>().UserData;
        var recorder = _server.ResolveDependency<DreamReplayRecorder>();
        var path = ResPath.Empty;
        var written = Task.CompletedTask;
        void OnFinished(ReplayRecordingFinished finished) => path = finished.Path;

        await _server.WaitAssertion(() => {
            replay.RecordingFinished += OnFinished;
            Assert.That(replay.TryStartRecording(userData, "moved"));
        });
        await RunTicksSync(_client, _server, 5);
        await _server.WaitPost(() => {
            replay.StopRecording();
            replay.RecordingFinished -= OnFinished;
            written = replay.WaitWriteTasks();
        });
        await written.WaitAsync(TimeSpan.FromSeconds(20));

        await _server.WaitPost(() => userData.Delete(path));
        await Task.Run(recorder.WaitForFile).WaitAsync(TimeSpan.FromSeconds(10));
    }

    /// <summary>
    /// At 2x a replay plays twice as fast. It played at half the speed, and not at all at 8x.
    /// </summary>
    [Test]
    public async Task PlaysReplaysAtTheChosenSpeed() {
        await _client.WaitAssertion(() => {
            var timing = _client.ResolveDependency<IGameTiming>();
            var replays = _client.ResolveDependency<IEntitySystemManager>().GetEntitySystem<DreamReplaySystem>();
            var normalTick = timing.CalcAdjustedTickPeriod();

            try {
                foreach (var speed in DreamReplaySystem.SpeedOptions) {
                    replays.SetSpeed(speed);
                    Assert.That((timing.CalcAdjustedTickPeriod() * speed).TotalMilliseconds,
                        Is.EqualTo(normalTick.TotalMilliseconds).Within(0.01), $"Length of a tick at {speed}x, times {speed}");
                }
            } finally {
                replays.SetSpeed(1);
            }
        });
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
