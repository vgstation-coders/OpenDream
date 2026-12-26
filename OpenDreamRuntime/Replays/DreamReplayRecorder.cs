using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using OpenDreamRuntime.Rendering;
using OpenDreamRuntime.Resources;
using OpenDreamShared;
using OpenDreamShared.Dream;
using OpenDreamShared.Network.Messages;
using OpenDreamShared.Rendering;
using OpenDreamShared.Replays;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Replays;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Timing;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace OpenDreamRuntime.Replays;

/// <summary>
/// Adds to RobustToolbox's server replay recordings what OpenDream sends to one player's connection, which
/// RobustToolbox doesn't record: chat, sounds, screen objects, images and client info, each with who received it.
/// Also records every appearance that exists when a recording starts, and puts the icons and sounds the recording
/// used into the replay when it stops, so it plays without the server. The client goes in too, so the SS14 launcher can
/// open the replay, see <see cref="ReplayContentBundle"/>.
/// </summary>
/// <remarks>Not BYOND behaviour. See <see cref="OpenDreamCVars.ReplayRecordRounds"/>.</remarks>
public sealed partial class DreamReplayRecorder {
    [Dependency] private IReplayRecordingManager _replay = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ISharedPlayerManager _playerManager = default!;
    [Dependency] private IEntitySystemManager _entitySystemManager = default!;
    [Dependency] private DreamManager _dreamManager = default!;
    [Dependency] private DreamResourceManager _dreamResourceManager = default!;
    [Dependency] private ServerView3DRulesManager _view3DRules = default!;

    /// <summary>
    /// How big a pack of resources gets before the next one starts
    /// </summary>
    private const int ResourcePackSize = 16 * 1024 * 1024;

    /// <summary>
    /// How long to wait for a finished recording to be on disk
    /// </summary>
    private static readonly TimeSpan FileTimeout = TimeSpan.FromSeconds(45);

    private ISawmill _sawmill = default!;

    /// <summary>
    /// The resources the current recording used. Appearances can be registered on the PVS thread, hence the lock.
    /// </summary>
    private readonly HashSet<int> _resources = new();

    private readonly Lock _resourcesLock = new();

    // Output and sounds sent since the last flush. One sent to several players is kept once, with all of them.
    private readonly List<(ReplayPlayerMessage Message, List<NetUserId> Recipients)> _pending = new();
    private readonly Dictionary<(string Value, string? Control), int> _pendingOutputs = new();
    private readonly Dictionary<SoundKey, int> _pendingSounds = new();

    // Whether the recording is one that Update() started, and whether to leave the round alone until everyone has left
    private bool _recordingRound;
    private bool _waitUntilEmpty;
    private TimeSpan _lastOccupied;

    private ReplayRecordingFinished? _lastFinished;

    /// <summary>
    /// Whether a replay is being recorded. Everything else here does nothing while it isn't.
    /// </summary>
    public bool IsRecording => _replay.IsRecording;

    public void Initialize() {
        _sawmill = Logger.GetSawmill("opendream.replay");
        _replay.RecordingStarted += OnRecordingStarted;
        _replay.RecordingStopped2 += OnRecordingStopped;
        _replay.RecordingFinished += OnRecordingFinished;
    }

    /// <summary>
    /// Called every tick after DM code runs: starts or stops recording the round if it should, and records what was sent
    /// </summary>
    public void Update() {
        if (_dreamManager.Initialized)
            UpdateRoundRecording();

        Flush();
    }

