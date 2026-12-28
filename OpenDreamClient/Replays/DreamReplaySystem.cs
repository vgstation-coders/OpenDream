using System.IO;
using System.Linq;
using System.Text;
using System.Web;
using OpenDreamClient.Audio;
using OpenDreamClient.Interface;
using OpenDreamClient.Rendering;
using OpenDreamClient.Rendering.View3D;
using OpenDreamClient.Resources;
using OpenDreamClient.Resources.ResourceTypes;
using OpenDreamShared;
using OpenDreamShared.Dream;
using OpenDreamShared.Network.Messages;
using OpenDreamShared.Rendering;
using OpenDreamShared.Replays;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.Replays.Playback;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using static OpenDreamShared.Rendering.SharedAppearanceSystem;
using static OpenDreamShared.Rendering.SharedClientImagesSystem;
using static OpenDreamShared.Rendering.SharedScreenOverlaySystem;

namespace OpenDreamClient.Replays;

/// <summary>
/// Shows a round replay: a camera that moves freely or follows a player (with their screen, images, sight, chat and
/// sounds), and controls for the time, the perspective and the speed. <see cref="DreamReplayManager"/> loads it.
/// </summary>
/// <remarks>
/// The engine plays back the recorded game states. What the server sent to one player only (chat, sounds, screen
/// objects, images, client info) is recorded as OpenDream's own replay messages. Seeking only restores entities, so
/// this keeps a timeline of each player's messages, read ahead of where the replay is, and works out what the followed
/// player had at any moment from it.
/// </remarks>
internal sealed partial class DreamReplaySystem : EntitySystem {
    [Dependency] private IReplayPlaybackManager _playback = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IDreamInterfaceManager _interfaceManager = default!;
    [Dependency] private IDreamResourceManager _dreamResourceManager = default!;
    [Dependency] private IDreamSoundEngine _soundEngine = default!;
    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private IUserInterfaceManager _uiManager = default!;
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ClientView3DRulesManager _view3DRules = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private ClientAppearanceSystem _appearanceSystem = default!;
    [Dependency] private ClientScreenOverlaySystem _screenSystem = default!;
    [Dependency] private ClientImagesSystem _imagesSystem = default!;
    [Dependency] private ClientColorSystem _clientColorSystem = default!;
    [Dependency] private ClientMobSystem _clientMobSystem = default!;

    private static readonly ResPath ReplayInterfaceFile = new("/OpenDream/ReplayInterface.dmf");

    // How many replay indices ahead of the current one are read, so appearances arrive before the states using them
    private const int ReadAheadStates = 2;

    // How many lines of chat a seek or a change of perspective shows again
    private const int ChatLinesShown = 200;

    // The free camera's speed in tiles a second, and how much faster it goes with shift held
    private const float CameraSpeed = 12f;
    private const float CameraFastMultiplier = 3f;

    // What the free camera sees in the dark: everything within view
    private const int FreeCameraSeeInDark = 100;

    // How many states to wait before looking for plane masters for the free camera again
    private const int ReferenceSearchInterval = 30;

    private static readonly float[] Speeds = [0.25f, 0.5f, 1f, 2f, 4f, 8f];

    private ISawmill _sawmill = default!;

    // The timelines, read from the replay up to _readUpTo
    private int _readUpTo = -1;
    private bool _readInitialMessages;
    private bool _appearancesSet;
    private readonly List<NewAppearancesEvent> _initialAppearances = new();
    private readonly Dictionary<NetUserId, List<(int Index, object Message)>> _playerEvents = new();
    private readonly List<(int Index, ReplayOutputMessage Message)> _outputs = new();
    private readonly Dictionary<NetUserId, string> _playerNames = new();
    private ReplayWorldInfoMessage _worldInfo = new() { IconSize = 32, ViewWidth = 15, ViewHeight = 15 };

    // What's shown
    private NetUserId? _followedPlayer; // Whose view is shown, or null for the free camera
    private NetEntity _followedMob; // The shown player's mob, whose sight they see with
    private EntityUid? _followedEntity; // An entity the free camera follows
    private NetUserId? _referencePlayer; // Whose plane masters the free camera uses, since vgstation13 draws with them
    private int _referenceSearchIndex; // When a player with plane masters was last looked for
    private bool _perspectiveDirty = true;
    private int _appliedIndex = -1;
    private int _eventCursor; // How many of the shown player's events have been applied
    private int _outputCursor; // How many outputs have been shown
    private readonly HashSet<NetEntity> _screen = new();
    private ViewRange _freeView = new(15);

