using System;
using Robust.Shared.Configuration;

namespace OpenDreamShared;

[CVarDefs]
public abstract class OpenDreamCVars {
    public static readonly CVarDef<string> JsonPath =
        CVarDef.Create("opendream.json_path", string.Empty, CVar.SERVERONLY);

    public static readonly CVarDef<int> DownloadTimeout =
        CVarDef.Create("opendream.download_timeout", 30, CVar.CLIENTONLY);

    public static readonly CVarDef<bool> AlwaysShowExceptions =
        CVarDef.Create("opendream.always_show_exceptions", false, CVar.SERVERONLY);

    public static readonly CVarDef<int> DebugAdapterLaunched =
        CVarDef.Create("opendream.debug_adapter_launched", 0, CVar.SERVERONLY);

    /// <summary>
    /// Older versions of BYOND used Internet Explorer. Set this if you need to spoof the old user agent.
    /// </summary>
    public static readonly CVarDef<bool> SpoofIEUserAgent =
        CVarDef.Create("opendream.spoof_ie_user_agent", false, CVar.CLIENTONLY);

    /// <summary>
    /// Not BYOND behaviour: walls cast line-of-sight shadows pixel by pixel, so tiles behind a corner can be partly seen,
    /// instead of every tile out of sight being hidden whole.
    /// Servers turn it on per client with the ".pixel-shadows on|off" command
    /// (e.g. winset(client, null, "command=\".pixel-shadows on\"")).
    /// Not archived, so one server's choice doesn't carry over to the next server.
    /// </summary>
    public static readonly CVarDef<bool> PixelShadows =
        CVarDef.Create("opendream.pixel_shadows", false, CVar.CLIENTONLY);

    /// <summary>
    /// Apply each game state from the server as soon as it arrives, like BYOND, instead of on RT's steady client clock, which
    /// keeps at least one state waiting and so shows every change 1-2 ticks after it arrives. Turn it off on a connection
    /// that delivers states unevenly; then net.buffer_size sets how many states are kept waiting to smooth that over.
    /// </summary>
    public static readonly CVarDef<bool> ApplyStatesOnArrival =
        CVarDef.Create("opendream.apply_states_on_arrival", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<string> WorldParams =
        CVarDef.Create("opendream.world_params", string.Empty, CVar.SERVERONLY);

    public static readonly CVarDef<ushort> TopicPort =
        CVarDef.Create<ushort>("opendream.topic_port", 25567, CVar.SERVERONLY);

    /// <summary>
    /// How large a /list's capacity has to be before it will be held in the list pool
    /// </summary>
    public static readonly CVarDef<int> ListPoolThreshold =
        CVarDef.Create("opendream.list_pool_threshold", 2048, CVar.SERVERONLY);

    /// <summary>
    /// The maximum amount of lists kept in the list pool
    /// </summary>
    public static readonly CVarDef<int> ListPoolSize =
        CVarDef.Create("opendream.list_pool_size", 256, CVar.SERVERONLY);

    /// <summary>
    /// If Tracy should be enabled. ONLY FUNCTIONS IN TOOLS BUILD.
    /// </summary>
    public static readonly CVarDef<bool> TracyEnable =
        CVarDef.Create("opendream.enable_tracy", false, CVar.SERVERONLY);

    /*
    * INFOLINKS
    */

    /// <summary>
    /// Link to Discord server to show in the launcher.
    /// </summary>
    public static readonly CVarDef<string> InfoLinksDiscord =
        CVarDef.Create("infolinks.discord", "", CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Link to forum to show in the launcher.
    /// </summary>
    public static readonly CVarDef<string> InfoLinksForum =
        CVarDef.Create("infolinks.forum", "", CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Link to GitHub page to show in the launcher.
    /// </summary>
    public static readonly CVarDef<string> InfoLinksGithub =
        CVarDef.Create("infolinks.github", "", CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Link to website to show in the launcher.
    /// </summary>
    public static readonly CVarDef<string> InfoLinksWebsite =
        CVarDef.Create("infolinks.website", "", CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Link to wiki to show in the launcher.
    /// </summary>
    public static readonly CVarDef<string> InfoLinksWiki =
        CVarDef.Create("infolinks.wiki", "", CVar.SERVER | CVar.REPLICATED);
}
