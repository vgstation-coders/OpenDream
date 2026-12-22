using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading.Tasks;
using Byond.TopicSender;
using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using Robust.Server;

namespace OpenDreamRuntime.Procs.Native;

internal static class DreamProcNativeWorld {
    /// <summary>
    /// Values stored by SetConfig() in the "admin" config set. <see cref="WorldBanList"/> has the bans.
    /// BYOND keeps these in its own config files; here they last until the server shuts down.
    /// </summary>
    private static readonly Dictionary<string, Dictionary<string, string>> StoredConfigSets = new();

    [DreamProc("Export")]
    [DreamProcParameter("Addr", Type = DreamValue.DreamValueTypeFlag.String)]
    [DreamProcParameter("File", Type = DreamValue.DreamValueTypeFlag.DreamObject)]
    [DreamProcParameter("Persist", Type = DreamValue.DreamValueTypeFlag.Float, DefaultValue = 0)]
    [DreamProcParameter("Clients", Type = DreamValue.DreamValueTypeFlag.DreamObject)]
    public static async Task<DreamValue> NativeProc_Export(AsyncNativeProc.AsyncNativeProcState state) {
        var addr = state.GetArgument(0, "Addr").Stringify();

        if (!Uri.TryCreate(addr, UriKind.RelativeOrAbsolute, out var uri))
            throw new ArgumentException("Unable to parse URI.");

        if (uri.Scheme is not ("http" or "https" or "byond"))
            throw new NotSupportedException($"Unknown scheme for world.Export: '{uri.Scheme}'");

        if (uri.Scheme is "byond") {
            var tenSecondTimeout = TimeSpan.FromSeconds(10);
            var topicClient = new TopicClient(new SocketParameters {
                ConnectTimeout = tenSecondTimeout,
                DisconnectTimeout = tenSecondTimeout,
                ReceiveTimeout = tenSecondTimeout,
                SendTimeout = tenSecondTimeout,
            });

            TopicResponse topicResponse;
            try {
                topicResponse = await topicClient.SendTopic(uri.Host, uri.Query[1..], Convert.ToUInt16(uri.Port));
            } catch (Exception e) when (e is SocketException or OperationCanceledException) {
                return DreamValue.Null; // The server couldn't be reached or didn't answer in time
            }

            switch (topicResponse.ResponseType) {
                case TopicResponseType.FloatResponse:
                    return new DreamValue(topicResponse.FloatData!.Value);

                case TopicResponseType.StringResponse:
                    return new DreamValue(topicResponse.StringData!);

                case TopicResponseType.UnknownResponse:
                    var byteList = state.ObjectTree.CreateList();
                    foreach (var @byte in topicResponse.RawData)
                        byteList.Add(new DreamValue(@byte));
                    return new DreamValue(byteList);

                default:
                    throw new IOException($"Topic returned an unknown response type: '{topicResponse.ResponseType}'");
            }
        }

        // TODO: Definitely cache HttpClient.
        using var client = new HttpClient();
        using var response = await TryGet(client, uri);

        var list = state.ObjectTree.CreateList();
        if (response == null) { // BYOND doesn't runtime without an answer, it gives these two
            list.Set(new DreamValue("STATUS"), new DreamValue("0 (null)"));
            list.Set(new DreamValue("CONTENT"), DreamValue.Null);
            return new DreamValue(list);
        }

        var contentBytes = await response.Content.ReadAsByteArrayAsync();
        foreach (var header in response.Headers) {
            // TODO: How to handle headers with multiple values?
            list.Set(new DreamValue(header.Key), new DreamValue(header.Value.First()));
        }

        var content = state.ResourceManager.CreateResource(contentBytes);
        list.Set(new DreamValue("STATUS"), new DreamValue(((int) response.StatusCode).ToString()));
        list.Set(new DreamValue("CONTENT"), new DreamValue(content));

        return new DreamValue(list);
    }

    /// <returns>Null if the server couldn't be reached or didn't answer in time</returns>
    private static async Task<HttpResponseMessage?> TryGet(HttpClient client, Uri uri) {
        try {
            return await client.GetAsync(uri);
        } catch (Exception e) when (e is HttpRequestException or TaskCanceledException) {
            return null;
        }
    }

