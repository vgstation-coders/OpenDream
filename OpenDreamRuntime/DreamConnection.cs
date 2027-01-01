using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using DMCompiler.Bytecode;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using OpenDreamRuntime.Procs.Native;
using OpenDreamRuntime.Rendering;
using OpenDreamRuntime.Replays;
using OpenDreamRuntime.Resources;
using OpenDreamShared.Dream;
using OpenDreamShared.Network.Messages;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;
using SpaceWizards.Sodium;

namespace OpenDreamRuntime;

public sealed partial class DreamConnection {
    [Dependency] private DreamManager _dreamManager = default!;
    [Dependency] private DreamRefManager _refManager = default!;
    [Dependency] private DreamObjectTree _objectTree = default!;
    [Dependency] private DreamResourceManager _resourceManager = default!;
    [Dependency] private IEntitySystemManager _entitySystemManager = default!;
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private DreamReplayRecorder _replayRecorder = default!;

    private readonly ServerScreenOverlaySystem? _screenOverlaySystem;
    private readonly ServerClientImagesSystem? _clientImagesSystem;
    private readonly ServerVerbSystem? _verbSystem;
    private readonly ServerClientMobSystem? _clientMobSystem;
    private readonly ServerClientEyeSystem? _clientEyeSystem;

    [ViewVariables] private readonly Dictionary<string, List<(string, string, string?, uint)>> _statPanels = new();
    [ViewVariables] private bool _currentlyUpdatingStat;
    [ViewVariables] public TimeSpan? LastClickTime { get; set; }

    /// <summary>client.connection, which is also the type that world.IsBanned() gets</summary>
    public const string ConnectionType = "seeker";

    [ViewVariables] public ICommonSession? Session { get; private set; }
    [ViewVariables] public DreamObjectClient? Client { get; private set; }
    [ViewVariables] public string Key { get; }

    /// <summary>The ID of the player's account, for client.opendream_user_id</summary>
    [ViewVariables] public NetUserId UserId { get; }

    /// <summary>When the player's account was made, if the auth server said, for client.opendream_account_created</summary>
    [ViewVariables] public DateTime? AccountCreated { get; private set; }

    [ViewVariables] public DreamObjectMob? Mob {
        get => _mob;
        set {
            if (_mob == value || value is { ReleasedPlayer: true })
                return;

            var oldMob = _mob;
            var oldConnection = value?.Connection;

            // The client's mob, eye and statobj may hold the old mob's last references,
            // so keep it alive until its Logout() has it
            oldMob?.IncRef();
            SetClientMob(value);

            if(oldConnection is not null) {
                oldConnection.Client?.Delete(); // TODO: This should tell you why you disconnected
                _mob!.SpawnProc("Logout").Dispose();
            }

            if (oldMob is { Deleted: false }) // It can have been deleted with the player in it
                oldMob.SpawnProc("Logout").Dispose();

            oldMob?.DecRef();
            _mob?.SpawnProc("Login", usr: _mob).Dispose();
        }
    }

    /// <summary>
    /// client.eye, a movable or a turf. This holds the eye's one reference, whether DM code or a change of mob sets it.
    /// </summary>
    [ViewVariables] public DreamObjectAtom? Eye {
        get;
        set {
            var oldEye = field;
            value?.IncRef();
            field = value;
            if (Session != null)
                _clientEyeSystem?.SetEye(Session, field);

            // Release the old eye last: that can delete it, and its Del() may set the eye again
            oldEye?.DecRef();
        }
    }

    /// <summary>
    /// client.statobj. This can be just any DreamValue. Only atoms will function though.
    /// This holds the value's one reference, whether DM code or a change of mob sets it.
    /// </summary>
    [ViewVariables]
    public DreamValue StatObj {
        get;
        set {
            var oldStatObj = field;
            value.IncRef();
            field = value;
            oldStatObj.DecRef(); // Once the new one is stored, as with any var
        }
    }

