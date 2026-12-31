using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// What the 3D view has found on each tile this frame. <see cref="AtomClassifier"/> fills it in as atoms are collected,
/// turfs first.
/// </summary>
internal sealed class View3DTiles {
    /// <summary>
    /// The tiles with a box on them
    /// </summary>
    public readonly HashSet<Vector2i> Boxes = new();

    /// <summary>
    /// The tiles with a see-through box as high up as windows on them (<see cref="View3DRules.WindowLayer"/>)
    /// </summary>
    public readonly HashSet<Vector2i> Windows = new();

    /// <summary>
    /// The tiles with a grating on them
    /// </summary>
    public readonly HashSet<Vector2i> Gratings = new();

    /// <summary>
    /// The fences: their tile, and the edge of it they're on, as <see cref="View3DTurn.FacingOf"/>
    /// </summary>
    public readonly HashSet<(Vector2i Tile, int Facing)> FenceEdges = new();

    /// <summary>
    /// The tiles with something opaque on them that isn't a box: a closed curtain, a mech, smoke
    /// </summary>
    public readonly HashSet<Vector2i> OpaqueCards = new();

    /// <summary>
    /// The tiles with a door's box on them, and the door's sprite
    /// </summary>
    public readonly Dictionary<Vector2i, RendererMetaData> Doors = new();

    /// <summary>
    /// The tiles with an open door made from 3D textures on them, which isn't a box
    /// </summary>
    public readonly HashSet<Vector2i> Doorways = new();

    /// <summary>
    /// The tiles with a table on them, and the table's sprite
    /// </summary>
    public readonly Dictionary<Vector2i, RendererMetaData> Tables = new();

    /// <summary>
    /// The tiles with a model to lie on (a bed, an operating table), and the model's sprite
    /// </summary>
    public readonly Dictionary<Vector2i, RendererMetaData> Beds = new();

    /// <summary>
    /// The tiles with a wall cut in half along a diagonal, and the corner at its right angle
    /// </summary>
    public readonly Dictionary<Vector2i, AtomDirection> HalfWalls = new();

    /// <summary>
    /// The tiles with lighting of their own
    /// </summary>
    public readonly Dictionary<Vector2i, RendererMetaData> Lighting = new();

    /// <summary>
    /// The tiles under fog as high as a wall, which hides the sides of boxes next to it
    /// </summary>
    public readonly HashSet<Vector2i> HighFog = new();

    /// <summary>
    /// The tiles whose turf is opaque, of those drawn
    /// </summary>
    public readonly HashSet<Vector2i> WallTurfs = new();

    /// <summary>
    /// The plane of each turf drawn. One above a pipe's covers the pipe.
    /// </summary>
    public readonly Dictionary<Vector2i, int> TurfPlanes = new();

    /// <summary>
    /// The tiles with something on them that takes a floor at its usual height: a wall, a window, a table, a conveyor belt
    /// </summary>
    public readonly HashSet<Vector2i> Level = new();

    /// <summary>
    /// The tiles that show what's under the floor. <see cref="UnderFloor"/> says which those are.
    /// </summary>
    public readonly Dictionary<Vector2i, UnderFloor.Hole> Holes = new();

    /// <summary>
    /// The tiles filled by a window, a grating or anything else like a wall, which machines face away from. Not doors, or
    /// machines would turn as they open.
    /// </summary>
    public HashSet<Vector2i> Filled { get; private set; } = new();

    /// <summary>
    /// <see cref="Filled"/> in the last frame: all of it, whatever order things are collected in
    /// </summary>
    public HashSet<Vector2i> FilledLast { get; private set; } = new();

    /// <summary>
    /// The tiles with a model whose dir doesn't say which way it faces. Those that have been moved aren't in it, or a crate
    /// pulled past a machine would turn it.
    /// </summary>
    public HashSet<Vector2i> Machines { get; private set; } = new();

    /// <inheritdoc cref="Machines"/>
    public HashSet<Vector2i> MachinesLast { get; private set; } = new();

    /// <summary>
    /// The tiles with a curtain on them
    /// </summary>
    public HashSet<Vector2i> Curtains { get; private set; } = new();

    /// <inheritdoc cref="Curtains"/>
    public HashSet<Vector2i> CurtainsLast { get; private set; } = new();

    /// <summary>
    /// The lowest plane above the player's mob whose plane master multiplies onto what's below it (the lighting plane), or
    /// adds or subtracts if none multiplies. Map atoms on it or above lie on the ground as light.
    /// <see cref="int.MaxValue"/> if there's none.
    /// </summary>
    public int LightingPlane = int.MaxValue;

    /// <summary>
    /// How the lighting plane is blended with what's below it, if there's one: multiplied, added or subtracted
    /// </summary>
    public BlendMode LightingBlend = BlendMode.Multiply;

    /// <summary>
    /// What has no light on it shows in its own colors, instead of black: light is added, as with night vision goggles in
    /// vgstation13, or subtracted
    /// </summary>
    public bool ShowsUnlit => LightingBlend != BlendMode.Multiply;