    [DreamProc("Error")]
    [DreamProcParameter("exception", Type = DreamValue.DreamValueTypeFlag.DreamObject)]
    public static DreamValue NativeProc_Error(NativeProc.Bundle bundle, DreamObject? src, DreamObject? usr) {
        var exceptionArg = bundle.GetArgument(0, "exception");
        if (!exceptionArg.TryGetValueAsDreamObject<DreamObjectException>(out var exception)) // Ignore anything not an /exception
            return DreamValue.Null;
        if (!exception.Desc.TryGetValueAsString(out var exceptionDesc))
            return DreamValue.Null;

        bundle.DreamManager.WriteWorldLog(exceptionDesc, LogLevel.Error);
        return DreamValue.Null;
    }

    [DreamProc("GetConfig")]
    [DreamProcParameter("config_set", Type = DreamValue.DreamValueTypeFlag.String)]
    [DreamProcParameter("param", Type = DreamValue.DreamValueTypeFlag.String)]
    public static DreamValue NativeProc_GetConfig(NativeProc.Bundle bundle, DreamObject? src, DreamObject? usr) {
        bundle.GetArgument(0, "config_set").TryGetValueAsString(out var configSetArg);
        var param = bundle.GetArgument(1, "param");

        ProcessConfigSet(configSetArg, out _, out var configSet);

        switch (configSet) {
            case "env":
                if (param.IsNull) {
                    // DM ref says: "If no parameter is specified, a list of the names of all available parameters is returned."
                    // but apparently it's actually just null for "env".
                    return DreamValue.Null;
                } else if (param.TryGetValueAsString(out var paramString) && Environment.GetEnvironmentVariable(paramString) is string strValue) {
                    return new DreamValue(strValue);
                } else {
                    return DreamValue.Null;
                }
            case "ban":
            case "keyban": // Deprecated names for the same bans
            case "ipban": {
                if (param.TryGetValueAsString(out var banName))
                    return WorldBanList.Get(banName) is { } ban ? new DreamValue(ban) : DreamValue.Null;

                var list = bundle.ObjectTree.CreateList();
                foreach (var name in WorldBanList.GetNames())
                    list.Add(new DreamValue(name));

                return new(list);
            }
            case "admin": {
                StoredConfigSets.TryGetValue(configSet, out var set);

                if (param.TryGetValueAsString(out var paramName)) {
                    return (set != null && set.TryGetValue(paramName, out var value)) ? new DreamValue(value) : DreamValue.Null;
                }

                // No parameter gives a list of every parameter in the set
                var list = bundle.ObjectTree.CreateList();
                if (set != null) {
                    foreach (var name in set.Keys)
                        list.Add(new DreamValue(name));
                }

                return new(list);
            }
            default:
                throw new ArgumentException("Incorrect GetConfig config_set: " + configSet);
        }
    }

    [DreamProc("IsBanned")]
    [DreamProcParameter("key", Type = DreamValue.DreamValueTypeFlag.String)]
    [DreamProcParameter("address", Type = DreamValue.DreamValueTypeFlag.String)]
    [DreamProcParameter("computer_id", Type = DreamValue.DreamValueTypeFlag.String)]
    [DreamProcParameter("type", Type = DreamValue.DreamValueTypeFlag.String)]
    public static DreamValue NativeProc_IsBanned(NativeProc.Bundle bundle, DreamObject? src, DreamObject? usr) {
        bundle.GetArgument(0, "key").TryGetValueAsString(out var key);
        bundle.GetArgument(1, "address").TryGetValueAsString(out var address);
        bundle.GetArgument(2, "computer_id").TryGetValueAsString(out var computerId);

        var ban = WorldBanList.Find(key ?? string.Empty, address ?? string.Empty, computerId ?? string.Empty);
        return ban != null ? new(DreamProcNativeRoot.Params2List(bundle.ObjectTree, ban)) : DreamValue.Null;
    }

    [DreamProc("Profile")]
    [DreamProcParameter("command", Type = DreamValue.DreamValueTypeFlag.Float)]
    [DreamProcParameter("type", Type = DreamValue.DreamValueTypeFlag.String)]
    [DreamProcParameter("format", Type = DreamValue.DreamValueTypeFlag.String)]
    public static DreamValue NativeProc_Profile(NativeProc.Bundle bundle, DreamObject? src, DreamObject? usr) {
        bundle.GetArgument(0, "command").TryGetValueAsInteger(out var command);

        string? type, format;
        switch (bundle.Arguments.Length) {
            case 3:
                bundle.GetArgument(1, "type").TryGetValueAsString(out type);
                bundle.GetArgument(2, "format").TryGetValueAsString(out format);
                break;
            case 2:
                type = null;
                bundle.GetArgument(1, "type").TryGetValueAsString(out format);
                break;
            default:
                type = null;
                format = null;
                break;
        }

        // TODO: Actually return profiling data

        if (format == "json") {
            return new("[]");
        } else { // Anything else gives a /list
            DantomList dataList = bundle.ObjectTree.CreateList();

            if (type == "sendmaps") {
                dataList.Add(new("name"));
                dataList.Add(new("value"));
                dataList.Add(new("calls"));
            } else { // Anything else is a proc profile
                dataList.Add(new("name"));
                dataList.Add(new("self"));
                dataList.Add(new("total"));
                dataList.Add(new("real"));
                dataList.Add(new("over"));
                dataList.Add(new("calls"));
            }

            return new(dataList);
        }
    }

