using System;
using System.Collections.Generic;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager.Attributes;

namespace OpenDreamShared.Rendering;

/// <summary>
/// What the client's 3D view (opendream.view3d, not BYOND behaviour) has to be told about a game: which map atoms are
/// walls, doors, tables and so on, as their sprites don't say.
/// </summary>
/// <remarks>
/// A game sets these in a YAML file called <see cref="FileName"/> beside its .dme, under the names given here. The server
/// reads it and sends it to clients. The defaults are for any game without one: opaque atoms are boxes, other movables stand
/// up from OBJ_LAYER and lie flat below it, and nothing else is known.
/// </remarks>
[DataDefinition, Serializable, NetSerializable]
public sealed partial class View3DRules {
    public const string FileName = "view3d.yml";

    /// <summary>
    /// Movables on planes below this one lie flat on the ground (pipes, wires, blood) and the rest stand up. Plane 0 goes by
    /// layer instead: below OBJ_LAYER lies flat.
    /// </summary>
    [DataField("upright_plane")] public int UprightPlane;

    /// <summary>
    /// Movables on the upright plane below this layer lie flat too
    /// </summary>
    [DataField("upright_layer")] public float UprightLayer = 3; // OBJ_LAYER

    /// <summary>
    /// The lowest layer of windows on the upright plane. Things on that plane from this layer up hang on the window whose
    /// tile they're on, like on a wall. Null if nothing does.
    /// </summary>
    [DataField("window_layer")] public float? WindowLayer;

    /// <summary>
    /// How tall walls are, in tiles
    /// </summary>
    [DataField("wall_height")] public float WallHeight = 1.25f;

    /// <summary>
    /// How tall tables are, in tiles
    /// </summary>
    [DataField("table_height")] public float TableHeight = 0.45f;

    /// <summary>
    /// How many rows of pixels at the bottom of a table's sprite show its front: its edge and legs. They go on its sides.
    /// </summary>
    [DataField("table_front")] public int TableFront = 8;

    /// <summary>
    /// Turfs that are open space: the fog leaves them black, as in 2D, and the sides of walls facing them are lit like the
    /// wall, if they have no lighting of their own
    /// </summary>
    [DataField("open_turfs")] public List<AtomRule> OpenTurfs = new();

    /// <summary>
    /// The lowest plane of what's under a floor: the plane of bare plating. What's on the planes from this one up to below
    /// <see cref="FloorPlane"/> is under the floor.
    /// </summary>
    [DataField("under_floor_plane")] public int UnderFloorPlane = -1;

    /// <summary>
    /// The plane of finished floors, which cover what's under them
    /// </summary>
    [DataField("floor_plane")] public int FloorPlane;

    /// <summary>
    /// How far below a finished floor the pipes, cables and plating under it are, in tiles
    /// </summary>
    [DataField("under_floor_depth")] public float UnderFloorDepth = 0.25f;

    /// <summary>
    /// Turfs with no floor over what's under it, such as bare plating. They're drawn lower than other floors, with what lies
    /// on them. What stands on them stays as high as it is on a floor. A tile with part of a room on it (a wall, a window, a
    /// table, a conveyor belt) stays level.
    /// </summary>
    [DataField("bare_floors")] public List<AtomRule> BareFloors = new();

    /// <summary>
    /// Floors that show what's under them, such as catwalks and glass. That's drawn lower, and the floor and what lies on it
    /// aren't.
    /// </summary>
    [DataField("clear_floors")] public List<AtomRule> ClearFloors = new();

    /// <summary>
    /// Turfs with water, which is drawn with waves, reflections and depth. What stands on them stands in it.
    /// </summary>
    [DataField("water")] public List<AtomRule> Water = new();

    /// <summary>
    /// The turfs of <see cref="Water"/> where it's deeper
    /// </summary>
    [DataField("deep_water")] public List<AtomRule> DeepWater = new();

    /// <summary>
    /// The sprites the game draws the surface of water with, over what's in it: movables, overlays and vis_contents. They're left
    /// out, but the water has their color.
    /// </summary>
    [DataField("water_surfaces")] public List<AtomRule> WaterSurfaces = new();

