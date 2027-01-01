using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using OpenDreamClient.Resources;
using OpenDreamShared;
using OpenDreamShared.Replays;
using Robust.Client;
using Robust.Client.Replays.Loading;
using Robust.Client.Replays.Playback;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.CPUJob.JobQueues;
using Robust.Shared.CPUJob.JobQueues.Queues;
using Robust.Shared.Replays;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace OpenDreamClient.Replays;

/// <summary>
/// Opens a round replay recorded by an OpenDream server, gives the client the resources it holds, and returns to the
/// main menu when it's stopped. See <see cref="DreamReplaySystem"/> for what happens while it plays.
/// </summary>
public sealed partial class DreamReplayManager {
    [Dependency] private IReplayLoadManager _loadManager = default!;
    [Dependency] private IReplayPlaybackManager _playback = default!;
    [Dependency] private IBaseClient _client = default!;
    [Dependency] private IGameController _gameController = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private IFileDialogManager _fileDialogManager = default!;
    [Dependency] private IUserInterfaceManager _uiManager = default!;
    [Dependency] private IDreamResourceManager _dreamResourceManager = default!;
    [Dependency] private ILogManager _logManager = default!;

    // How long loading may take each frame, so the window keeps responding
    private const float LoadTimePerFrame = 1f / 30f;

    private ISawmill _sawmill = default!;
    private readonly JobQueue _jobQueue = new(LoadTimePerFrame);
    private LoadReplayJob? _loadJob;
    private RStopwatch _loadTime;
    private Label? _loadingLabel;
    private bool _autoLoadChecked;

    private ReplayResources? _resources;

    /// <summary>
    /// Whether a replay is loading or playing
    /// </summary>
    public bool Active => _loadJob != null || _playback.Replay != null;

    /// <summary>
    /// A replay is about to load, which changes some of the client's settings to the recording server's
    /// </summary>
    public event Action? LoadingStarted;

    public void Initialize() {
        _sawmill = _logManager.GetSawmill("opendream.replay");

        // replay_load, and anything else that starts a replay through the engine, loads it over several frames here
        _loadManager.LoadOverride += StartLoading;
        _playback.ReplayPlaybackStopped += OnPlaybackStopped;
    }

    public void FrameUpdate() {
        if (!_autoLoadChecked) {
            _autoLoadChecked = true;
            AutoLoad();
        }

        if (_loadJob == null)
            return;

        _jobQueue.Process();
        if (_loadJob.Status != JobStatus.Finished)
            return;

        var job = _loadJob;
        _loadJob = null;
        _gameController.TickUpdateOverride -= BlockTickUpdates;
        _loadingLabel?.Orphan();
        _loadingLabel = null;

        if (job.Exception == null)
            _sawmill.Info($"Loaded the replay in {_loadTime.Elapsed.TotalSeconds:F1} s");

        if (job.Exception != null) {
            _sawmill.Error($"Failed to load the replay: {job.Exception}");
            _uiManager.Popup($"Failed to load the replay: {job.Exception.Message}", "Replay");

            if (_playback.Replay != null)
                _playback.StopReplay();
            else
                Cleanup();
        }
    }

    /// <summary>
    /// Asks for a replay file and plays it
    /// </summary>
    public void OpenReplayDialog() {
        if (Active)
            return;

        _ = OpenReplayDialogAsync();
    }

    private async Task OpenReplayDialogAsync() {
        // Nothing awaits this, so an exception would otherwise go unseen
        try {
            var stream = await _fileDialogManager.OpenFile(new FileDialogFilters(new FileDialogFilters.Group("zip")), FileAccess.Read);
            if (stream == null)
                return;

            LoadReplay(stream);
        } catch (Exception e) {
            _sawmill.Error($"Failed to open a replay: {e}");
            _uiManager.Popup($"Failed to open the replay: {e.Message}", "Replay");
        }
    }

    /// <summary>
    /// Plays the replay in this zip file
    /// </summary>
    public void LoadReplay(Stream stream) {
        if (Active) {
            stream.Dispose();
            return;
        }

        ZipArchive archive;
        try {
            archive = new ZipArchive(stream, ZipArchiveMode.Read);
        } catch (Exception e) {
            stream.Dispose();
            _uiManager.Popup($"That isn't a replay: {e.Message}", "Replay");
            return;
        }

        StartLoading(new ReplayFileReaderZip(archive, ReplayConstants.ReplayZipFolder));
    }