    private EntityUid? _camera;
    private Vector2i _cameraTile;
    private MapId _cameraMap = MapId.Nullspace;
    private bool _pageUpWasDown, _pageDownWasDown, _zoomInWasDown, _zoomOutWasDown;

    private ReplayPanel? _panel;

    public bool Replaying => _playback.Replay != null;

    public override void Initialize() {
        _sawmill = Logger.GetSawmill("opendream.replay");

        UpdatesAfter.Add(typeof(AtomGlideSystem)); // The followed eye has moved this frame
        UpdatesBefore.Add(typeof(EyeSystem)); // The camera has to move before the eye follows it
        UpdatesBefore.Add(typeof(ClientImagesSystem)); // It finds what the images are on

        _playback.ReplayPlaybackStarted += OnPlaybackStarted;
        _playback.ReplayPlaybackStopped += OnPlaybackStopped;
        _playback.BeforeApplyState += OnBeforeApplyState;
        _playback.HandleReplayMessage += OnHandleReplayMessage;
        _playback.ReplayCheckpointReset += OnCheckpointReset;
        _playback.BeforeSetTick += OnBeforeSetTick;
    }

    public override void Shutdown() {
        _playback.ReplayPlaybackStarted -= OnPlaybackStarted;
        _playback.ReplayPlaybackStopped -= OnPlaybackStopped;
        _playback.BeforeApplyState -= OnBeforeApplyState;
        _playback.HandleReplayMessage -= OnHandleReplayMessage;
        _playback.ReplayCheckpointReset -= OnCheckpointReset;
        _playback.BeforeSetTick -= OnBeforeSetTick;
    }

    /// <summary>
    /// Before a state is applied: reads the replay's messages up to a bit after it, and gives the client the
    /// appearances that exist by then
    /// </summary>
    private void OnBeforeApplyState((Robust.Shared.GameStates.GameState Current, Robust.Shared.GameStates.GameState? Next) states) {
        CatchUp();
    }

    /// <summary>
    /// Reads the replay's messages up to a bit after the current state, and gives the client the appearances that
    /// exist by then
    /// </summary>
    private void CatchUp() {
        ReadAhead();

        if (!_appearancesSet) {
            _appearancesSet = true;
            _appearanceSystem.SetAllAppearances(_initialAppearances);
            _initialAppearances.Clear();
        }
    }

    /// <summary>
    /// Reads the replay's messages up to a bit after the current state
    /// </summary>
    private void ReadAhead() {
        if (_playback.Replay is not { } replay)
            return;

        if (!_readInitialMessages) {
            _readInitialMessages = true;
            if (replay.InitialMessages != null)
                ReadMessages(replay.InitialMessages.Messages, 0);
        }

        var readTo = Math.Min(replay.Count - 1, replay.CurrentIndex + ReadAheadStates);
        while (_readUpTo < readTo) {
            _readUpTo++;
            ReadMessages(replay.GetMessages(_readUpTo).Messages, _readUpTo);
        }
    }

    private void ReadMessages(List<object> messages, int index) {
        foreach (var message in messages) {
            switch (message) {
                case NewAppearancesEvent newAppearances:
                    if (_appearancesSet)
                        _appearanceSystem.AddReplayAppearances(newAppearances);
                    else
                        _initialAppearances.Add(newAppearances);
                    break;
                case ReplayWorldInfoMessage worldInfo:
                    _worldInfo = worldInfo;
                    break;
                case View3DRules view3DRules:
                    _view3DRules.Set(view3DRules);
                    break;
                case ReplayOutputMessage output:
                    _outputs.Add((index, output));
                    break;
                case ReplayClientEventMessage clientEvent:
                    AddPlayerEvent(clientEvent.User, index, clientEvent);
                    break;
                case ReplayClientInfoMessage clientInfo:
                    AddPlayerEvent(clientInfo.User, index, clientInfo);
                    break;
                case ReplayClientResetMessage clientReset:
                    AddPlayerEvent(clientReset.User, index, clientReset);
                    break;
            }
        }
    }

    private void AddPlayerEvent(NetUserId user, int index, object message) {
        if (!_playerEvents.TryGetValue(user, out var events)) {
            events = new();
            _playerEvents.Add(user, events);
        }

        events.Add((index, message));
    }