    /// <summary>
    /// How far down those who stand in water go, in tiles
    /// </summary>
    [DataField("water_depth")] public float WaterDepth = 0.2f;

    /// <summary>
    /// How far down those who stand in deep water go, in tiles
    /// </summary>
    [DataField("deep_water_depth")] public float DeepWaterDepth = 0.45f;

    /// <summary>
    /// What's on a higher plane than this is above water rather than in it, such as ghosts
    /// </summary>
    [DataField("wade_plane")] public int WadePlane = int.MaxValue;

    /// <summary>
    /// Turfs drawn as walls though they're see-through
    /// </summary>
    [DataField("clear_walls")] public List<AtomRule> ClearWalls = new();

    /// <summary>
    /// See-through atoms drawn as boxes, like walls. One whose sprite only fills a strip along an edge of its tile is a thin
    /// panel on that edge instead. One on a wall's tile, or moved off its own by its pixel offset, hangs on the wall.
    /// </summary>
    [DataField("boxes")] public List<AtomRule> Boxes = new();

    /// <summary>
    /// Boxes that are doors. A door only shows its sprite on the two sides people go through. Its top and the other two sides
    /// show the edges of its sprite, carried across them, which would look like more doors otherwise.
    /// </summary>
    [DataField("doors")] public List<AtomRule> Doors = new();

    /// <summary>
    /// Atoms that are never boxes, even if they're opaque. Neither are opaque ones on a higher plane than
    /// <see cref="UprightPlane"/>, or bigger than a tile both ways: mechs and smoke.
    /// </summary>
    [DataField("cards")] public List<AtomRule> Cards = new();

    /// <summary>
    /// Atoms that lie on the ground, though their plane and layer say they'd stand up
    /// </summary>
    [DataField("flat")] public List<AtomRule> Flat = new();

    /// <summary>
    /// Standing atoms drawn as tables: low boxes with the top of their sprite on top and its front edge (see
    /// <see cref="TableFront"/>) on the sides. What's drawn above a table on its tile stands on it.
    /// </summary>
    [DataField("tables")] public List<AtomRule> Tables = new();

    /// <summary>
    /// See-through atoms that stand as a thin grating across the middle of their tile, towards the boxes and gratings beside
    /// it
    /// </summary>
    [DataField("gratings")] public List<AtomRule> Gratings = new();

    /// <summary>
    /// Atoms that hang across their tile like curtains. They run the way the curtains beside them do, else between the walls
    /// and windows beside them, whatever way they face.
    /// </summary>
    [DataField("curtains")] public List<AtomRule> Curtains = new();

    /// <summary>
    /// Atoms that stand along the edge of their tile that their dir is towards, as high as they're drawn
    /// </summary>
    [DataField("fences")] public List<AtomRule> Fences = new();

    /// <summary>
    /// Atoms lying flat that get depth as pipes: round, and about as high as they're wide. Not where a floor covers them.
    /// </summary>
    [DataField("pipes")] public List<AtomRule> Pipes = new();

    /// <summary>
    /// Atoms lying flat that get depth as the fittings on pipes: boxes with a flat top, and pipes where they're narrow
    /// </summary>
    [DataField("fittings")] public List<AtomRule> Fittings = new();

    /// <summary>
    /// Verbs that are turned with the camera, so a key moves the player the way it points on screen. Their first argument is
    /// a BYOND dir, and the second, if they have one, whether the key is pressed (not 0) or released (0). The .north, .south,
    /// .east and .west verbs, and others named for one of those directions (northface), are turned without being listed.
    /// Diagonals aren't: SS13 games make .northwest and the like hotkeys.
    /// </summary>
    [DataField("turn_verbs")] public List<string> TurnVerbs = new();

    /// <summary>
    /// Verbs that only the mob of a player in the lobby has, as they're typed. A lobby is shown in 2D even if the 3D view is
    /// on, as its title screen is a picture and not a place.
    /// </summary>
    [DataField("lobby_verbs")] public List<string> LobbyVerbs = new();

    /// <summary>
    /// The category the 3D view's own verbs are listed in: to turn it on and off, turn its camera and have the camera follow
    /// the way the player faces. Empty to leave them out.
    /// </summary>
    [DataField("verb_category")] public string VerbCategory = string.Empty;
}
