using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using OpenDreamRuntime.Procs.Native;
using OpenDreamShared;
using OpenDreamShared.Dream;
using OpenDreamShared.Network.Messages;
using Robust.Shared.Configuration;
using Robust.Shared.Console;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace OpenDreamRuntime;

public sealed partial class DreamManager {
    private static readonly byte[] ByondTopicHeaderRaw = { 0x00, 0x83 };
    private static readonly byte[] ByondTopicHeaderEncrypted = { 0x00, 0x15 };

    [Dependency] private IServerNetManager _netManager = default!;
    [Dependency] private IConfigurationManager _config = default!;

    /// <summary>
    /// The most characters of a ban's message that a player is shown. A refusal has to fit in one packet: the player
    /// sees nothing of one that's over 8 KB, and each character takes up to 6 bytes.
    /// </summary>
    private const int MaxRefusalLength = 1000;

    private readonly Dictionary<NetUserId, DreamConnection> _connections = new();

    /// <summary>The skin each player was sent, when the game has more than one</summary>
    private readonly Dictionary<NetUserId, string> _playerSkins = new();
    private readonly Dictionary<string, NetUserId> _guestIds = new();

    /// <summary>The keys that /world/opendream_key() gave players who are connecting, until they're in</summary>
    private readonly Dictionary<NetUserId, string> _keysAtConnect = new();

    public IEnumerable<DreamConnection> Connections => _connections.Values;

    public ushort? ActiveTopicPort {
        get {
            if (_worldTopicSocket is null)
                return null;

            if (_worldTopicSocket.LocalEndPoint is not IPEndPoint boundEndpoint) {
                throw new NotSupportedException($"Cannot retrieve bound topic port! Endpoint: {_worldTopicSocket.LocalEndPoint}");
            }

            return (ushort)boundEndpoint.Port;
        }
    }

    private Socket? _worldTopicSocket;
    private CancellationTokenSource? _worldTopicCancellationToken;
    private ulong _topicsProcessed;