    private bool OnHandleReplayMessage(object message, bool skipEffects) {
        switch (message) {
            case NewAppearancesEvent: // Read ahead of time, see OnBeforeApplyState()
            case RemoveAppearancesEvent: // Seeking back may need them again, and their IDs are never reused
            case ReplayWorldInfoMessage:
            case View3DRules:
            case ReplayOutputMessage: // Shown by FrameUpdate(), for whoever is followed
            case ReplayClientEventMessage:
            case ReplayClientInfoMessage:
            case ReplayClientResetMessage:
                return true;
            case ReplaySoundMessage sound:
                if (!skipEffects && _followedPlayer is { } followed && sound.Recipients.Contains(followed))
                    PlaySound(sound);
                return true;
            default:
                return false;
        }
    }

    private void PlaySound(ReplaySoundMessage sound) {
        if (sound.ResourceId is not { } resourceId || sound.Format is not { } format) {
            _soundEngine.StopChannel(sound.Channel);
            return;
        }

        var data = new SoundData {
            Channel = sound.Channel,
            Volume = sound.Volume,
            Offset = sound.Offset,
            Length = sound.Length,
            Repeat = sound.Repeat,
            File = sound.File
        };

        _dreamResourceManager.LoadResourceAsync<ResourceSound>(resourceId,
            resource => _soundEngine.PlaySound(data, sound.Position?.ToSoundPosition(), (MsgSound.FormatType)format, resource));
    }

    private void OnBeforeSetTick() {
        _soundEngine.StopAllChannels();
    }

    private void OnCheckpointReset() {
        // Entities may have been made again with other EntityUids
        _perspectiveDirty = true;
    }

    private void OnPlaybackStarted(Robust.Shared.Serialization.Markdown.Mapping.MappingDataNode metadata, List<object> initialMessages) {
        ReadAhead();
        _freeView = new ViewRange(_worldInfo.ViewWidth, _worldInfo.ViewHeight);

        if (_resourceManager.TryContentFileRead(ReplayInterfaceFile, out var interfaceFile)) {
            using var reader = new StreamReader(interfaceFile);
            _interfaceManager.LoadInterfaceFromSource(reader.ReadToEnd());
        } else {
            _sawmill.Error($"There's no replay interface at {ReplayInterfaceFile}");
        }

        // The free camera starts where the first player is, or in the middle of the first z-level
        var firstMap = new MapId(1);
        var start = new MapCoordinates(TryGetGridBounds(firstMap, out var firstBounds) ? firstBounds.Center : Vector2.Zero, firstMap);
        foreach (var session in RecordedSessions()) {
            if (session.AttachedEntity is not { } eye || !Exists(eye))
                continue;

            var eyeCoords = _transform.GetMapCoordinates(eye);
            if (eyeCoords.MapId == MapId.Nullspace)
                continue;

            start = eyeCoords;
            break;
        }

        _camera = Spawn(null, start);
        EnsureComp<EyeComponent>(_camera.Value);
        EnsureComp<DreamMobSightComponent>(_camera.Value);
        _cameraMap = start.MapId;
        _playerManager.SetAttachedEntity(_playerManager.LocalSession, _camera);

        _panel = new ReplayPanel(this, _playback);
        _uiManager.StateRoot.AddChild(_panel);

        SetFreeCamera();

        // Icons size themselves for the entity lookup by the icon size, so it has to be given before any atom gets its
        // appearance. The engine applies the first state without raising BeforeApplyState, so its atoms are still
        // waiting for theirs.
        ApplyClientInfo(null);
        CatchUp();
    }

    private void OnPlaybackStopped() {
        _panel?.Orphan();
        _panel = null;
        _camera = null; // The engine deleted it along with every other entity
        _cameraMap = MapId.Nullspace;

        _readUpTo = -1;
        _readInitialMessages = false;
        _appearancesSet = false;
        _initialAppearances.Clear();
        _playerEvents.Clear();
        _outputs.Clear();
        _playerNames.Clear();
        _worldInfo = new() { IconSize = 32, ViewWidth = 15, ViewHeight = 15 };

        _followedPlayer = null;
        _followedEntity = null;
        _referencePlayer = null;
        _perspectiveDirty = true;
        _appliedIndex = -1;
        ResumingAfterSeek = false;
        _screen.Clear();
        _screenSystem.ScreenObjects.Clear();
        _imagesSystem.ClearClientImages();
        _clientColorSystem.Reset();
        _soundEngine.StopAllChannels();
        _timing.TimeScale = 1;

        _interfaceManager.ClearInterface();
    }

