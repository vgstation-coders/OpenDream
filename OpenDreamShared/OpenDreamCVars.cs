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
    /// Otherwise each tile's light is drawn smoothed into the next, which looks like the light worked out per tile in BYOND
    /// games and costs the graphics card next to nothing. Either way it's the light that opendream_lumcount() gives DM code.
    /// Switched with the ".light-shadows on|off" client command.
    /// </summary>
    public static readonly CVarDef<bool> LightShadows =
        CVarDef.Create("opendream.light_shadows", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// How big the lights made with opendream_light() are, in tiles from their middle. Bigger lights have softer shadows.
    /// Only moves light around within a tile, so it's left to each player.
    /// </summary>
    public static readonly CVarDef<float> LightSoftness =
        CVarDef.Create("opendream.light_softness", 0.3f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// How much of the light made with opendream_light() bounces off floors and walls, from 0 to 1. Set by the server, as it
    /// changes how bright tiles are for DM code (opendream_lumcount()) too.
    /// </summary>
    public static readonly CVarDef<float> LightBounce =
        CVarDef.Create("opendream.light_bounce", 0.6f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>
    /// Not BYOND behaviour: draw the map through a tilted perspective camera. Opaque atoms (walls, closed doors) become
    /// boxes, objects and mobs stand up as cards facing the camera, and everything else lies on the ground.
    /// Toggled with the "view3d" console command or the ".view3d on|off" client command, which also turns the camera
    /// (".view3d cw|ccw|follow"), or with the verbs in opendream.view3d_verb_category. A lobby still shows in 2D
    /// (opendream.view3d_lobby_verbs).
    /// </summary>
    public static readonly CVarDef<bool> View3D =
        CVarDef.Create("opendream.view3d", false, CVar.CLIENTONLY);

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
    /// How tall the 3D view's walls are, in tiles
    /// </summary>
    public static readonly CVarDef<float> View3DWallHeight =
        CVarDef.Create("opendream.view3d_wall_height", 1.25f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Which way the 3D view's camera looks: 0 north, 1 east, 2 south, 3 west. Turned with ".view3d cw|ccw" or the
    /// [ and ] keys.
    /// </summary>
    public static readonly CVarDef<int> View3DHeading =
        CVarDef.Create("opendream.view3d_heading", 0, CVar.CLIENTONLY);

    /// <summary>
    /// The 3D view's camera turns to look the way the player's mob faces
    /// </summary>
    public static readonly CVarDef<bool> View3DFollow =
        CVarDef.Create("opendream.view3d_follow", false, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Which see-through atoms the 3D view draws as boxes, like walls, separated by commas. "plane:layer" matches an
    /// atom's plane and layer, "plane:lowest-highest" its plane and a range of layers, "!name" leaves out atoms with that in
    /// their name, and anything else is looked for in their name. With ":state" after it, only those with that in their
    /// icon state, and with ":!state" those without it. One whose sprite only fills a strip along an edge of its tile is a
    /// thin panel on that edge instead. One on a wall's tile, or moved off its own by its pixel offset, hangs on the wall.
    /// The default suits vgstation13: open doors and vending machines (4:1), side windows (4:5), full windows (4:6), closed
    /// doors (4:11), closed firedoors (10:5), girders, inflatable walls and shuttle windows.
    /// </summary>
    public static readonly CVarDef<string> View3DBoxes =
        CVarDef.Create("opendream.view3d_boxes", "4:1,4:5,4:6,4:11,10:5:door,girder,inflatable:!folded,shuttle window,!crate weigher", CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Which see-through atoms the 3D view stands up as a thin grating across the middle of their tile, towards the boxes
    /// and gratings beside it, in the same form as opendream.view3d_boxes. The default suits vgstation13: grilles.
    /// </summary>
    public static readonly CVarDef<string> View3DGratings =
        CVarDef.Create("opendream.view3d_gratings", "grille,airshield", CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Which atoms the 3D view hangs across their tile like curtains, in the same form as opendream.view3d_boxes. They run
    /// the way the curtains beside them do, else between the walls and windows beside them, whatever way they face. The
    /// default suits vgstation13.
    /// </summary>
    public static readonly CVarDef<string> View3DCurtains =
        CVarDef.Create("opendream.view3d_curtains", "curtain,plastic flaps", CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Which atoms the 3D view stands along the edge of their tile that their dir is towards, as high as they're drawn, in
    /// the same form as opendream.view3d_boxes. The default suits vgstation13.
    /// </summary>
    public static readonly CVarDef<string> View3DFences =
        CVarDef.Create("opendream.view3d_fences", "fence,railing", CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Which atoms the 3D view never draws as boxes, even if they're opaque, in the same form as opendream.view3d_boxes.
    /// Neither are opaque ones on a higher plane than opendream.view3d_upright_plane, or bigger than a tile both ways: mechs
    /// and smoke. The default suits vgstation13.
    /// </summary>
    public static readonly CVarDef<string> View3DCards =
        CVarDef.Create("opendream.view3d_cards", "explosive particles,black hole", CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Which atoms lie on the ground in the 3D view, though their plane and layer say they'd stand up, in the same form as
    /// opendream.view3d_boxes. The default suits vgstation13.
    /// </summary>
    public static readonly CVarDef<string> View3DFlat =
        CVarDef.Create("opendream.view3d_flat", "telepad,paint light", CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Which turfs the 3D view draws as walls though they're see-through, in the same form as opendream.view3d_boxes. The
    /// default suits vgstation13.
    /// </summary>
    public static readonly CVarDef<string> View3DClearWalls =
        CVarDef.Create("opendream.view3d_clear_walls", "wall,window", CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// The lowest layer of windows on the 3D view's upright plane. Things on that plane from this layer up hang on the
    /// window whose tile they're on, like on a wall. 5 is vgstation13's SIDE_WINDOW_LAYER: signs and status displays are
    /// above it, but items and open doors are below it, and mobs are on other planes.
    /// </summary>
    public static readonly CVarDef<float> View3DWindowLayer =
        CVarDef.Create("opendream.view3d_window_layer", 5f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Which of the 3D view's boxes are doors, in the same form as opendream.view3d_boxes. A door only shows its sprite on
    /// the two sides people go through. Its top and the other two sides show the edges of its sprite, carried across them,
    /// which would look like more doors otherwise. The default suits vgstation13: closed doors (4:11), closed blast doors
    /// and shutters (4:12), closed firedoors (10:5), open doors (4:1, with vending machines) and unfinished airlocks.
    /// </summary>
    public static readonly CVarDef<string> View3DDoors =
        CVarDef.Create("opendream.view3d_doors", "4:11,4:12,10:5:door,4:1:door,airlock assembly,!barricade", CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Which standing atoms the 3D view draws as tables, in the same form as opendream.view3d_boxes: low boxes with the
    /// top of their sprite on top and its front edge (see <see cref="View3DTableFront"/>) on the sides. What's drawn above a
    /// table on its tile stands on it. The default suits vgstation13's TABLE_LAYER, except racks and shelves, which are
    /// open.
    /// </summary>
    public static readonly CVarDef<string> View3DTables =
        CVarDef.Create("opendream.view3d_tables", "4:0.5,!rack,!shelf", CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Which atoms lying flat the 3D view gives depth as pipes, in the same form as opendream.view3d_boxes: round, and about
    /// as high as they're wide. Not where a floor covers them. The default suits vgstation13: disposal pipes, atmospherics
    /// pipes and cables.
    /// </summary>
    public static readonly CVarDef<string> View3DPipes =
        CVarDef.Create("opendream.view3d_pipes", "-3:3,-3:5-6,1:9.9-10.1", CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Which atoms lying flat the 3D view gives depth as the fittings on pipes, in the same form as opendream.view3d_boxes:
    /// boxes with a flat top, and pipes where they're narrow. The default suits vgstation13: cable terminals, and exposed
    /// valves, pumps, filters and connectors.
    /// </summary>
    public static readonly CVarDef<string> View3DFittings =
        CVarDef.Create("opendream.view3d_fittings", "-3:8,1:10.9-13.1", CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// How tall the 3D view's tables are, in tiles
    /// </summary>
    public static readonly CVarDef<float> View3DTableHeight =
        CVarDef.Create("opendream.view3d_table_height", 0.45f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// How many rows of pixels at the bottom of a table's sprite show its front: its edge and legs. They go on its sides
    /// in the 3D view.
    /// </summary>
    public static readonly CVarDef<int> View3DTableFront =
        CVarDef.Create("opendream.view3d_table_front", 8, CVar.CLIENTONLY | CVar.ARCHIVE);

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
    /// Turfs that are open space to the 3D view, separated by commas: its fog leaves them black, as in 2D, and the sides of
    /// walls facing them are lit like the wall, if they have no lighting of their own. Each is looked for in turfs' names.
    /// The default is vgstation13's space.
    /// </summary>
    public static readonly CVarDef<string> View3DOpenTurfs =
        CVarDef.Create("opendream.view3d_open_turfs", "space", CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// In the 3D view, movables on planes below this one lie flat on the ground (pipes, wires, blood) and the rest stand
    /// up. 4 is vgstation13's OBJ_PLANE. Plane 0 goes by layer instead: below OBJ_LAYER lies flat.
    /// </summary>
    public static readonly CVarDef<int> View3DUprightPlane =
        CVarDef.Create("opendream.view3d_upright_plane", 4, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// In the 3D view, movables on the upright plane below this layer lie flat too. 0.5 is vgstation13's TABLE_LAYER:
    /// what's lower belongs on the floor, such as conveyor belts, open firelocks, open blast doors and spider webs.
    /// </summary>
    public static readonly CVarDef<float> View3DUprightLayer =
        CVarDef.Create("opendream.view3d_upright_layer", 0.5f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// The category the 3D view's own verbs are listed in: to turn it on and off, turn its camera and have the camera follow
    /// the way the player faces. Empty to leave them out.
    /// </summary>
    public static readonly CVarDef<string> View3DVerbCategory =
        CVarDef.Create("opendream.view3d_verb_category", "OOC", CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Verbs that only the mob of a player in the lobby has, as they're typed, separated by commas. A lobby is shown in 2D
    /// even if the 3D view is on, as its title screen is a picture and not a place. The default suits vgstation13.
    /// </summary>
    public static readonly CVarDef<string> View3DLobbyVerbs =
        CVarDef.Create("opendream.view3d_lobby_verbs", "new-player-panel", CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Verbs the 3D view turns with its camera, so a key moves the player the way it points on screen, separated by
    /// commas. Their first argument is a BYOND dir, and the second, if they have one, whether the key is pressed (not 0)
    /// or released (0). vgstation13 moves with MoveKey. The .north, .south, .east and .west verbs, and others named for
    /// one of those directions (northface), are turned without being listed. Diagonals aren't: SS13 games make
    /// .northwest and the like hotkeys.
    /// </summary>
    public static readonly CVarDef<string> View3DTurnVerbs =
        CVarDef.Create("opendream.view3d_turn_verbs", "MoveKey", CVar.CLIENTONLY | CVar.ARCHIVE);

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
    /// Not BYOND behaviour: record every round as a replay, from when the world starts until the server shuts down.
    /// Replays go to the replays folder (replay.directory) in the server's data folder. RobustToolbox's
    /// replay_recording_start, replay_recording_stop and replay_recording_stats commands record by hand, and
    /// replay.max_compressed_size (in kB) stops a recording that grows past it.
    /// </summary>
    public static readonly CVarDef<bool> ReplayRecordRounds =
        CVarDef.Create("opendream.replay_record_rounds", false, CVar.SERVERONLY | CVar.ARCHIVE);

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