    private void InitializeConnectionManager() {
        _netManager.AssignUserIdCallback = AssignGuestIdTask;
        _netManager.Connecting += HandleConnecting;
        _playerManager.PlayerStatusChanged += OnPlayerStatusChanged;

        _netManager.RegisterNetMessage<MsgUpdateStatPanels>();
        _netManager.RegisterNetMessage<MsgSelectStatPanel>(RxSelectStatPanel);
        _netManager.RegisterNetMessage<MsgOutput>();
        _netManager.RegisterNetMessage<MsgAlert>();
        _netManager.RegisterNetMessage<MsgPrompt>();
        _netManager.RegisterNetMessage<MsgPromptList>();
        _netManager.RegisterNetMessage<MsgPromptResponse>(RxPromptResponse);
        _netManager.RegisterNetMessage<MsgSoundQuery>();
        _netManager.RegisterNetMessage<MsgSoundQueryResponse>(RxSoundQueryResponse);
        _netManager.RegisterNetMessage<MsgMeasureText>();
        _netManager.RegisterNetMessage<MsgMeasureTextResponse>(RxMeasureTextResponse);
        _netManager.RegisterNetMessage<MsgBrowseResource>();
        _netManager.RegisterNetMessage<MsgBrowseResourceRequest>(RxBrowseResourceRequest);
        _netManager.RegisterNetMessage<MsgBrowseResourceResponse>();
        _netManager.RegisterNetMessage<MsgBrowse>();
        _netManager.RegisterNetMessage<MsgLookupResource>(RxLookupResourceRequest);
        _netManager.RegisterNetMessage<MsgLookupResourceResponse>();
        _netManager.RegisterNetMessage<MsgTopic>(RxTopic);
        _netManager.RegisterNetMessage<MsgWinSet>();
        _netManager.RegisterNetMessage<MsgWinClone>();
        _netManager.RegisterNetMessage<MsgWinExists>();
        _netManager.RegisterNetMessage<MsgWinGet>();
        _netManager.RegisterNetMessage<MsgLink>();
        _netManager.RegisterNetMessage<MsgFtp>();
        _netManager.RegisterNetMessage<MsgRequestUpload>();
        _netManager.RegisterNetMessage<MsgUpload>(RxUpload);
        _netManager.RegisterNetMessage<MsgLoadInterface>();
        _netManager.RegisterNetMessage<MsgAckLoadInterface>(RxAckLoadInterface);
        _netManager.RegisterNetMessage<MsgRequestSkin>(RxRequestSkin);
        _netManager.RegisterNetMessage<MsgSound>();
        _netManager.RegisterNetMessage<MsgUpdateClientInfo>();
        _netManager.RegisterNetMessage<MsgAllAppearances>();

        var topicPort = _config.GetCVar(OpenDreamCVars.TopicPort);
        var worldTopicAddress = new IPEndPoint(IPAddress.Loopback, topicPort);
        _sawmill.Debug($"Binding World Topic at {worldTopicAddress}");
        _worldTopicSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) {
            ReceiveTimeout = 5000,
            SendTimeout = 5000,
            ExclusiveAddressUse = false
        };
        _worldTopicSocket.Bind(worldTopicAddress);
        _worldTopicSocket.Listen();
        _worldTopicCancellationToken = new CancellationTokenSource();
        _ = WorldTopicListener(_worldTopicCancellationToken.Token);
    }

    /// <summary>
    /// Ensure guests keep the same UserId upon rejoining, since DM games identify players by username
    /// </summary>
    /// <remarks>
    /// This does mean someone could hijack a guest's session by joining with their name.
    /// In the long term we'll want to replace usernames with user IDs DM-side.
    /// </remarks>
    private Task<NetUserId?> AssignGuestIdTask(string username) {
        if (!_guestIds.TryGetValue(username, out var userId)) {
            userId = new(Guid.NewGuid());
            _guestIds.Add(username, userId);
        }

        return Task.FromResult<NetUserId?>(userId);
    }

    /// <summary>
    /// Asks /world/opendream_key() for the key of a player who is connecting, then /world/IsBanned() about them
    /// under it, before they get a client. Refuses them if either says so.
    /// </summary>
    public async Task HandleConnecting(NetConnectingArgs args) {
        _keysAtConnect.Remove(args.UserId);

        // The server may be full already, or the world may still be waiting for the debugger to start it
        if (args.IsDenied || !Initialized)
            return;

        var key = await GetKey(args.UserId, args.UserName);
        if (key == null) {
            args.Deny("The server couldn't look up your account. Try again later.");
            return;
        }

        if (key != args.UserName)
            _sawmill.Info($"'{args.UserName}' plays as '{key}'");

        var ckey = DreamProcNativeHelpers.Ckey(key);
        foreach (var (userId, connection) in _connections) {
            if (userId != args.UserId && connection.Session != null && DreamProcNativeHelpers.Ckey(connection.Key) == ckey) {
                _sawmill.Info($"Denied access to '{args.UserName}': '{connection.Key}' is already connected");
                args.Deny($"Someone is already playing as {key}.");
                return;
            }
        }

        // BYOND doesn't ask about anyone playing from the server's own computer
        if (!IPAddress.IsLoopback(args.IP.Address)) {
            var address = DreamConnection.GetAddressText(args.IP.Address);
            var refusal = await GetBanRefusal(key, address);
            if (refusal != null) {
                _sawmill.Info($"Denied access to '{key}' connecting from {address}");
                args.Deny(refusal);
                return;
            }
        }

        _keysAtConnect[args.UserId] = key;
    }

    /// <summary>
    /// Calls /world/opendream_key(), which may sleep
    /// </summary>
    /// <returns>The player's key, or null if they have none</returns>
    private Task<string?> GetKey(NetUserId userId, string userName) {
        var key = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);

        DreamThread.Run("opendream_key", async state => {
            try {
                using var result = await state.Call(WorldInstance.GetProc("opendream_key"), WorldInstance, null,
                    new DreamValue(userId.ToString()),
                    new DreamValue(userName));

                key.SetResult(ReadKey(result, userName));
            } finally {
                // An error that ends the whole thread leaves no return value, so the player has no key. Falling back
                // to their account's name would hand them the key of whoever else has that name.
                if (key.TrySetResult(null))
                    _sawmill.Warning($"Denied access to '{userName}': /world/opendream_key() ended without returning");
            }

            return DreamValue.Null;
        }).Dispose();

        return key.Task;
    }

    /// <summary>
    /// Reads the return value of /world/opendream_key(), which must be text that has a ckey
    /// </summary>
    private string? ReadKey(DreamValue key, string userName) {
        if (key.TryGetValueAsString(out var text) && DreamProcNativeHelpers.Ckey(text) != string.Empty)
            return text;

        _sawmill.Warning($"Denied access to '{userName}': /world/opendream_key() gave them the key {key}, which can't be one");
        return null;
    }

    /// <summary>
    /// Calls /world/IsBanned(), which may sleep
    /// </summary>
    /// <returns>What to tell the player if they may not join, or null if they may</returns>
    private Task<string?> GetBanRefusal(string key, string address) {
        var computerId = DreamConnection.GetComputerId(key);
        WorldBanList.Find(key, address, computerId, isConnecting: true); // BYOND updates its sticky bans before the proc runs

        // The player's handshake goes on once this has a result, which shouldn't happen inside of the DM thread
        var refusal = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);

        DreamThread.Run("IsBanned", async state => {
            try {
                var result = await state.Call(WorldInstance.GetProc("IsBanned"), WorldInstance, null,
                    new DreamValue(key),
                    new DreamValue(address),
                    new DreamValue(computerId),
                    new DreamValue(DreamConnection.ConnectionType));

                refusal.SetResult(GetBanRefusal(result));
            } finally {
                // An error that ends the whole thread leaves no return value. Like a runtime error before
                // the proc set one, it doesn't keep the player out.
                refusal.TrySetResult(null);
            }

            return DreamValue.Null;
        }).Dispose();

        return refusal.Task;
    }

    /// <summary>
    /// Reads the return value of /world/IsBanned(). Any true value keeps the player out, unless it's a list with a true "Login".
    /// The player is shown the list's "message", or its "desc", which isn't in the DM reference.
    /// </summary>
    private static string? GetBanRefusal(DreamValue isBanned) {
        if (!isBanned.IsTruthy())
            return null;

        string? message = null;
        if (isBanned.TryGetValueAsDreamList(out var ban)) {
            using var login = ban.GetElement(new DreamValue("Login"));
            if (login.IsTruthy())
                return null;

            using var messageValue = ban.GetElement(new DreamValue("message"));
            using var descValue = ban.GetElement(new DreamValue("desc"));
            if (!messageValue.TryGetValueAsString(out message) || message == string.Empty)
                descValue.TryGetValueAsString(out message);
        }

        if (string.IsNullOrWhiteSpace(message))
            return "Access denied.";

        // It's shown as plain text
        message = HttpUtility.HtmlDecode(HtmlTagRegex().Replace(StringFormatDecoder.RemoveFormatting(message), string.Empty)).Trim();
        if (message.Length > MaxRefusalLength)
            message = $"{message[..MaxRefusalLength]}...";

        return $"Banned by host: {message}";
    }

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex HtmlTagRegex();

    private void ShutdownConnectionManager() {
        _netManager.Connecting -= HandleConnecting;
        _worldTopicSocket!.Dispose();
        _worldTopicCancellationToken!.Cancel();
    }

    /// <summary>
    /// A world topic as the log shows it: each parameter's name, with its value replaced by "…".
    /// Values can be passwords and keys that games keep out of their own logs.
    /// </summary>
    public static string TopicForLog(string topic) {
        var parts = topic.Split('&');
        for (int i = 0; i < parts.Length; i++) {
            int equals = parts[i].IndexOf('=');
            if (equals >= 0)
                parts[i] = parts[i][..equals] + "=…";
        }

        return string.Join('&', parts);
    }

    private async Task ConsumeAndHandleWorldTopicSocket(Socket remote, CancellationToken cancellationToken) {
        var topicId = ++_topicsProcessed;
        try {
            using (remote)
                try {
                    async Task<string?> ParseByondTopic(Socket from) {
                        var buffer = new byte[2];
                        await from.ReceiveAsync(buffer, cancellationToken);
                        if (!buffer.SequenceEqual(ByondTopicHeaderRaw)) {
                            if (buffer.SequenceEqual(ByondTopicHeaderEncrypted))
                                _sawmill.Warning("Encrypted World Topic request is not implemented.");
                            return null;
                        }

                        await from.ReceiveAsync(buffer, cancellationToken);
                        if (BitConverter.IsLittleEndian)
                            buffer = buffer.Reverse().ToArray();
                        var length = BitConverter.ToUInt16(buffer);

                        buffer = new byte[length];
                        var totalRead = 0;
                        do {
                            var read = await from.ReceiveAsync(
                                new Memory<byte>(buffer, totalRead, length - totalRead),
                                cancellationToken);
                            if(read == 0 && totalRead != length) {
                                _sawmill.Warning("failed to parse byond topic due to insufficient data read");
                                return null;
                            }

                            totalRead += read;
                        } while (totalRead < length);

                        return Encoding.ASCII.GetString(buffer[6..^1]);
                    }

                    var topic = await ParseByondTopic(remote);
                    if (topic is null) {
                        return;
                    }

                    var remoteAddress = (remote.RemoteEndPoint as IPEndPoint)!.Address.ToString();
                    _sawmill.Debug($"World Topic #{topicId}: '{remoteAddress}' -> '{TopicForLog(topic)}'");
                    var tcs = new TaskCompletionSource<DreamValue>();
                    DreamThread.Run("Topic Handler", async state => {
                        var topicProc = WorldInstance.GetProc("Topic");

                        var result = await state.Call(topicProc, WorldInstance, null, new DreamValue(topic), new DreamValue(remoteAddress));
                        tcs.SetResult(result);
                        return result;
                    }).Dispose();

                    var topicResponse = await tcs.Task;
                    if (topicResponse.IsNull) {
                        return;
                    }

                    byte[] responseData;
                    byte responseType;
                    switch (topicResponse.Type) {
                        case DreamValue.DreamValueType.Float:
                            responseType = 0x2a;
                            responseData = BitConverter.GetBytes(topicResponse.MustGetValueAsFloat());
                            break;

                        case DreamValue.DreamValueType.String:
                            responseType = 0x06;
                            responseData = Encoding.ASCII.GetBytes(topicResponse.MustGetValueAsString().Replace("\0", "")).Append((byte)0x00).ToArray();
                            break;

                        case DreamValue.DreamValueType.DreamResource:
                        case DreamValue.DreamValueType.DreamObject:
                        case DreamValue.DreamValueType.DreamType:
                        case DreamValue.DreamValueType.DreamProc:
                        case DreamValue.DreamValueType.Appearance:
                        default:
                            _sawmill.Warning($"Unimplemented /world/Topic response type: {topicResponse.Type}");
                            return;
                    }

                    var totalLength = (ushort)(responseData.Length + 1);
                    var lengthData = BitConverter.GetBytes(totalLength);
                    if (BitConverter.IsLittleEndian)
                        lengthData = lengthData.Reverse().ToArray();

                    var responseBuffer = new List<byte>(ByondTopicHeaderRaw);
                    responseBuffer.AddRange(lengthData);
                    responseBuffer.Add(responseType);
                    responseBuffer.AddRange(responseData);
                    var responseActual = responseBuffer.ToArray();

                    var sent = await remote.SendAsync(responseActual, cancellationToken);
                    if (sent != responseActual.Length)
                        _sawmill.Warning("Failed to reply to /world/Topic: response buffer not fully sent");
                }
                finally {
                    await remote.DisconnectAsync(false, cancellationToken);
                }
        } catch (Exception ex) {
            _sawmill.Warning("Error processing topic #{0}: {1}", topicId, ex);
        } finally {
            _sawmill.Debug("Finished world topic #{0}", topicId);
        }
    }

    private async Task WorldTopicListener(CancellationToken cancellationToken) {
        if (_worldTopicSocket is null)
            throw new InvalidOperationException("Attempted to start the World Topic Listener without a valid socket bind address.");

        while (!cancellationToken.IsCancellationRequested) {
            var pending = await _worldTopicSocket.AcceptAsync(cancellationToken);
            _ = ConsumeAndHandleWorldTopicSocket(pending, cancellationToken);
        }

        _worldTopicSocket!.Dispose();
        _worldTopicSocket = null!;
    }

    private void RxSelectStatPanel(MsgSelectStatPanel message) {
        var connection = ConnectionForChannel(message.MsgChannel);
        connection.HandleMsgSelectStatPanel(message);
    }

    private void RxPromptResponse(MsgPromptResponse message) {
        var connection = ConnectionForChannel(message.MsgChannel);
        connection.HandleMsgPromptResponse(message);
    }

    private void RxUpload(MsgUpload message) {
        var connection = ConnectionForChannel(message.MsgChannel);
        connection.HandleMsgUpload(message);
    }

    private void RxSoundQueryResponse(MsgSoundQueryResponse message) {
        var connection = ConnectionForChannel(message.MsgChannel);
        connection.HandleMsgSoundQueryResponse(message);
    }

    private void RxMeasureTextResponse(MsgMeasureTextResponse message) {
        var connection = ConnectionForChannel(message.MsgChannel);
        connection.HandleMsgMeasureTextResponse(message);
    }

    private void RxTopic(MsgTopic message) {
        var connection = ConnectionForChannel(message.MsgChannel);
        connection.HandleMsgTopic(message);
    }

    /// <summary>
    /// Sends a player one of the game's skins: the one they picked, or the game's own for one it doesn't have
    /// </summary>
    private void SendSkin(ICommonSession session, string? skin = null) {
        if (skin == null || !_dreamResourceManager.Skins.TryGetValue(skin, out var interfaceFile)) {
            skin = _dreamResourceManager.DefaultSkin;
            interfaceFile = _dreamResourceManager.InterfaceFile;
        }

        if (skin != null)
            _playerSkins[session.UserId] = skin;
        else
            _playerSkins.Remove(session.UserId);

        session.Channel.SendMessage(new MsgLoadInterface {
            InterfaceText = interfaceFile?.ReadAsString(),
            Skin = skin ?? string.Empty,
            Skins = _dreamResourceManager.Skins.Keys
                .OrderBy(path => path != _dreamResourceManager.DefaultSkin) // The game's own first
                .ToArray()
        });
    }

    private void RxRequestSkin(MsgRequestSkin message) {
        var player = _playerManager.GetSessionByChannel(message.MsgChannel);
        if (player.Status == SessionStatus.InGame)
            return; // Skins are picked while joining. A player changes theirs by reconnecting.

        SendSkin(player, message.Skin);
    }

    private void RxAckLoadInterface(MsgAckLoadInterface message) {
        // Once the client loaded the interface, move them to in-game.
        var player = _playerManager.GetSessionByChannel(message.MsgChannel);
        if(player.Status != SessionStatus.InGame) //Don't rejoin if this is a hot reload of interface
            _playerManager.JoinGame(player);
    }

    private void RxBrowseResourceRequest(MsgBrowseResourceRequest message) {
        var connection = ConnectionForChannel(message.MsgChannel);
        connection.HandleBrowseResourceRequest(message.Filename);
    }

    private void RxLookupResourceRequest(MsgLookupResource message) {
        var msg = new MsgLookupResourceResponse {
            ResourceId = 0,
            ResourcePathOrRef = message.ResourcePathOrRef,
            Success = false
        };

        if (_dreamResourceManager.TryLoadResource(message.ResourcePathOrRef, out var dreamResource)) {
            msg.ResourceId = dreamResource.Id;
            msg.Success = true;
        }

        message.MsgChannel.SendMessage(msg);
    }

    private DreamConnection ConnectionForChannel(INetChannel channel) {
        return _connections[_playerManager.GetSessionByChannel(channel).UserId];
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs e) {
        switch (e.NewStatus) {
            case SessionStatus.Connected:
                SendSkin(e.Session);
                _view3DRules.SendTo(e.Session.Channel);
                break;

            case SessionStatus.InGame: {
                if (!_keysAtConnect.Remove(e.Session.UserId, out var key))
                    key = e.Session.Name;

                // Someone whose key has changed since they were last here, such as by linking their account to
                // another key, comes back as a new player. Their old connection has already been disconnected.
                if (!_connections.TryGetValue(e.Session.UserId, out var connection) || connection.Key != key) {
                    connection = new DreamConnection(key, e.Session.UserId);

                    _connections[e.Session.UserId] = connection;
                }

                connection.HandleConnection(e.Session);
                break;
            }

            case SessionStatus.Disconnected: {
                _playerSkins.Remove(e.Session.UserId);
                if (_connections.TryGetValue(e.Session.UserId, out var connection))
                    connection.HandleDisconnection();

                break;
            }
        }
    }

    private void UpdateStat() {
        foreach (var connection in _connections.Values) {
            connection.UpdateStat();
        }
    }

    public DreamConnection GetConnectionBySession(ICommonSession session) {
        return _connections[session.UserId];
    }

    public void HotReloadInterface() {
        foreach (var skin in _dreamResourceManager.Skins.Values)
            skin.ReloadFromDisk();

        foreach (var connection in _connections.Values) {
            if (connection.Session is not { } session)
                continue;

            SendSkin(session, _playerSkins.GetValueOrDefault(session.UserId));
        }
    }

    public void HotReloadResource(string fileName) {
        //ensure all paths are relative for consistency
        var path = Path.GetRelativePath(_dreamResourceManager.RootPath, fileName);
        var resource = _dreamResourceManager.LoadResource(path);
        var msgBrowseResource = new MsgNotifyResourceUpdate { //send a message that this resource id has been updated, let the clients handle re-requesting it
            ResourceId = resource.Id
        };

        resource.ReloadFromDisk();
        _dreamResourceManager.GeneratedIcons.Clear(); // Some may have been made from the old file
        foreach (var connection in _connections.Values) {
            connection.Session?.Channel.SendMessage(msgBrowseResource);
        }
    }
}