    /// <summary>
    /// Records the round while someone is connected, and for a while after, as they may come back
    /// </summary>
    private void UpdateRoundRecording() {
        var emptyTimeout = _cfg.GetCVar(OpenDreamCVars.ReplayEmptyTimeout);

        if (_recordingRound && !_replay.IsRecording) {
            // It got too big, the disk is full, or an admin stopped it. Starting again at once would undo that.
            _recordingRound = false;
            _waitUntilEmpty = true;
        }

        // A player counts from when they start connecting, which is before DM code hears of them
        if (_playerManager.PlayerCount == 0 && emptyTimeout >= 0) {
            _waitUntilEmpty = false;

            if (_recordingRound && (_timing.CurTime - _lastOccupied).TotalSeconds >= emptyTimeout) {
                _sawmill.Info("Nobody is connected, so the recording stops until someone is");
                _recordingRound = false;
                Shutdown();
            }

            return;
        }

        _lastOccupied = _timing.CurTime;
        if (_recordingRound || _waitUntilEmpty || !_cfg.GetCVar(OpenDreamCVars.ReplayRecordRounds))
            return;

        if (_replay.IsRecording) {
            _sawmill.Info("Already recording a replay, so the round isn't recorded separately");
            _waitUntilEmpty = true;
            return;
        }

        try {
            _recordingRound = _replay.TryStartRecording(_resourceManager.UserData);
            if (!_recordingRound)
                _sawmill.Error("Couldn't start recording the round. Is replay.server_recording_enabled off?");
        } catch (Exception e) {
            // The server can't write to the replay folder, for one. RobustToolbox shuts the server down after 10 ticks
            // in a row with an exception, so this can't be left to fail again every tick.
            _sawmill.Error($"Couldn't start recording the round: {e}");
        }

        _waitUntilEmpty = !_recordingRound;
    }

    /// <summary>
    /// Stops the recording, if there is one, while the world still exists to finish it with
    /// </summary>
    public void Shutdown() {
        if (!_replay.IsRecording)
            return;

        Flush();
        _replay.StopRecording();
    }

    /// <summary>
    /// Waits until the recording that was stopped last is completely on disk, for when the process is about to end.
    /// </summary>
    /// <remarks>
    /// RobustToolbox writes the file on a thread of its own. Its IReplayRecordingManager.WaitWriteTasks() is meant for
    /// this, but returns at once, as nothing adds that thread's task to the ones it waits for. So look at the file.
    /// </remarks>
    public void WaitForFile() {
        if (_lastFinished is not { } replay)
            return;

        var waited = Stopwatch.StartNew();
        long size;
        while (!IsComplete(replay, out size)) {
            // A replay can be finished long before the server stops
            if (!replay.Directory.Exists(replay.Path)) {
                _sawmill.Info($"{replay.Path.Filename} was moved or deleted, so there's nothing to wait for");
                return;
            }

            if (waited.Elapsed > FileTimeout) {
                _sawmill.Error($"{replay.Path.Filename} still isn't completely written after {FileTimeout.TotalSeconds} seconds");
                return;
            }

            Thread.Sleep(20);
        }

        _sawmill.Info($"{replay.Path.Filename} is complete ({size / (1024f * 1024f):F1} MB)");
    }