    public override void FrameUpdate(float frameTime) {
        if (_playback.Replay is not { } replay || _camera is not { } camera || !Exists(camera))
            return;

        foreach (var session in RecordedSessions())
            _playerNames[session.UserId] = session.Name;

        if (ResumingAfterSeek && _playback.ScrubbingTarget == null) {
            ResumingAfterSeek = false;
            _playback.Playing = true;
        }

        UpdateTimeline(replay.CurrentIndex);
        UpdateCamera(camera, frameTime);
        UpdateScreen();
        _panel?.Update(frameTime);
    }

    /// <summary>
    /// The players in the replay, without the local one watching it
    /// </summary>
    public IEnumerable<ICommonSession> RecordedSessions() {
        var local = _playerManager.LocalSession;

        return _playerManager.Sessions.Where(session => session != local);
    }

    public string PlayerName(NetUserId user) {
        if (_playerNames.TryGetValue(user, out var name))
            return name;

        return _playerManager.TryGetSessionById(user, out var session) ? session.Name : user.ToString();
    }

    public NetUserId? FollowedPlayer => _followedPlayer;

    /// <summary>
    /// Whether the followed player is in the round at this point of the replay
    /// </summary>
    public bool FollowedPlayerPresent { get; private set; }

    /// <summary>
    /// The name of what the free camera follows, or null if it moves freely
    /// </summary>
    public string? FollowedEntityName {
        get {
            if (_followedEntity is not { } entity)
                return null;

            var name = CompOrNull<DMISpriteComponent>(entity)?.Icon.Appearance?.Name;
            return string.IsNullOrWhiteSpace(name) ? "Following" : name;
        }
    }

    /// <summary>
    /// Shows what a player saw and heard
    /// </summary>
    public void FollowPlayer(NetUserId user) {
        _followedPlayer = user;
        _followedEntity = null;
        _perspectiveDirty = true;
        _soundEngine.StopAllChannels();
    }

    /// <summary>
    /// Moves freely, seeing everything
    /// </summary>
    public void SetFreeCamera() {
        _followedPlayer = null;
        _followedEntity = null;
        _perspectiveDirty = true;
        _soundEngine.StopAllChannels();
    }

    /// <summary>
    /// The free camera follows an entity that isn't a player's eye
    /// </summary>
    public void FollowEntity(EntityUid entity) {
        if (_followedPlayer != null)
            SetFreeCamera();

        _followedEntity = entity;
    }

    /// <summary>
    /// Something on the map was clicked: follow it, or stop following if it was a turf
    /// </summary>
    public void AtomClicked(ClientObjectReference atom) {
        if (atom.Type == ClientObjectReference.RefType.Turf) {
            if (_followedPlayer != null || _followedEntity != null)
                SetFreeCamera();
            return;
        }

        if (atom.Type != ClientObjectReference.RefType.Entity)
            return;

        var entity = GetEntity(atom.Entity);
        if (!Exists(entity) || _screenSystem.ScreenObjects.Contains(entity))
            return;

        foreach (var session in RecordedSessions()) {
            if (_clientMobSystem.GetEye(session.AttachedEntity) == entity) {
                FollowPlayer(session.UserId);
                return;
            }
        }

        FollowEntity(entity);
    }

    /// <summary>
    /// Whether the replay will carry on playing once the seek in progress is done
    /// </summary>
    public bool ResumingAfterSeek { get; private set; }

    /// <summary>
    /// Goes to a time in the replay, playing on from there if it was playing
    /// </summary>
    public void Seek(TimeSpan time) {
        // The engine stops playing when a seek takes more than a frame, so it's started again once the seek is done
        ResumingAfterSeek |= _playback.Playing;
        _playback.ScrubbingTarget = null;
        _playback.SetIndex(_playback.GetIndex(time), false);
    }

    public void TogglePlaying() {
        if (ResumingAfterSeek) {
            ResumingAfterSeek = false;
            return;
        }

        _playback.Playing = !_playback.Playing;
    }

    /// <summary>
    /// Plays the replay this many times as fast
    /// </summary>
    public void SetSpeed(float speed) {
        _timing.TimeScale = 1 / speed; // RobustToolbox's is how many times as slow
    }

    public static IReadOnlyList<float> SpeedOptions => Speeds;

    #region Timeline