public sealed class HotReloadInterfaceCommand : IConsoleCommand {
    // ReSharper disable once StringLiteralTypo
    public string Command => "hotreloadinterface";
    public string Description => "Reload the .dmf interface and send the update to all clients";
    public string Help => "";
    public bool RequireServerOrSingleplayer => true;

    public void Execute(IConsoleShell shell, string argStr, string[] args) {
        if(!shell.IsLocal) {
            shell.WriteError("You cannot use this command as a client. Execute it on the server console.");
            return;
        }

        if (args.Length != 0) {
            shell.WriteError("This command does not take any arguments!");
            return;
        }

        DreamManager dreamManager = IoCManager.Resolve<DreamManager>();
        dreamManager.HotReloadInterface();
        shell.WriteLine("Reloading interface");
    }
}

public sealed class HotReloadResourceCommand : IConsoleCommand {
    // ReSharper disable once StringLiteralTypo
    public string Command => "hotreloadresource";
    public string Description => "Reload a specified resource and send the update to all clients who have the old version already";
    public string Help => "";
    public bool RequireServerOrSingleplayer => true;

    public void Execute(IConsoleShell shell, string argStr, string[] args) {
        if(!shell.IsLocal) {
            shell.WriteError("You cannot use this command as a client. Execute it on the server console.");
            return;
        }

        if (args.Length != 1) {
            shell.WriteError("This command requires a file path to reload as an argument! Example: hotreloadresource ./path/to/resource.dmi");
            return;
        }

        DreamManager dreamManager = IoCManager.Resolve<DreamManager>();
        shell.WriteLine($"Reloading {args[0]}");
        dreamManager.HotReloadResource(args[0]);
    }
}