    private static bool IsComplete(ReplayRecordingFinished replay, out long size) {
        size = 0;
        try {
            // Can't be opened while it's being written, and isn't a zip until its directory is written at the end
            using var file = replay.Directory.Open(replay.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            size = file.Length;
            return zip.GetEntry((ReplayConstants.ReplayZipFolder / ReplayConstants.FileMetaFinal).ToString()) != null;
        } catch (Exception e) when (e is IOException or InvalidDataException) {
            return false;
        }
    }

    public void RecordOutput(ICommonSession? session, string value, string? control) {
        if (session == null || !_replay.IsRecording)
            return;

        var key = (value, control);
        if (!_pendingOutputs.TryGetValue(key, out var index)) {
            index = _pending.Count;
            _pending.Add((new ReplayOutputMessage { Value = value, Control = control }, new()));
            _pendingOutputs.Add(key, index);
        }

        AddRecipient(index, session.UserId);
    }

    public void RecordSound(ICommonSession? session, MsgSound msg) {
        if (session == null || !_replay.IsRecording)
            return;

        var data = msg.SoundData;
        var key = new SoundKey(msg.ResourceId, (byte?)msg.Format, data.Channel, data.Volume, data.Offset, data.Length, data.Repeat, data.File,
            msg.Position is { } soundPosition ? new SoundPositionKey(soundPosition) : null);
        if (!_pendingSounds.TryGetValue(key, out var index)) {
            index = _pending.Count;
            _pending.Add((new ReplaySoundMessage {
                ResourceId = msg.ResourceId,
                Format = (byte?)msg.Format,
                Channel = data.Channel,
                Volume = data.Volume,
                Offset = data.Offset,
                Length = data.Length,
                Repeat = data.Repeat,
                File = data.File,
                Position = msg.Position is { } position ? new ReplaySoundPosition(position) : null
            }, new()));
            _pendingSounds.Add(key, index);

            if (msg.ResourceId is { } resourceId)
                AddResource(resourceId);
        }

        AddRecipient(index, session.UserId);
    }

    /// <summary>
    /// Records an entity event that was sent to one player: a screen object or image added or removed, or which mob is theirs
    /// </summary>
    public void RecordClientEvent(ICommonSession? session, EntityEventArgs ev) {
        if (session == null || !_replay.IsRecording)
            return;

        _replay.RecordServerMessage(new ReplayClientEventMessage { User = session.UserId, Event = ev });
    }

    public void RecordClientInfo(ICommonSession? session, MsgUpdateClientInfo msg) {
        if (session == null || !_replay.IsRecording)
            return;

        _replay.RecordServerMessage(MakeClientInfo(session, msg));
        if (msg.CursorResource != 0)
            AddResource(msg.CursorResource);
    }

    /// <summary>
    /// Records that a player got a new /client, whose screen and images start empty
    /// </summary>
    public void RecordClientReset(ICommonSession? session) {
        if (session == null || !_replay.IsRecording)
            return;

        _replay.RecordServerMessage(new ReplayClientResetMessage { User = session.UserId });
    }

    /// <summary>
    /// Puts a resource into the replay, if one is being recorded
    /// </summary>
    public void AddResource(int resourceId) {
        if (!_replay.IsRecording)
            return;

        lock (_resourcesLock) {
            _resources.Add(resourceId);
        }
    }

    /// <summary>
    /// Puts the icons an appearance draws with into the replay, if one is being recorded.
    /// Its overlays and underlays are appearances of their own, registered separately.
    /// </summary>
    public void AddAppearanceResources(ImmutableAppearance appearance) {
        if (!_replay.IsRecording)
            return;

        lock (_resourcesLock) {
            AddAppearanceResourcesLocked(appearance);
        }
    }

    private void AddAppearanceResourcesLocked(ImmutableAppearance appearance) {
        if (appearance.Icon is { } icon)
            _resources.Add(icon);

        foreach (var filter in appearance.Filters) {
            switch (filter) {
                case DreamFilterAlpha alpha: _resources.Add(alpha.Icon); break;
                case DreamFilterDisplace displace: _resources.Add(displace.Icon); break;
                case DreamFilterLayer layer: _resources.Add(layer.Icon); break;
            }
        }
    }

    /// <summary>
    /// Puts the icons of an object's particles into the replay, if one is being recorded
    /// </summary>
    public void AddParticleResources(DreamParticlesComponent.ParticleData particles) {
        foreach (var icon in particles.Icons)
            AddResource(icon.Icon);
    }

    private void AddRecipient(int pendingIndex, NetUserId user) {
        var recipients = _pending[pendingIndex].Recipients;
        if (!recipients.Contains(user))
            recipients.Add(user);
    }

    /// <summary>
    /// Records the output and sounds sent since the last flush
    /// </summary>
    private void Flush() {
        if (_pending.Count == 0)
            return;

        if (_replay.IsRecording) {
            foreach (var (message, recipients) in _pending) {
                message.Recipients = recipients.ToArray();
                _replay.RecordServerMessage(message);
            }
        }

        _pending.Clear();
        _pendingOutputs.Clear();
        _pendingSounds.Clear();
    }

    private static ReplayClientInfoMessage MakeClientInfo(ICommonSession session, MsgUpdateClientInfo msg) {
        return new ReplayClientInfoMessage {
            User = session.UserId,
            IconSize = msg.IconSize,
            ViewWidth = msg.View.Width,
            ViewHeight = msg.View.Height,
            ShowPopupMenus = msg.ShowPopupMenus,
            CursorResource = msg.CursorResource
        };
    }

    /// <summary>
    /// Records what a newly connected client would be sent: every appearance, and each player's mob, screen,
    /// images and client info
    /// </summary>
    private void OnRecordingStarted(MappingDataNode metadata, List<object> messages) {
        lock (_resourcesLock) {
            _resources.Clear();
        }

        _pending.Clear();
        _pendingOutputs.Clear();
        _pendingSounds.Clear();

        var world = _dreamManager.Initialized ? _dreamManager.WorldInstance : null;
        var worldName = WorldName();
        metadata[OpenDreamReplay.MetaKeyWorldName] = new ValueDataNode(worldName);

        messages.Add(new ReplayWorldInfoMessage {
            WorldName = worldName,
            IconSize = world?.IconSize ?? 32,
            ViewWidth = world?.DefaultView.Width ?? 15,
            ViewHeight = world?.DefaultView.Height ?? 15
        });
        messages.Add(_view3DRules.Rules);

        if (_entitySystemManager.TryGetEntitySystem<ServerAppearanceSystem>(out var appearanceSystem)) {
            var appearances = appearanceSystem.GetAllAppearances();
            lock (_resourcesLock) {
                foreach (var appearance in appearances.Values)
                    AddAppearanceResourcesLocked(appearance);
            }

            messages.Add(appearanceSystem.MakeNewAppearancesEvent(appearances.Values, appearances.Count));
        }

        var particles = _entityManager.AllEntityQueryEnumerator<DreamParticlesComponent>();
        while (particles.MoveNext(out var component))
            AddParticleResources(component.Data);

        _entitySystemManager.TryGetEntitySystem<ServerScreenOverlaySystem>(out var screenSystem);
        _entitySystemManager.TryGetEntitySystem<ServerClientImagesSystem>(out var imagesSystem);
        _entitySystemManager.TryGetEntitySystem<ServerClientMobSystem>(out var clientMobSystem);
        _entitySystemManager.TryGetEntitySystem<ServerClientColorSystem>(out var clientColorSystem);
        foreach (var connection in _dreamManager.Connections) {
            if (connection.Session is not { } session || connection.Client is not { } client)
                continue;

            messages.Add(new ReplayClientResetMessage { User = session.UserId });

            var clientInfo = connection.MakeClientInfo();
            messages.Add(MakeClientInfo(session, clientInfo));
            if (clientInfo.CursorResource != 0)
                AddResource(clientInfo.CursorResource);

            if (clientMobSystem != null)
                messages.Add(new ReplayClientEventMessage { User = session.UserId, Event = clientMobSystem.MakeMobEvent(connection.Mob) });
            if (clientColorSystem?.MakeColorEvent(client) is { } colorEvent)
                messages.Add(new ReplayClientEventMessage { User = session.UserId, Event = colorEvent });

            if (screenSystem != null) {
                foreach (var screenObject in client.Screen.Enumerate()) {
                    if (screenSystem.MakeAddEvent(screenObject) is { } ev)
                        messages.Add(new ReplayClientEventMessage { User = session.UserId, Event = ev });
                }
            }

            if (imagesSystem != null) {
                foreach (var image in client.Images.Enumerate()) {
                    if (imagesSystem.MakeAddEvent(image) is { } ev)
                        messages.Add(new ReplayClientEventMessage { User = session.UserId, Event = ev });
                }
            }
        }
    }

    /// <summary>
    /// world.name, or an empty string before the world exists
    /// </summary>
    private string WorldName() {
        if (!_dreamManager.Initialized)
            return string.Empty;

        using var nameValue = _dreamManager.WorldInstance.GetVariable("name");
        nameValue.TryGetValueAsString(out var name);
        return name ?? string.Empty;
    }

    private void OnRecordingStopped(ReplayRecordingStopped args) {
        // An exception here would keep RobustToolbox from writing the rest of what a replay needs to be opened
        try {
            WriteResources(args);
            args.Metadata[OpenDreamReplay.MetaKeyWorldName] = new ValueDataNode(WorldName()); // The world may have named itself since
        } catch (Exception e) {
            _sawmill.Error($"Couldn't write all of the replay's resources: {e}");
        }

        try {
            WriteContentBundle(args.Writer);
        } catch (Exception e) {
            _sawmill.Warning($"Couldn't put the client into the replay, so the launcher won't open it: {e.Message}");
        }
    }

    /// <summary>
    /// Puts the client into the replay, unless RobustToolbox has the launcher download it. It does that when
    /// replay.make_content_bundle is on and the server's build info says where from.
    /// </summary>
    private void WriteContentBundle(IReplayFileWriter writer) {
        bool IsSet(CVarDef<string> cvar) => _cfg.GetCVar(cvar) != string.Empty;
        var hasZip = IsSet(CVars.BuildDownloadUrl) && IsSet(CVars.BuildHash);
        var hasManifest = IsSet(CVars.BuildManifestUrl) && IsSet(CVars.BuildManifestDownloadUrl) && IsSet(CVars.BuildManifestHash);
        if (_cfg.GetCVar(CVars.ReplayMakeContentBundle) && (hasZip || hasManifest))
            return;

        var serverGCSize = _cfg.GetCVar(CVars.ReplayServerGCSizeThreshold); // In kB, negative for never
        var serverGC = serverGCSize >= 0 && _replay.GetReplayStats().Size / 1024 >= serverGCSize;

        ReplayContentBundle.Write(writer, AppContext.BaseDirectory, _cfg.GetCVar(CVars.BuildEngineVersion), serverGC);
        _sawmill.Info("Put the client into the replay, so the SS14 launcher's \"Run content bundle/replay\" button opens it");
    }

    /// <summary>
    /// Writes the resources the recording used into the replay
    /// </summary>
    private void WriteResources(ReplayRecordingStopped args) {
        Flush();

        int[] resourceIds;
        lock (_resourcesLock) {
            resourceIds = _resources.ToArray();
            _resources.Clear();
        }

        Array.Sort(resourceIds);

        // Index: count, then (id, pack, offset, length) for each resource
        using var index = new MemoryStream();
        using var indexWriter = new BinaryWriter(index);
        var pack = new MemoryStream();
        var packWriter = new BinaryWriter(pack);
        var packNumber = 0;
        var written = 0;
        long totalSize = 0;

        indexWriter.Write(0); // The count, filled in at the end

        void WritePack() {
            if (pack.Length == 0)
                return;

            args.Writer.WriteBytes(args.Writer.BaseReplayPath / OpenDreamReplay.ResourcePackFile(packNumber),
                pack.GetBuffer().AsMemory(0, (int)pack.Length), CompressionLevel.Fastest);
            packNumber++;
            pack = new MemoryStream();
            packWriter = new BinaryWriter(pack);
        }

        foreach (var resourceId in resourceIds) {
            if (!_dreamResourceManager.TryLoadResource(resourceId, out var resource))
                continue;

            byte[]? data;
            try {
                data = resource.ClientData; // What the client would have loaded
            } catch (Exception e) {
                _sawmill.Warning($"Couldn't read resource {resourceId} ({resource.ResourcePath}) for the replay: {e.Message}");
                continue;
            }

            if (data == null)
                continue;

            if (pack.Length > 0 && pack.Length + data.Length > ResourcePackSize)
                WritePack();

            indexWriter.Write(resourceId);
            indexWriter.Write(packNumber);
            indexWriter.Write((int)pack.Length);
            indexWriter.Write(data.Length);
            packWriter.Write(data);
            written++;
            totalSize += data.Length;
        }

        WritePack();

        indexWriter.Flush();
        index.Position = 0;
        indexWriter.Write(written);
        indexWriter.Flush();
        args.Writer.WriteBytes(args.Writer.BaseReplayPath / OpenDreamReplay.ResourceIndexFile, index.ToArray());

        args.Metadata[OpenDreamReplay.MetaKeyResourceCount] = new ValueDataNode(written.ToString());
        _sawmill.Info($"Put {written} resources ({totalSize / (1024f * 1024f):F1} MB) into the replay");
    }

    private void OnRecordingFinished(ReplayRecordingFinished args) {
        _lastFinished = args;
        _sawmill.Info($"Replay saved as {args.Path.Filename}, in {_cfg.GetCVar(CVars.ReplayDirectory)} in the server's data folder");
    }

    // A 3D sound's position is usually relative to the player, so players who heard it from different places get a
    // message each
    private readonly record struct SoundKey(int? ResourceId, byte? Format, ushort Channel, ushort Volume, float Offset,
        float Length, byte Repeat, string File, SoundPositionKey? Position);

    private readonly record struct SoundPositionKey(Vector3 Offset, float Falloff, NetEntity? AtomEntity,
        (int X, int Y, int Z)? AtomTurf, Vector3 TransformX, Vector3 TransformY, Vector3 TransformOffset) {
        public SoundPositionKey(SoundPosition position) : this(position.Offset, position.Falloff, position.AtomEntity,
            position.AtomTurf, position.TransformX, position.TransformY, position.TransformOffset) { }
    }
}