    private void UpdateTimeline(int index) {
        if (_perspectiveDirty || index < _appliedIndex) {
            Rebuild(index);
            RebuildChat(index);
        } else if (index > _appliedIndex) {
            ApplyEvents(index);
            ShowOutputs(index);
        }

        if (UpdateReferencePlayer(index))
            Rebuild(index); // Not the chat, which is the same whoever the free camera's plane masters are from

        _appliedIndex = index;
        _perspectiveDirty = false;
    }

    /// <summary>
    /// The player whose screen, images and client info are used: the followed one, or the free camera's reference
    /// </summary>
    private NetUserId? ShownPlayer() {
        if (_followedPlayer != null)
            return _followedPlayer;

        return _referencePlayer;
    }

    /// <summary>
    /// Finds another player for the free camera to take its plane masters from if the current one has none, as before
    /// they join the round or once the game has deleted them. Without any, only the lighting may be seen.
    /// </summary>
    /// <returns>Whether there's another player</returns>
    private bool UpdateReferencePlayer(int index) {
        if (_followedPlayer != null || _screen.Any(IsPlaneMaster))
            return false;

        // This goes through all that was on anyone's screen, so not every frame
        if (!_perspectiveDirty && Math.Abs(index - _referenceSearchIndex) < ReferenceSearchInterval)
            return false;

        _referenceSearchIndex = index;
        foreach (var (user, events) in _playerEvents) {
            if (user == _referencePlayer || !ScreenAt(events, index).Any(IsPlaneMaster))
                continue;

            _referencePlayer = user;
            return true;
        }

        return false;
    }

    /// <summary>
    /// What was on a player's screen at this index
    /// </summary>
    private static HashSet<NetEntity> ScreenAt(List<(int Index, object Message)> events, int index) {
        var screen = new HashSet<NetEntity>();
        foreach (var (eventIndex, message) in events) {
            if (eventIndex > index)
                break;

            switch (message) {
                case ReplayClientResetMessage:
                    screen.Clear();
                    break;
                case ReplayClientEventMessage { Event: AddScreenObjectEvent add }:
                    screen.Add(add.ScreenObject);
                    break;
                case ReplayClientEventMessage { Event: RemoveScreenObjectEvent remove }:
                    screen.Remove(remove.ScreenObject);
                    break;
            }
        }

        return screen;
    }

    private bool IsPlaneMaster(NetEntity netEntity) {
        return TryGetEntity(netEntity, out var entity) &&
               TryComp<DMISpriteComponent>(entity, out var sprite) &&
               sprite.Icon.Appearance is { } appearance &&
               (appearance.AppearanceFlags & AppearanceFlags.PlaneMaster) != 0;
    }

    /// <summary>
    /// Works out the shown player's screen, images and client info at this index from the timelines
    /// </summary>
    private void Rebuild(int index) {
        _screen.Clear();
        _imagesSystem.ClearClientImages();
        _followedMob = NetEntity.Invalid;
        _eventCursor = 0;

        var images = new List<AddClientImageEvent>();
        ReplayClientInfoMessage? clientInfo = null;
        ClientColorEvent? clientColor = null;
        if (ShownPlayer() is { } user && _playerEvents.TryGetValue(user, out var events)) {
            for (; _eventCursor < events.Count && events[_eventCursor].Index <= index; _eventCursor++) {
                switch (events[_eventCursor].Message) {
                    case ReplayClientResetMessage:
                        _screen.Clear();
                        images.Clear();
                        clientColor = null;
                        break;
                    case ReplayClientInfoMessage info:
                        clientInfo = info;
                        break;
                    case ReplayClientEventMessage { Event: ClientMobEvent mob }:
                        _followedMob = mob.Mob;
                        break;
                    case ReplayClientEventMessage { Event: ClientColorEvent color }:
                        clientColor = color;
                        break;
                    case ReplayClientEventMessage { Event: AddScreenObjectEvent add }:
                        _screen.Add(add.ScreenObject);
                        break;
                    case ReplayClientEventMessage { Event: RemoveScreenObjectEvent remove }:
                        _screen.Remove(remove.ScreenObject);
                        break;
                    case ReplayClientEventMessage { Event: AddClientImageEvent add }:
                        images.Add(add);
                        break;
                    case ReplayClientEventMessage { Event: RemoveClientImageEvent remove }:
                        var i = images.FindIndex(image => image.ImageEntity == remove.ImageEntity &&
                                                          image.AttachedEntity == remove.AttachedEntity &&
                                                          image.TurfCoords == remove.TurfCoords);
                        if (i != -1)
                            images.RemoveAt(i);
                        break;
                }
            }
        }

        // The free camera sees no one's images or client.color
        _clientColorSystem.Reset();
        if (_followedPlayer != null) {
            foreach (var image in images)
                _imagesSystem.AddClientImage(image);
            if (clientColor != null)
                _clientColorSystem.SetColor(clientColor);
        }

        ApplyClientInfo(_followedPlayer != null ? clientInfo : null);
        _dirtyTileVisibility = true;
    }