    /// <summary>The tile the player's eye is on</summary>
    public Vector2i EyeTile { get; private set; }

    /// <summary>The tiles whose visibility is worked out, centred on <see cref="EyeTile"/></summary>
    public ViewRange Range { get; private set; }

    /// <summary>What's known about the tiles in <see cref="Range"/>, and one more on each side</summary>
    public ViewAlgorithm.Tile?[,]? Visibility;

    /// <summary>
    /// Starts another frame
    /// </summary>
    public void Begin(Vector2i eyeTile, ViewRange range) {
        EyeTile = eyeTile;
        Range = range;
        Boxes.Clear();
        Windows.Clear();
        Gratings.Clear();
        FenceEdges.Clear();
        OpaqueCards.Clear();
        Doors.Clear();
        Doorways.Clear();
        Tables.Clear();
        Beds.Clear();
        HalfWalls.Clear();
        Lighting.Clear();
        HighFog.Clear();
        WallTurfs.Clear();
        TurfPlanes.Clear();
        Level.Clear();
        Holes.Clear();
        (Filled, FilledLast) = (FilledLast, Filled);
        Filled.Clear();
        (Machines, MachinesLast) = (MachinesLast, Machines);
        Machines.Clear();
        (Curtains, CurtainsLast) = (CurtainsLast, Curtains);
        Curtains.Clear();
    }

    /// <summary>
    /// Forgets the last frame too, as when the 3D view is turned off
    /// </summary>
    public void Clear() {
        Begin(default, default);
        Begin(default, default);
    }

    /// <summary>
    /// What's known about a tile, if it's in range of the camera and on the map
    /// </summary>
    public ViewAlgorithm.Tile? Find(Vector2i tile) {
        if (Visibility == null)
            return null;

        var index = tile - EyeTile + Range.Center + Vector2i.One;
        if (index.X < 0 || index.Y < 0 || index.X >= Visibility.GetLength(0) || index.Y >= Visibility.GetLength(1))
            return null;

        return Visibility[index.X, index.Y];
    }

    public bool IsOpaque(Vector2i tile) {
        return Find(tile)?.Opaque ?? false;
    }

    /// <summary>
    /// Whether a tile's turf is opaque, drawn this frame or not
    /// </summary>
    public bool IsWall(Vector2i tile) {
        return Find(tile)?.OpaqueTurf ?? false;
    }

    /// <summary>
    /// Whether a tile is filled by something opaque, rather than only having a closed curtain across it, or a mech on it
    /// </summary>
    public bool IsSolid(Vector2i tile) {
        return Find(tile) is { } info &&
               (info.OpaqueTurf || (info.Opaque && (Boxes.Contains(tile) || !OpaqueCards.Contains(tile))));
    }

    /// <summary>
    /// Whether a tile's floor is drawn over an atom, and hides it
    /// </summary>
    public bool IsCovered(RendererMetaData atom, Vector2i tile) {
        return TurfPlanes.TryGetValue(tile, out var plane) && plane > atom.Plane && !Holes.ContainsKey(tile);
    }

    /// <summary>
    /// Whether there's a table on a tile, other than the flap of a counter
    /// </summary>
    public bool IsTable(Vector2i tile) {
        return Tables.TryGetValue(tile, out var table) && table.View3D.Box == View3DBox.Table;
    }

    /// <summary>
    /// Whether there's a box or a grating on a tile: what a card hangs on, and what a grille joins up with
    /// </summary>
    public bool HasBoxOrGrating(Vector2i tile) {
        return Boxes.Contains(tile) || Gratings.Contains(tile);
    }

    /// <summary>
    /// Whether the curtain on a tile runs from north to south, between what's on the other two sides of it
    /// </summary>
    public bool CurtainRunsNorthSouth(Vector2i tile) {
        return SpriteJoins.RunsNorthSouth(tile, CurtainsLast.Contains, beside => IsWall(beside) || FilledLast.Contains(beside));
    }

    /// <summary>
    /// Whether people go through a door from north to south, rather than from east to west: it stands between what's on
    /// the other two sides of it
    /// </summary>
    public bool PassesNorthSouth(Vector2i tile) {
        return BarrierAt(1, 0) + BarrierAt(-1, 0) >= BarrierAt(0, 1) + BarrierAt(0, -1);

        int BarrierAt(int x, int y) {
            var step = new Vector2i(x, y);
            var beside = tile + step;

            // Other doors count the least, as there may be one after another. A row of them stands between what's at its ends.
            var row = 0;
            while (row < Range.Width && (Doors.ContainsKey(beside) || Doorways.Contains(beside))) {
                beside += step;
                row++;
            }

            var end = IsWall(beside) ? 3 : Filled.Contains(beside) ? 2 : row == 0 && Boxes.Contains(beside) ? 1 : 0;
            return row > 0 ? end + 1 : end;
        }
    }
}
