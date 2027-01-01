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
    /// instead of every tile out of sight being hidden whole. In the 3D view, that's the ground. What stands on it shows
    /// whole, if there's line of sight to where it stands.
    /// Servers turn it on per client with the ".pixel-shadows on|off" command
    /// (e.g. winset(client, null, "command=\".pixel-shadows on\"")).
    /// Not archived, so one server's choice doesn't carry over to the next server.
    /// </summary>
    public static readonly CVarDef<bool> PixelShadows =
        CVarDef.Create("opendream.pixel_shadows", false, CVar.CLIENTONLY);

    /// <summary>
    /// Not BYOND behaviour: draw the lights DM code makes with opendream_light() with soft shadows, on the graphics card.
    /// Otherwise it's just as vgstation13's lighting in BYOND has it, which costs the graphics card next to nothing. Nothing is
    /// ever brighter than that with shadows, either.
    /// Switched with the ".light-shadows on|off" client command.
    /// </summary>
    public static readonly CVarDef<bool> LightShadows =
        CVarDef.Create("opendream.light_shadows", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Not BYOND behaviour: the lightning of opendream_lightning() flashes. Otherwise it's a dim glow, for players that flashes
    /// are bad for. Switched with the ".weather-flashes on|off" client command.
    /// </summary>
    public static readonly CVarDef<bool> WeatherFlashes =
        CVarDef.Create("opendream.weather_flashes", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// How big the lights made with opendream_light() are, in tiles from their middle. Bigger lights have softer shadows.
    /// Only moves light around within a tile, so it's left to each player.
    /// </summary>
    public static readonly CVarDef<float> LightSoftness =
        CVarDef.Create("opendream.light_softness", 0.3f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// How much of the light made with opendream_light() bounces off floors and walls, from 0 to 1. Set by the server, as it
    /// changes how bright tiles are for DM code (opendream_lumcount()) too. It only softens shadows: what would be dark with
    /// vgstation13's lighting in BYOND stays dark, see LightGrid.FindShadowLight().
    /// </summary>
    public static readonly CVarDef<float> LightBounce =
        CVarDef.Create("opendream.light_bounce", 0.6f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>
    /// Not BYOND behaviour: how strongly sprites with OPENDREAM_GLOW in their appearance_flags, like laser beams, light up what's
    /// around them. From 0, which turns it off, to 2.
    /// Switched with the ".glow on|off" client command.
    /// </summary>
    public static readonly CVarDef<float> Glow =
        CVarDef.Create("opendream.glow", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Not BYOND behaviour: draw the map through a tilted perspective camera. Opaque atoms (walls, closed doors) become
    /// boxes, objects and mobs stand up as cards facing the camera, and everything else lies on the ground.
    /// Toggled with the "view3d" console command or the ".view3d on|off" client command, which also turns the camera
    /// (".view3d cw|ccw|follow"), with the 3D view's verbs, or with the \ key. What's a wall, a door or a table, and more, is
    /// up to the game: see View3DRules.
    /// </summary>
    public static readonly CVarDef<bool> View3D =
        CVarDef.Create("opendream.view3d", false, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// How far the 3D view's camera leans from looking straight down, in degrees
    /// </summary>
    public static readonly CVarDef<float> View3DTilt =
        CVarDef.Create("opendream.view3d_tilt", 40f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// How far the 3D view's camera is from the point it looks at, in tiles. Further is flatter.
    /// </summary>
    public static readonly CVarDef<float> View3DDistance =
        CVarDef.Create("opendream.view3d_distance", 20f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Which way the 3D view's camera looks: 0 north, 1 east, 2 south, 3 west. Turned with ".view3d cw|ccw" or the
    /// [ and ] keys. Not archived, so each session starts looking north, as the 2D view does.
    /// </summary>
    public static readonly CVarDef<int> View3DHeading =
        CVarDef.Create("opendream.view3d_heading", 0, CVar.CLIENTONLY);

    /// <summary>
    /// The 3D view's camera turns to look the way the player's mob faces
    /// </summary>
    public static readonly CVarDef<bool> View3DFollow =
        CVarDef.Create("opendream.view3d_follow", false, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Draw the 3D view at the map's on-screen resolution, instead of at one pixel per icon pixel and scaled up. Sharper
    /// and steadier in motion, for more GPU work.
    /// </summary>
    public static readonly CVarDef<bool> View3DFullResolution =
        CVarDef.Create("opendream.view3d_full_resolution", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// How far up the screen the 3D view draws the player: 0 at the bottom, 0.5 in the middle, 1 at the top. Above the
    /// middle, the screen shows less of the distance, which walls mostly hide, and more of what's near.
    /// </summary>
    public static readonly CVarDef<float> View3DFraming =
        CVarDef.Create("opendream.view3d_framing", 0.55f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// The 3D view draws a soft shadow on the ground under what stands up
    /// </summary>
    public static readonly CVarDef<bool> View3DShadows =
        CVarDef.Create("opendream.view3d_shadows", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// The 3D view covers what the player can't see with dark fog as high as its walls, and lays dark fill over floor
    /// that's only too dark to see, instead of leaving black holes in the ground
    /// </summary>
    public static readonly CVarDef<bool> View3DFog =
        CVarDef.Create("opendream.view3d_fog", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// The 3D view draws bare plating, and the pipes and cables on it, lower than finished floors. Which turfs those are is up
    /// to the game: see View3DRules.
    /// </summary>
    public static readonly CVarDef<bool> View3DUnderFloor =
        CVarDef.Create("opendream.view3d_under_floor", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// The 3D view draws water with waves, reflections and depth, instead of the game's sprites lying flat. Which turfs have
    /// water is up to the game: see View3DRules.
    /// </summary>
    public static readonly CVarDef<bool> View3DWater =
        CVarDef.Create("opendream.view3d_water", true, CVar.CLIENTONLY | CVar.ARCHIVE);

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
    * REPLAYS
    */

    /// <summary>
    /// Not BYOND behaviour: record every round while someone is connected, see <see cref="ReplayEmptyTimeout"/>.
    /// Replays go to the replays folder (replay.directory) in the server's data folder. RobustToolbox's
    /// replay_recording_start, replay_recording_stop and replay_recording_stats commands record by hand, and
    /// replay.max_compressed_size (in kB) stops a recording that grows past it.
    /// The client is in each replay, so players can open one with the SS14 launcher's "Run content bundle/replay" button.
    /// </summary>
    public static readonly CVarDef<bool> ReplayRecordRounds =
        CVarDef.Create("opendream.replay_record_rounds", false, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>
    /// How many seconds after the last player leaves the recording of a round stops. The next player to connect starts
    /// another one, so a round can have several replays. Negative records all of the round in one, players or not.
    /// </summary>
    public static readonly CVarDef<float> ReplayEmptyTimeout =
        CVarDef.Create("opendream.replay_empty_timeout", 120f, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>
    /// A replay for the client to play when it starts, from the replays folder (replay.directory) in its user data.
    /// Empty to start at the main menu.
    /// </summary>
    public static readonly CVarDef<string> ReplayFile =
        CVarDef.Create("opendream.replay_file", string.Empty, CVar.CLIENTONLY);

    /// <summary>
    /// The see_invisible of a replay's free camera. 99 shows everything but what vgstation13 never shows (100 and up).
    /// Following a player shows what they saw instead.
    /// </summary>
    public static readonly CVarDef<int> ReplaySeeInvisible =
        CVarDef.Create("opendream.replay_see_invisible", 99, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Whether a replay's free camera sees through walls (SEE_TURFS, SEE_MOBS and SEE_OBJS)
    /// </summary>
    public static readonly CVarDef<bool> ReplayXRay =
        CVarDef.Create("opendream.replay_xray", true, CVar.CLIENTONLY | CVar.ARCHIVE);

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