    /// <summary>
    /// Applies the shown player's events from after the last index applied, up to this one
    /// </summary>
    private void ApplyEvents(int index) {
        if (ShownPlayer() is not { } user || !_playerEvents.TryGetValue(user, out var events))
            return;

        for (; _eventCursor < events.Count && events[_eventCursor].Index <= index; _eventCursor++) {
            switch (events[_eventCursor].Message) {
                case ReplayClientResetMessage:
                    _screen.Clear();
                    _imagesSystem.ClearClientImages();
                    _clientColorSystem.Reset();
                    break;
                case ReplayClientInfoMessage info:
                    if (_followedPlayer != null)
                        ApplyClientInfo(info);
                    break;
                case ReplayClientEventMessage { Event: ClientMobEvent mob }:
                    _followedMob = mob.Mob;
                    break;
                case ReplayClientEventMessage { Event: ClientColorEvent color }:
                    if (_followedPlayer != null)
                        _clientColorSystem.SetColor(color);
                    break;
                case ReplayClientEventMessage { Event: AddScreenObjectEvent add }:
                    _screen.Add(add.ScreenObject);
                    break;
                case ReplayClientEventMessage { Event: RemoveScreenObjectEvent remove }:
                    _screen.Remove(remove.ScreenObject);
                    break;
                case ReplayClientEventMessage { Event: AddClientImageEvent add }:
                    if (_followedPlayer != null)
                        _imagesSystem.AddClientImage(add);
                    break;
                case ReplayClientEventMessage { Event: RemoveClientImageEvent remove }:
                    if (_followedPlayer != null)
                        _imagesSystem.RemoveClientImage(remove);
                    break;
            }
        }
    }

    /// <summary>
    /// Sets the view and icon size to a player's, or to the free camera's if null
    /// </summary>
    private void ApplyClientInfo(ReplayClientInfoMessage? info) {
        if (info == null) {
            _interfaceManager.SetClientInfo(_worldInfo.IconSize, _freeView, false, 0, _worldInfo.WorldName);
            return;
        }

        _interfaceManager.SetClientInfo(info.IconSize, new ViewRange(info.ViewWidth, info.ViewHeight), false,
            info.CursorResource, _worldInfo.WorldName);
    }

    /// <summary>
    /// Fills the screen objects the overlay draws: the shown player's, or only their plane masters for the free camera
    /// </summary>
    private void UpdateScreen() {
        var screenObjects = _screenSystem.ScreenObjects;
        screenObjects.Clear();

        foreach (var netEntity in _screen) {
            if (!TryGetEntity(netEntity, out var entity))
                continue;

            if (_followedPlayer == null && !IsPlaneMaster(netEntity))
                continue;

            screenObjects.Add(entity.Value);
        }
    }

    #endregion

    #region Chat

    private void RebuildChat(int index) {
        if (_interfaceManager.DefaultOutput is not { } output)
            return;

        output.Clear();

        // The outputs up to this index, of which the last ones the perspective saw are shown again
        _outputCursor = UpperBound(index);
        var shown = new List<string>();
        for (int i = _outputCursor - 1; i >= 0 && shown.Count < ChatLinesShown; i--) {
            var text = ChatText(_outputs[i].Message);
            if (text != null)
                shown.Add(text);
        }

        for (int i = shown.Count - 1; i >= 0; i--)
            output.Output(shown[i], null);

        output.ScrollToEnd();
    }

    private void ShowOutputs(int index) {
        var output = _interfaceManager.DefaultOutput;
        var followNewLines = output?.IsScrolledToEnd ?? false; // Unless the chat was scrolled up to read something

        var shownAny = false;
        for (; _outputCursor < _outputs.Count && _outputs[_outputCursor].Index <= index; _outputCursor++) {
            var text = ChatText(_outputs[_outputCursor].Message);
            if (text == null)
                continue;

            output?.Output(text, null);
            shownAny = true;
        }

        if (shownAny && followNewLines)
            output?.ScrollToEnd();
    }