    /// <summary>
    /// Plays the replay the launcher opened, or the one named by opendream.replay_file from the replay folder of the
    /// user data
    /// </summary>
    private void AutoLoad() {
        if (_cfg.GetCVar(CVars.LaunchContentBundle)) {
            // The launcher adds the files of what it opened to the client's own
            var bundle = new ReplayFileReaderResources(_resourceManager, ReplayConstants.ReplayZipFolder.ToRootedPath());
            if (bundle.Exists(ReplayConstants.FileMeta)) {
                StartLoading(bundle);
                return;
            }

            _sawmill.Error("The launcher opened a file that has no replay in it");
        }

        var file = _cfg.GetCVar(OpenDreamCVars.ReplayFile);
        if (string.IsNullOrEmpty(file))
            return;

        var path = new ResPath(_cfg.GetCVar(CVars.ReplayDirectory)) / file;
        path = path.ToRootedPath();
        if (!_resourceManager.UserData.Exists(path)) {
            _sawmill.Error($"opendream.replay_file: there's no replay at {path} in the user data");
            return;
        }

        LoadReplay(_resourceManager.UserData.OpenRead(path));
    }

    private void StartLoading(IReplayFileReader reader) {
        if (_loadJob != null || _playback.Replay != null) {
            reader.Dispose();
            return;
        }

        if (_client.RunLevel != ClientRunLevel.Initialize) {
            _uiManager.Popup("Disconnect from the server before playing a replay.", "Replay");
            reader.Dispose();
            return;
        }

        LoadingStarted?.Invoke();

        try {
            _resources = new ReplayResources(reader);
        } catch (Exception e) {
            _sawmill.Error($"Couldn't read the replay's resources: {e}");
            _resources = null;
        }

        if (_resources == null)
            _sawmill.Warning("This replay has no OpenDream resources; icons and sounds won't show");

        Func<int, byte[]?> source = _resources != null ? _resources.Get : _ => null;
        _dreamResourceManager.SetReplaySource(source);

        _loadingLabel = new Label {
            Text = "Loading replay...",
            FontColorOverride = Color.White,
            HorizontalAlignment = Control.HAlignment.Center,
            VerticalAlignment = Control.VAlignment.Center
        };
        LayoutContainer.SetAnchorPreset(_loadingLabel, LayoutContainer.LayoutPreset.Center);
        _uiManager.PopupRoot.AddChild(_loadingLabel);

        // The engine's tick updates mustn't run while the replay loads
        _gameController.TickUpdateOverride += BlockTickUpdates;
        _loadTime = RStopwatch.StartNew();
        _loadJob = new LoadReplayJob(LoadTimePerFrame, reader, _loadManager);
        _jobQueue.EnqueueJob(_loadJob);
    }

    private static void BlockTickUpdates(FrameEventArgs args) { }

    private void OnPlaybackStopped() {
        Cleanup();
    }

    private void Cleanup() {
        _resources = null; // The engine disposes the replay's file
        _dreamResourceManager.SetReplaySource(null);

        if (_client.RunLevel == ClientRunLevel.SinglePlayerGame)
            _client.StopSinglePlayer();
    }

    /// <summary>
    /// The icons and sounds a recording used, in packs that are each read once when first needed
    /// </summary>
    private sealed class ReplayResources {
        private readonly IReplayFileReader _reader;
        private readonly Dictionary<int, (int Pack, int Offset, int Length)> _index = new();
        private readonly Dictionary<int, byte[]> _packs = new();

        public ReplayResources(IReplayFileReader reader) {
            _reader = reader;

            if (!reader.Exists(OpenDreamReplay.ResourceIndexFile))
                throw new FileNotFoundException("The replay has no resource index");

            using var stream = reader.Open(OpenDreamReplay.ResourceIndexFile);
            using var binaryReader = new BinaryReader(stream);
            var count = binaryReader.ReadInt32();
            for (int i = 0; i < count; i++) {
                var id = binaryReader.ReadInt32();
                var pack = binaryReader.ReadInt32();
                var offset = binaryReader.ReadInt32();
                var length = binaryReader.ReadInt32();

                _index[id] = (pack, offset, length);
            }
        }

        public byte[]? Get(int resourceId) {
            if (!_index.TryGetValue(resourceId, out var entry))
                return null;

            if (!_packs.TryGetValue(entry.Pack, out var pack)) {
                using var stream = _reader.Open(OpenDreamReplay.ResourcePackFile(entry.Pack));
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                pack = memory.ToArray();
                _packs.Add(entry.Pack, pack);
            }

            return pack.AsSpan(entry.Offset, entry.Length).ToArray();
        }
    }
}