    [DreamProc("Reboot")]
    [DreamProcParameter("reason", Type = DreamValue.DreamValueTypeFlag.Float)]
    public static DreamValue NativeProc_Reboot(NativeProc.Bundle bundle, DreamObject? src, DreamObject? usr) {
        var server = IoCManager.Resolve<IBaseServer>();

        server.Shutdown("/world.Reboot() was called but restarting is very broken");
        return DreamValue.Null;
    }

    [DreamProc("SetConfig")]
    [DreamProcParameter("config_set", Type = DreamValue.DreamValueTypeFlag.String)]
    [DreamProcParameter("param", Type = DreamValue.DreamValueTypeFlag.String)]
    [DreamProcParameter("value", Type = DreamValue.DreamValueTypeFlag.String)]
    public static DreamValue NativeProc_SetConfig(NativeProc.Bundle bundle, DreamObject? src, DreamObject? usr) {
        bundle.GetArgument(0, "config_set").TryGetValueAsString(out var configSetArg);
        bundle.GetArgument(1, "param").TryGetValueAsString(out var param);
        var value = bundle.GetArgument(2, "value");

        ProcessConfigSet(configSetArg, out _, out var configSet);

        switch (configSet) {
            case "env":
                value.TryGetValueAsString(out var valueString);
                Environment.SetEnvironmentVariable(param, valueString);
                break;
            case "ban":
            case "keyban": // Deprecated names for the same bans
            case "ipban":
                if (param != null) // A null value removes the ban
                    WorldBanList.Set(param, value.TryGetValueAsString(out var banValue) ? banValue : null);
                break;
            case "admin": {
                if (param == null)
                    break;

                if (!StoredConfigSets.TryGetValue(configSet, out var set)) {
                    set = new();
                    StoredConfigSets.Add(configSet, set);
                }

                // A null value removes the parameter
                if (value.TryGetValueAsString(out var setValue))
                    set[param] = setValue;
                else
                    set.Remove(param);
                break;
            }
            default:
                throw new ArgumentException("Incorrect SetConfig config_set: " + configSet);
        }

        return DreamValue.Null;
    }

    [DreamProc("ODHotReloadInterface")]
    public static DreamValue NativeProc_ODHotReloadInterface(NativeProc.Bundle bundle, DreamObject? src, DreamObject? usr) {
        var dreamManager = IoCManager.Resolve<DreamManager>();
        dreamManager.HotReloadInterface();
        return DreamValue.Null;
    }

    [DreamProc("ODHotReloadResource")]
    [DreamProcParameter("file_name", Type = DreamValue.DreamValueTypeFlag.String)]
    public static DreamValue NativeProc_ODHotReloadResource(NativeProc.Bundle bundle, DreamObject? src, DreamObject? usr) {
        if (!bundle.GetArgument(0, "file_name").TryGetValueAsString(out var fileName))
            throw new ArgumentException("file_name must be a string");
        var dreamManager = IoCManager.Resolve<DreamManager>();
        dreamManager.HotReloadResource(fileName);
        return DreamValue.Null;
    }

    /// <summary>
    /// Determines the specified configuration space and configuration set in a config_set argument
    /// </summary>
    private static void ProcessConfigSet(string value, out string? configSpace, out string configSet) {
        int slash = value.IndexOf('/');

        // No specified config space, default to USER
        // TODO: Supposedly defaults to HOME in safe mode
        if (slash == -1) {
            configSpace = "USER";
            configSet = value;
            return;
        }

        configSpace = value.Substring(0, slash).ToUpperInvariant();
        configSet = value.Substring(slash + 1);
        switch (configSpace) {
            case "SYSTEM":
            case "USER":
            case "HOME":
            case "APP":
                return;
            default:
                throw new ArgumentException($"There is no \"{configSpace}\" configuration space");
        }
    }
}