    /// <summary>
    /// How many outputs there are at or before this index
    /// </summary>
    private int UpperBound(int index) {
        int low = 0, high = _outputs.Count;
        while (low < high) {
            var mid = (low + high) / 2;
            if (_outputs[mid].Index <= index)
                low = mid + 1;
            else
                high = mid;
        }

        return low;
    }

    /// <summary>
    /// What an output shows in the replay's chat, or null if the perspective didn't see it or it isn't chat
    /// </summary>
    private string? ChatText(ReplayOutputMessage output) {
        if (_followedPlayer is { } followed && !output.Recipients.Contains(followed))
            return null;

        var text = ChatValue(output);
        if (text == null)
            return null;

        if (_followedPlayer != null)
            return text;

        // The free camera hears everything, so says who it went to
        var names = new StringBuilder("<b>[");
        for (int i = 0; i < output.Recipients.Length && i < 3; i++) {
            if (i > 0)
                names.Append(", ");
            names.Append(EscapeHtml(PlayerName(output.Recipients[i])));
        }

        if (output.Recipients.Length > 3)
            names.Append($" +{output.Recipients.Length - 3}");
        names.Append("]</b> ");

        return names + text;
    }

    /// <summary>
    /// The text of an output that's chat: one to the default output, or one a browser's output() function was given,
    /// as goonchat (vgstation13's chat) is sent. Other controls and browser functions aren't chat.
    /// </summary>
    private static string? ChatValue(ReplayOutputMessage output) {
        if (output.Control == null)
            return output.Value;

        var colon = output.Control.IndexOf(':');
        if (colon == -1 || output.Control[(colon + 1)..] != "output")
            return null;

        // Browser arguments are url-encoded and split by &, see ControlBrowser.Output()
        var argument = output.Value.Split('&')[0];
        return HttpUtility.UrlDecode(argument);
    }

    private static string EscapeHtml(string text) {
        return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    }

    #endregion

    #region Camera

    private bool _dirtyTileVisibility;
    private DreamViewOverlay? _overlay;

    private void UpdateCamera(EntityUid camera, float frameTime) {
        var sight = EnsureComp<DreamMobSightComponent>(camera);
        var oldSeeInvisible = sight.SeeInvisibility;
        MapCoordinates? target = null;

        if (_followedPlayer is { } followed) {
            var eye = _clientMobSystem.GetEye(RecordedSessions().FirstOrDefault(session => session.UserId == followed)?.AttachedEntity);

            FollowedPlayerPresent = false;
            if (eye is { } eyeUid && Exists(eyeUid)) {
                FollowedPlayerPresent = true;
                target = _transform.GetMapCoordinates(eyeUid);

                // See what they saw, which is up to their mob. Replays from before that was recorded only have the eye.
                if (TryComp<DreamMobSightComponent>(TryGetEntity(_followedMob, out var mob) ? mob : eyeUid, out var eyeSight)) {
                    sight.SeeInvisibility = eyeSight.SeeInvisibility;
                    sight.Sight = eyeSight.Sight;
                    sight.SeeInDark = eyeSight.SeeInDark;
                } else {
                    sight.SeeInvisibility = 127;
                    sight.Sight = 0;
                    sight.SeeInDark = FreeCameraSeeInDark;
                }
            }
        } else {
            SetFreeSight(sight);

            if (_followedEntity is { } entity) {
                if (Exists(entity))
                    target = _transform.GetMapCoordinates(entity);
                else
                    _followedEntity = null;
            }

            if (_followedEntity == null)
                target = MoveFreeCamera(camera, frameTime);

            ZoomFreeCamera();
        }

        if (target is { } coords && coords.MapId != MapId.Nullspace) {
            if (coords.MapId != _cameraMap) {
                _transform.SetMapCoordinates(camera, coords);
                _cameraMap = coords.MapId;
                _dirtyTileVisibility = true;
            } else {
                _transform.SetWorldPosition(camera, coords.Position);
            }

            var tile = coords.Position.Floored();
            if (tile != _cameraTile) {
                _cameraTile = tile;
                _dirtyTileVisibility = true;
            }
        }

        if (sight.SeeInvisibility != oldSeeInvisible)
            _dirtyTileVisibility = true;

        if (_dirtyTileVisibility) {
            _dirtyTileVisibility = false;

            if (_overlay == null)
                _overlayManager.TryGetOverlay(out _overlay);
            _overlay?.DirtyTileVisibility();
        }
    }