    [ViewVariables] private string? _outputStatPanel;
    [ViewVariables] private string? _selectedStatPanel;
    [ViewVariables] private readonly Dictionary<int, Action<DreamValue>> _promptEvents = new();

    /// <summary>The lists that the player last picked a verb's argument from, see <see cref="OfferedChoices"/></summary>
    public readonly OfferedChoices OfferedChoices = new();
    [ViewVariables] private int _nextPromptEvent = 1;
    private readonly Dictionary<string, DreamResource> _permittedBrowseRscFiles = new();
    private DreamObjectMob? _mob;

    private readonly ISawmill _sawmill = Logger.GetSawmill("opendream.connection");
    private readonly HashSet<int> _unplayableSounds = new(); // Those already warned about, by resource ID

    public string? SelectedStatPanel {
        get => _selectedStatPanel;
        set {
            _selectedStatPanel = value;

            var msg = new MsgSelectStatPanel() { StatPanel = value };
            Session?.Channel.SendMessage(msg);
        }
    }

    public DreamConnection(string key, NetUserId userId = default) {
        IoCManager.InjectDependencies(this);
        Key = key;
        UserId = userId;

        _entitySystemManager.TryGetEntitySystem(out _screenOverlaySystem);
        _entitySystemManager.TryGetEntitySystem(out _clientImagesSystem);
        _entitySystemManager.TryGetEntitySystem(out _verbSystem);
        _entitySystemManager.TryGetEntitySystem(out _clientMobSystem);
        _entitySystemManager.TryGetEntitySystem(out _clientEyeSystem);
    }

    /// <summary>
    /// The computer_id of the player with this key, for their client and for world.IsBanned()
    /// </summary>
    // FIXME: This is not secure! Whenever RT implements a more robust (heh) method of uniquely identifying computers, replace this impl with that.
    public static string GetComputerId(string key) {
        // Check on Robust.Shared.Network.NetUserData.HWId" if you want to seed from how RT does user identification.
        // We don't use it here because it is probably not enough to ensure security, and (as of time of writing) only works on Windows machines.
        byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes(key));
        string hashStr = Convert.ToHexString(hash).Substring(0, 15); // Extracting the first 15 digits to ensure it'll fit in a 64-bit number