    private void SetFreeSight(DreamMobSightComponent sight) {
        sight.SeeInvisibility = (sbyte)Math.Clamp(_cfg.GetCVar(OpenDreamCVars.ReplaySeeInvisible), sbyte.MinValue, sbyte.MaxValue);
        sight.Sight = _cfg.GetCVar(OpenDreamCVars.ReplayXRay)
            ? SightFlags.SeeTurfs | SightFlags.SeeMobs | SightFlags.SeeObjs
            : 0;
        sight.SeeInDark = FreeCameraSeeInDark;
    }

    /// <summary>
    /// Moves the free camera with WASD or the arrow keys, and between z-levels with page up and page down
    /// </summary>
    /// <returns>Where the camera is to be</returns>
    private MapCoordinates? MoveFreeCamera(EntityUid camera, float frameTime) {
        var coords = _transform.GetMapCoordinates(camera);
        var typing = _uiManager.KeyboardFocused is LineEdit or TextEdit;

        var pageUp = !typing && _inputManager.IsKeyDown(Keyboard.Key.PageUp);
        var pageDown = !typing && _inputManager.IsKeyDown(Keyboard.Key.PageDown);
        var mapId = coords.MapId;
        if (pageUp && !_pageUpWasDown && TryGetGridBounds(new MapId((int)mapId + 1), out _))
            mapId = new MapId((int)mapId + 1);
        else if (pageDown && !_pageDownWasDown && (int)mapId > 1 && TryGetGridBounds(new MapId((int)mapId - 1), out _))
            mapId = new MapId((int)mapId - 1);
        _pageUpWasDown = pageUp;
        _pageDownWasDown = pageDown;

        var move = Vector2.Zero;
        if (!typing) {
            if (_inputManager.IsKeyDown(Keyboard.Key.W) || _inputManager.IsKeyDown(Keyboard.Key.Up))
                move.Y += 1;
            if (_inputManager.IsKeyDown(Keyboard.Key.S) || _inputManager.IsKeyDown(Keyboard.Key.Down))
                move.Y -= 1;
            if (_inputManager.IsKeyDown(Keyboard.Key.D) || _inputManager.IsKeyDown(Keyboard.Key.Right))
                move.X += 1;
            if (_inputManager.IsKeyDown(Keyboard.Key.A) || _inputManager.IsKeyDown(Keyboard.Key.Left))
                move.X -= 1;
        }

        var position = coords.Position;
        if (move != Vector2.Zero) {
            var speed = CameraSpeed * (_inputManager.IsKeyDown(Keyboard.Key.Shift) ? CameraFastMultiplier : 1f);

            // Frames are in real time, so the camera's speed doesn't change with the replay's
            position += move.Normalized() * speed * frameTime;
        }

        // Stay over the map, or the overlay has no grid to draw
        if (TryGetGridBounds(mapId, out var bounds))
            position = Vector2.Clamp(position, bounds.BottomLeft, bounds.TopRight);

        return new MapCoordinates(position, mapId);
    }

    /// <summary>
    /// Changes how much the free camera sees with + and -
    /// </summary>
    private void ZoomFreeCamera() {
        var typing = _uiManager.KeyboardFocused is LineEdit or TextEdit;
        var zoomIn = !typing && (_inputManager.IsKeyDown(Keyboard.Key.Equal) || _inputManager.IsKeyDown(Keyboard.Key.NumpadAdd));
        var zoomOut = !typing && (_inputManager.IsKeyDown(Keyboard.Key.Minus) || _inputManager.IsKeyDown(Keyboard.Key.NumpadSubtract));
        var change = 0;
        if (zoomIn && !_zoomInWasDown)
            change = -2;
        else if (zoomOut && !_zoomOutWasDown)
            change = 2;
        _zoomInWasDown = zoomIn;
        _zoomOutWasDown = zoomOut;

        if (change == 0)
            return;

        // The interface manager caps the view at 45x45
        var width = Math.Clamp(_freeView.Width + change, 5, 45);
        var height = Math.Clamp(_freeView.Height + change, 5, 45);
        _freeView = new ViewRange(width, height);
        ApplyClientInfo(null);
        _dirtyTileVisibility = true;
    }

    private bool TryGetGridBounds(MapId mapId, out Box2 bounds) {
        var query = EntityQueryEnumerator<MapGridComponent, TransformComponent>();
        while (query.MoveNext(out _, out var grid, out var xform)) {
            if (xform.MapID != mapId)
                continue;

            bounds = grid.LocalAABB;
            return true;
        }

        bounds = default;
        return false;
    }

    #endregion
}