        return long.Parse(hashStr, System.Globalization.NumberStyles.HexNumber).ToString(); // Converts from hex to decimal. Output is in analogous format to BYOND's.
    }

    /// <summary>
    /// The address of a player, for client.address and for world.IsBanned()
    /// </summary>
    public static string GetAddressText(IPAddress address) {
        // An IPv4 player is ::ffff:1.2.3.4 to a server with net.dualstack on, which a ban on 1.2.3.4 wouldn't catch
        return (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();
    }

    public void HandleConnection(ICommonSession session) {
        Session = session;
        AccountCreated = session.Channel.UserData.CreatedTime;

        // A replay viewer following this player starts their screen and images over
        _replayRecorder.RecordClientReset(session);

        // Before New() and Login(), which can show a page that uses them
        foreach (var (filename, font) in _resourceManager.Fonts)
            BrowseResource(font, filename);

        Client = new DreamObjectClient(_objectTree.Client.ObjectDefinition, this, _screenOverlaySystem, _clientImagesSystem);
        Client.InitSpawn(new());
        if (Client == null) // It was deleted in New() or Login()
            return;

        _verbSystem?.UpdateClientVerbs(Client);
        SendClientInfoUpdate();
    }

    public void HandleDisconnection() {
        if (Session == null || Client == null) // Already disconnected?
            return;

        _verbSystem?.RemoveConnectionFromRepeatingVerbs(this);
        Session = null;
        CancelUploads();
        OfferedChoices.Clear();

        // The client still has a reference to the mob when deleted, so we do this first
        Client.DecRef();
        Client.Delete();
        Client = null;

        if(Mob is not null) {
            var oldMob = Mob;
            SetClientMob(null, true);
            if (!oldMob.Deleted)
                oldMob.SpawnProc("Logout").Dispose();
        }

        Eye = null; // Wherever else the player was looking, they come back to their mob
    }

    /// <summary>
    /// BYOND disconnects a player whose mob is deleted, unless its Del() gives them another one. The client's Del() sees no
    /// mob then, and the mob gets no Logout().
    /// </summary>
    public void HandleMobDeletion() {
        SetClientMob(null);
        Client?.Delete();
    }

    /// <summary>
    /// BYOND disconnects a player whose mob is given another key, or none. The client's Del() sees no mob then either.
    /// </summary>
    public void HandleMobKeyChange() {
        if (_mob is not { } mob)
            return;

        mob.IncRef();
        SetClientMob(null, true);
        Client?.Delete();
        if (!mob.Deleted)
            mob.SpawnProc("Logout").Dispose();

        mob.DecRef();
    }

    /// <summary>
    /// Sets the <see cref="Mob">connection's mob</see> without any side effects.
    /// </summary>
    private void SetClientMob(DreamObjectMob? newMob, bool preserveKey = false) {
        if(newMob == _mob)
            return;

        var oldMob = _mob;
        _mob = newMob;
        _clientMobSystem?.SetMob(this, oldMob, newMob);
        newMob?.IncRef();
        oldMob?.DecRef();

        if (oldMob is not null) {
            if(!preserveKey)
                oldMob.Key = null;
            oldMob.Connection = null;
        }

        StatObj = new(newMob);
        if (Eye == oldMob) { // Both are null when the player joins: the eye starts out as their mob
            Eye = newMob;
        }

        if (newMob is not null) {
            // If the mob is already owned by another player, kick them out
            newMob.Connection?.SetClientMob(null);

            newMob.Connection = this;
            if(!preserveKey)
                newMob.Key = Key;
        }
    }

    public void UpdateStat() {
        if (Session == null || Client == null || _currentlyUpdatingStat)
            return;

        _currentlyUpdatingStat = true;
        _statPanels.Clear();

        DreamThread.Run("Stat", async state => {
            try {
                var statProc = Client.GetProc("Stat");

                await state.Call(statProc, Client, Mob);
                if (Session?.Status == SessionStatus.InGame) { // Stat() can delete the client
                    var msg = new MsgUpdateStatPanels(_statPanels);
                    Session?.Channel.SendMessage(msg);
                }

                return DreamValue.Null;
            } finally {
                _currentlyUpdatingStat = false;
            }
        }).Dispose();
    }

    public void SendClientInfoUpdate() {
        var msg = MakeClientInfo();

        _replayRecorder.RecordClientInfo(Session, msg);
        Session?.Channel.SendMessage(msg);
    }

    /// <summary>
    /// The client info that <see cref="SendClientInfoUpdate"/> sends
    /// </summary>
    public MsgUpdateClientInfo MakeClientInfo() {
        using var hubValue = _dreamManager.WorldInstance.GetVariable("hub");

        return new() {
            IconSize = _dreamManager.WorldInstance.IconSize,
            View = Client!.View,
            ShowPopupMenus = Client!.ShowPopupMenus,
            CursorResource = Client!.CursorIcon?.Id ?? 0,
            WorldName = _dreamManager.WorldInstance.Name,
            Hub = hubValue.TryGetValueAsString(out var hub) ? hub : string.Empty,
            AllowsPlayerMacros = Client!.AllowsPlayerMacros
        };
    }

    public void SetOutputStatPanel(string name) {
        if (!_statPanels.ContainsKey(name))
            _statPanels.Add(name, new());

        _outputStatPanel = name;
    }

    public void AddStatPanelLine(string name, string value, string? atomRef, uint appearanceId) {
        if (_outputStatPanel == null || !_statPanels.ContainsKey(_outputStatPanel))
            SetOutputStatPanel("Stats");

        _statPanels[_outputStatPanel].Add((name, value, atomRef, appearanceId));
    }

    public void HandleMsgSelectStatPanel(MsgSelectStatPanel message) {
        _selectedStatPanel = message.StatPanel;
    }

    public void HandleMsgPromptResponse(MsgPromptResponse message) {
        if (!_promptEvents.TryGetValue(message.PromptId, out var promptEvent)) {
            _sawmill.Warning($"{message.MsgChannel}: Received MsgPromptResponse for prompt {message.PromptId} which does not exist.");
            return;
        }

        if (_filePrompts.Remove(message.PromptId, out var fileTypes)) {
            _promptEvents.Remove(message.PromptId);
            HandleFilePromptResponse(fileTypes, message.Value, promptEvent);
            return;
        }

        if (!TryConvertPromptResponse(message.Type, message.Value, out var value))
            throw new Exception($"Invalid prompt response '{value}'");

        promptEvent.Invoke(value);
        _promptEvents.Remove(message.PromptId);
    }

    public void HandleMsgSoundQueryResponse(MsgSoundQueryResponse message) {
        // PARITY NOTE: BYOND excludes certain sound datum vars like "volume" for no better reason than "it isn't tracked"
        // Well we track it so we send those vars too under the assumption that more info won't break anything

        if (!_promptEvents.TryGetValue(message.PromptId, out var promptEvent) || _filePrompts.ContainsKey(message.PromptId)) {
            _sawmill.Warning($"{message.MsgChannel}: Received MsgSoundQueryResponse for prompt {message.PromptId} which does not exist.");
            return;
        }

        DantomList allSounds = _objectTree.CreateList(message.Sounds.Count);
        foreach (var soundData in message.Sounds) {
            var sound = _objectTree.CreateObject(_objectTree.Sound);
            sound.SetVariableValue("channel", new DreamValue(soundData.Channel));
            sound.SetVariableValue("offset", new DreamValue(soundData.Offset));
            sound.SetVariableValue("volume", new DreamValue(soundData.Volume));
            sound.SetVariableValue("len", new DreamValue(soundData.Length));
            sound.SetVariableValue("repeat", new DreamValue(soundData.Repeat));
            sound.SetVariableValue("file", string.IsNullOrEmpty(soundData.File) ? DreamValue.Null : new DreamValue(soundData.File));

            allSounds.Add(new DreamValue(sound));
            sound.DecRef();
        }

        promptEvent.Invoke(new DreamValue(allSounds));
        _promptEvents.Remove(message.PromptId);
    }

    public void HandleMsgTopic(MsgTopic pTopic) {
        // href_list is params2list(href), which does the decoding. Decoded before that, a value with an encoded ';' or '&' was cut there.
        var hrefList = DreamProcNativeRoot.Params2List(_objectTree, pTopic.Query);
        using var srcRefValue = hrefList.GetElement(new DreamValue("src"));
        var src = DreamValue.Null;

        if (srcRefValue.TryGetValueAsString(out var srcRef)) {
            src = _refManager.LocateRef(srcRef);
        }

        Client?.SpawnProc("Topic", usr: Mob, new(pTopic.Query), new(hrefList), src).Dispose();
        src.Dispose();
        hrefList.DecRef();
    }

    public void OutputDreamValue(DreamValue value) {
        if (value.TryGetValueAsDreamObject<DreamObjectSound>(out var sound)) {
            var msg = new MsgSound {
                SoundData = new SoundData {
                    Channel = sound.Channel,
                    Volume = sound.Volume,
                    Offset = sound.Offset,
                    Repeat = sound.Repeat
                },
                Position = GetSoundPosition(sound)
            };

            // In BYOND, the file of a sound() given anything but an existing file is null
            var file = sound.File;
            if (!file.TryGetValueAsDreamResource(out var soundResource) &&
                file.TryGetValueAsString(out var soundPath) && _resourceManager.DoesFileExist(soundPath))
                soundResource = _resourceManager.LoadResource(soundPath);

            SendSound(msg, soundResource);
            return;
        }

        // client << image shows the image by adding it to client.images
        if (value.TryGetValueAsDreamObject<DreamObjectImage>(out _)) {
            if (Client is { Deleted: false }) // After del(client), it's still here until the player has disconnected
                Client.Images.Add(value);
            return;
        }

        // client << 'sound.ogg' plays it as client << sound('sound.ogg') does
        if (value.TryGetValueAsDreamResource(out var resource) && resource.IsSound) {
            SendSound(new MsgSound { SoundData = new SoundData { Volume = 100 } }, resource);
            return;
        }

        // Prune any remaining formatting
        var message = value.StringifyWithoutArticle();
        message = StringFormatDecoder.RemoveFormatting(message);

        OutputControl(message, null);
    }

    /// <param name="msg">The message, with everything but its file</param>
    /// <param name="resource">The sound's file. Without one that can be played, it stops the sound on its channel.</param>
    private void SendSound(MsgSound msg, DreamResource? resource) {
        if (resource != null) {
            msg.Format = Path.GetExtension(resource.ResourcePath)?.ToLowerInvariant() switch {
                ".ogg" => MsgSound.FormatType.Ogg,
                ".wav" => MsgSound.FormatType.Wav,
                _ => null // TODO: BYOND also plays .mid, .mod, .it, .s3m, .xm, .oxm, .mp3, .raw, .wma and .aiff files
            };

            if (msg.Format == null) {
                if (_unplayableSounds.Add(resource.Id))
                    _sawmill.Warning($"{resource} isn't played: it's not an .ogg or .wav file");

                resource = null; // It would have replaced the sound on its channel, so stop that one
            }
        }

        if (resource == null && msg.SoundData.Channel == 0)
            return; // Nothing to play, and no channel to stop. TODO: BYOND may stop every channel

        msg.ResourceId = resource?.Id;
        msg.SoundData.File = resource?.ResourcePath ?? string.Empty;

        _replayRecorder.RecordSound(Session, msg);
        Session?.Channel.SendMessage(msg);
    }

    /// <summary>
    /// Where a sound comes from, if its x, y, z or atom vars make it a 3D sound
    /// </summary>
    private SoundPosition? GetSoundPosition(DreamObjectSound sound) {
        using var x = sound.GetVariable("x");
        using var y = sound.GetVariable("y");
        using var z = sound.GetVariable("z");
        using var atomValue = sound.GetVariable("atom");
        var position = new SoundPosition {
            Offset = new(GetFloat(x, 0f), GetFloat(y, 0f), GetFloat(z, 0f))
        };

        var hasAtom = atomValue.TryGetValueAsDreamObject<DreamObjectAtom>(out var atom);
        if (atom is DreamObjectMovable movable && movable.Entity.IsValid()) {
            position.AtomEntity = _entityManager.GetNetEntity(movable.Entity);
        } else if (atom is DreamObjectTurf turf) {
            position.AtomTurf = (turf.X, turf.Y, turf.Z);
        }

        // BYOND plays a sound with all of these at 0 and no atom as music or an interface sound
        if (!hasAtom && position.Offset == Vector3.Zero)
            return null;

        using var falloff = sound.GetVariable("falloff");
        position.Falloff = GetFloat(falloff, 1f);

        if (hasAtom) {
            using var transform = sound.GetVariable("transform");
            SetSoundTransform(ref position, transform);
        }

        return position;

        static float GetFloat(DreamValue value, float defaultValue) {
            return value.TryGetValueAsFloat(out var number) ? number : defaultValue;
        }
    }

    /// <summary>
    /// Reads a /sound's transform var: a list of up to 9 numbers, list(xx,xy,xz, yx,yy,yz, cx,cy,cz), whose missing or
    /// non-numeric elements keep their defaults, or a /matrix, whose x and y outputs become the sound's x and y
    /// </summary>
    private static void SetSoundTransform(ref SoundPosition position, DreamValue transform) {
        if (transform.TryGetValueAsDreamObject<DreamObjectMatrix>(out var matrix)) {
            // A matrix maps (x, y) to (a*x + b*y + c, d*x + e*y + f)
            position.TransformX = new(matrix.A, matrix.D, 0f);
            position.TransformY = new(matrix.B, matrix.E, 0f);
            position.TransformOffset = new(matrix.C, matrix.F, 0f);
            return;
        }

        if (!transform.TryGetValueAsDreamList(out var list))
            return;

        Span<float> rows = [1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f];
        var i = 0;
        foreach (var element in list.Enumerate()) {
            if (i >= rows.Length)
                break;
            if (element.TryGetValueAsFloat(out var number))
                rows[i] = number;
            i++;
        }

        position.TransformX = new(rows[0], rows[1], rows[2]);
        position.TransformY = new(rows[3], rows[4], rows[5]);
        position.TransformOffset = new(rows[6], rows[7], rows[8]);
    }

    /// <param name="message">The text, or null to clear the control</param>
    /// <param name="control">The control it goes to, or null for the default output</param>
    public void OutputControl(string? message, string? control) {
        var msg = new MsgOutput() {
            Value = message,
            Control = control
        };

        _replayRecorder.RecordOutput(Session, message ?? string.Empty, control);
        Session?.Channel.SendMessage(msg);
    }

    public Task<DreamValue> Prompt(DreamValueType types, string title, string message, string defaultValue) {
        var task = MakePromptTask(out var promptId);
        var msg = new MsgPrompt {
            PromptId = promptId,
            Title = title,
            Message = message,
            Types = types,
            DefaultValue = defaultValue
        };

        if ((types & FileUpload.Types) != 0)
            _filePrompts.Add(promptId, types);

        Session?.Channel.SendMessage(msg);
        return task;
    }

    /// <summary>Ask the client for the size of some maptext, as "WIDTHxHEIGHT"</summary>
    public Task<DreamValue> MeasureText(string text, int width) {
        var task = MakePromptTask(out var promptId);
        var msg = new MsgMeasureText {
            PromptId = promptId,
            Text = text,
            Width = width
        };

        Session?.Channel.SendMessage(msg);
        return task;
    }

    public void HandleMsgMeasureTextResponse(MsgMeasureTextResponse message) {
        if (!_promptEvents.TryGetValue(message.PromptId, out var promptEvent) || _filePrompts.ContainsKey(message.PromptId)) {
            _sawmill.Warning($"{message.MsgChannel}: Received MsgMeasureTextResponse for prompt {message.PromptId} which does not exist.");
            return;
        }

        promptEvent.Invoke(new DreamValue($"{message.Width}x{message.Height}"));
        _promptEvents.Remove(message.PromptId);
    }

    public Task<DreamValue> SoundQuery() {
        var task = MakePromptTask(out var promptId);
        var msg = new MsgSoundQuery {
            PromptId = promptId,
        };

        Session?.Channel.SendMessage(msg);
        return task;
    }

    public async Task<DreamValue> PromptList(DreamValueType types, DreamList list, string title, string message, DreamValue defaultValue) {
        DreamValue[] listValues = list.ToArray();
        foreach (var value in listValues)
            value.IncRef();

        List<string> promptValues = new(listValues.Length);
        foreach (var value in listValues) {
            if (types.HasFlag(DreamValueType.Obj) && !value.TryGetValueAsDreamObject<DreamObjectMovable>(out _))
                continue;
            if (types.HasFlag(DreamValueType.Mob) && !value.TryGetValueAsDreamObject<DreamObjectMob>(out _))
                continue;
            if (types.HasFlag(DreamValueType.Turf) && !value.TryGetValueAsDreamObject<DreamObjectTurf>(out _))
                continue;
            if (types.HasFlag(DreamValueType.Area) && !value.TryGetValueAsDreamObject<DreamObjectArea>(out _))
                continue;

            promptValues.Add(value.StringifyWithoutArticle());
        }

        if (promptValues.Count == 0)
            return DreamValue.Null;

        var task = MakePromptTask(out var promptId);
        var msg = new MsgPromptList {
            PromptId = promptId,
            Title = title,
            Message = message,
            CanCancel = (types & DreamValueType.Null) == DreamValueType.Null,
            DefaultValue = defaultValue.StringifyWithoutArticle(),
            Values = promptValues.ToArray()
        };

        Session?.Channel.SendMessage(msg);

        // The client returns the index of the selected item, this needs turned back into the DreamValue.
        var selectedIndex = await task;
        if (selectedIndex.TryGetValueAsInteger(out int index) && index < listValues.Length) {
            var selected = listValues[index];

            selected.IncRef();
            foreach (var value in listValues)
                value.DecRef();

            return selected;
        }

        // Client returned an invalid value.
        // Return the first value in the list, or null if cancellable
        if (msg.CanCancel) {
            return DreamValue.Null;
        } else {
            listValues[0].IncRef();
            foreach (var value in listValues)
                value.DecRef();

            return listValues[0];
        }
    }

    public Task<DreamValue> WinExists(string controlId) {
        var task = MakePromptTask(out var promptId);
        var msg = new MsgWinExists() {
            PromptId = promptId,
            ControlId = controlId
        };

        Session?.Channel.SendMessage(msg);

        return task;
    }

    public Task<DreamValue> WinGet(string controlId, string queryValue) {
        var task = MakePromptTask(out var promptId);
        var msg = new MsgWinGet() {
            PromptId = promptId,
            ControlId = controlId,
            QueryValue = queryValue
        };

        Session?.Channel.SendMessage(msg);

        return task;
    }

    public Task<DreamValue> Alert(string title, string message, string button1, string button2, string button3) {
        var task = MakePromptTask(out var promptId);
        var msg = new MsgAlert() {
            PromptId = promptId,
            Title = title,
            Message = message,
            Button1 = button1,
            Button2 = button2,
            Button3 = button3
        };

        Session?.Channel.SendMessage(msg);
        return task;
    }

    private Task<DreamValue> MakePromptTask(out int promptId) {
        TaskCompletionSource<DreamValue> tcs = new();
        promptId = _nextPromptEvent++;

        _promptEvents.Add(promptId, response => {
            tcs.TrySetResult(response);
        });

        return tcs.Task;
    }

    public void BrowseResource(DreamResource resource, string filename) {
        if (resource.ResourceData == null)
            return;

        var msg = new MsgBrowseResource() {
            Filename = filename,
            DataHash = CryptoGenericHashBlake2B.Hash(32, resource.ResourceData!, ReadOnlySpan<byte>.Empty)
        };
        _permittedBrowseRscFiles[filename] = resource;

        Session?.Channel.SendMessage(msg);
    }

    public void HandleBrowseResourceRequest(string filename) {
        if(_permittedBrowseRscFiles.TryGetValue(filename, out var dreamResource)) {
            var msg = new MsgBrowseResourceResponse() {
                Filename = filename,
                Data = dreamResource.ResourceData!, //honestly if this is null, something mega fucked up has happened and we should error hard
            };
            _permittedBrowseRscFiles.Remove(filename);
            Session?.Channel.SendMessage(msg);
        } else {
            _sawmill.Error($"Client({Session}) requested a browse_rsc file they had not been permitted to request ({filename}).");
        }
    }

    public void Browse(string? body, string? options) {
        string? window = null;
        Vector2i size = (480, 480);

        if (options != null) {
            foreach (string option in options.Split(',', ';', '&')) {
                string optionTrimmed = option.Trim();

                if (optionTrimmed != string.Empty) {
                    string[] optionSeparated = optionTrimmed.Split("=", 2);
                    if (optionSeparated.Length != 2)
                        continue;

                    string key = optionSeparated[0];
                    string value = optionSeparated[1];

                    if (key == "window") {
                        window = value;
                    } else if (key == "size") {
                        string[] sizeSeparated = value.Split("x", 2);

                        // An invalid size opens the window at the default size
                        if (sizeSeparated.Length == 2 &&
                            TryParsePixels(sizeSeparated[0], out var width) && TryParsePixels(sizeSeparated[1], out var height))
                            size = (width, height);
                    }
                }
            }
        }

        var msg = new MsgBrowse() {
            Size = size,
            Window = window,
            HtmlSource = body
        };

        Session?.Channel.SendMessage(msg);

        // Sizes scaled to the client's display can have fractions. They're cut off, as winset() does.
        static bool TryParsePixels(string text, out int pixels) {
            var valid = float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) &&
                        value is >= 0 and <= ushort.MaxValue;

            pixels = valid ? (int)value : 0;
            return valid;
        }
    }

    public void WinSet(string? controlId, string @params) {
        var msg = new MsgWinSet() {
            ControlId = controlId,
            Params = @params
        };

        Session?.Channel.SendMessage(msg);
    }

    public void WinClone(string controlId, string cloneId) {
        var msg = new MsgWinClone() { ControlId = controlId, CloneId = cloneId };

        Session?.Channel.SendMessage(msg);
    }

    /// <summary>
    /// Sends a URL to the client to open.
    /// Can be a website, a topic call, or another server to connect to.
    /// </summary>
    /// <param name="url">URL to open on the client's side</param>
    public void SendLink(string url) {
        var msg = new MsgLink {
            Url = url
        };

        Session?.Channel.SendMessage(msg);
    }

    /// <summary>
    /// Prompts the user to save a file to disk
    /// </summary>
    /// <param name="file">File to save</param>
    /// <param name="suggestedName">Suggested name to save the file as</param>
    public void SendFile(DreamResource file, string suggestedName) {
        var msg = new MsgFtp {
            ResourceId = file.Id,
            SuggestedName = suggestedName
        };

        Session?.Channel.SendMessage(msg);
    }

    public bool TryConvertPromptResponse(DreamValueType type, object? value, out DreamValue converted) {
        bool CanBe(DreamValueType canBeType) => (type == DreamValueType.Anything) || ((type & canBeType) != 0x0);
        bool anything = (type & ~DreamValueType.Null) == DreamValueType.Anything; // Also "null|anything", which is just Null

        if (CanBe(DreamValueType.Null) && value == null) {
            converted = DreamValue.Null;
            return true;
        } else if (CanBe(DreamValueType.Text | DreamValueType.Message | DreamValueType.CommandText) && value is string strVal) {
            converted = new(strVal);
            return true;
        } else if (CanBe(DreamValueType.Num) && value is float numVal) {
            converted = new DreamValue(numVal);
            return true;
        } else if (CanBe(DreamValueType.Color) && value is Color colorVal) {
            converted = new DreamValue(colorVal.ToHexNoAlpha());
            return true;
        } else if (((type & DreamValueType.AllAtomTypes) != 0 || anything) && value is ClientObjectReference clientRef) {
            var atom = _dreamManager.GetFromClientReference(this, clientRef);

            if (atom != null) {
                if (!anything && ((atom.IsSubtypeOf(_objectTree.Obj) && !CanBe(DreamValueType.Obj)) ||
                    (atom.IsSubtypeOf(_objectTree.Mob) && !CanBe(DreamValueType.Mob)) ||
                    (atom.IsSubtypeOf(_objectTree.Turf) && !CanBe(DreamValueType.Turf)))) {
                    converted = default;
                    return false;
                }

                converted = new(atom);
                return true;
            }
        }

        converted = default;
        return false;
    }
}
