using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;
using OpenDreamShared.Dream;

namespace OpenDreamRuntime.Map;

/// <summary>
/// Pixel bounding boxes of atoms on the map, for bounds(), obounds() and /atom/movable.locs, and the tiles they cover,
/// for turf contents and movement.
/// There is no pixel movement, but step_x/step_y and the bound_* vars still shape the box.
/// </summary>
public static class DreamBounds {
    /// <summary>A block of tiles, up to and including its maximum</summary>
    public readonly record struct TileBlock(int MinX, int MinY, int MaxX, int MaxY) {
        public bool Contains(int x, int y) => x >= MinX && x <= MaxX && y >= MinY && y <= MaxY;

        public bool Overlaps(in TileBlock other) =>
            MinX <= other.MaxX && other.MinX <= MaxX && MinY <= other.MaxY && other.MinY <= MaxY;

        public TileBlock Offset(int x, int y) => new(MinX + x, MinY + y, MaxX + x, MaxY + y);
    }

    /// <summary>A box in map pixels; the bottom-left pixel of the map is (0, 0)</summary>
    public readonly record struct Box(int Left, int Bottom, int Width, int Height, int Z) {
        public int Right => Left + Width;
        public int Top => Bottom + Height;

        // Boxes that only share an edge don't overlap
        public bool Overlaps(in Box other) =>
            Z == other.Z && Left < other.Right && other.Left < Right && Bottom < other.Top && other.Bottom < Top;

        public Box Expand(int left, int bottom, int extraWidth, int extraHeight) =>
            new(Left + left, Bottom + bottom, Width + extraWidth, Height + extraHeight, Z);
    }

    /// <summary>The box of a turf, or of a movable standing on one. Anything else isn't on the map.</summary>
    public static bool TryGetBox(DreamObjectAtom atom, int iconSize, out Box box) {
        switch (atom) {
            case DreamObjectTurf turf:
                box = new((turf.X - 1) * iconSize, (turf.Y - 1) * iconSize, iconSize, iconSize, turf.Z);
                return true;
            case DreamObjectMovable { Loc: DreamObjectTurf turf } movable:
                var bounds = movable.CustomBounds ?? new Box(0, 0, iconSize, iconSize, 0);

                box = bounds with {
                    Left = bounds.Left + (turf.X - 1) * iconSize,
                    Bottom = bounds.Bottom + (turf.Y - 1) * iconSize,
                    Z = turf.Z
                };
                return true;
            default:
                box = default;
                return false;
        }
    }

    /// <summary>
    /// The box step_x, step_y and the bound_* vars give a movable, from the bottom left of its loc.
    /// Null when that's exactly one tile, as it is for nearly everything.
    /// </summary>
    public static Box? ReadCustomBounds(DreamObjectMovable movable, int iconSize) {
        var box = new Box(GetPixels(movable, "step_x", 0) + GetPixels(movable, "bound_x", 0),
            GetPixels(movable, "step_y", 0) + GetPixels(movable, "bound_y", 0),
            GetPixels(movable, "bound_width", iconSize),
            GetPixels(movable, "bound_height", iconSize),
            0);

        return box == new Box(0, 0, iconSize, iconSize, 0) ? null : box;
    }

    /// <summary>
    /// The tiles a box from <see cref="ReadCustomBounds"/> covers, relative to the movable's loc.
    /// Null when it covers its loc and nothing else.
    /// </summary>
    public static TileBlock? GetReach(Box? customBounds, int iconSize) {
        if (customBounds is not { Width: > 0, Height: > 0 } box)
            return null;

        var reach = new TileBlock(FloorDiv(box.Left, iconSize), FloorDiv(box.Bottom, iconSize),
            FloorDiv(box.Right - 1, iconSize), FloorDiv(box.Top - 1, iconSize));
        return reach == default ? null : reach;
    }

    /// <summary>The tiles a movable covers when its loc is this turf. They can be past the edges of the map.</summary>
    public static TileBlock GetTilesAt(DreamObjectMovable movable, DreamObjectTurf loc) {
        return (movable.Reach ?? default).Offset(loc.X, loc.Y);
    }

    /// <summary>The part of the map in view around an eye. It can reach past the edges of the map.</summary>
    public static Box GetViewBox(ViewRange view, (int X, int Y, int Z) eye, int iconSize) {
        return new((eye.X - 1 - view.CenterX) * iconSize, (eye.Y - 1 - view.CenterY) * iconSize,
            view.Width * iconSize, view.Height * iconSize, eye.Z);
    }

    /// <summary>The turfs a box covers, row by row from the bottom left</summary>
    public static IEnumerable<DreamObjectTurf> GetTurfs(IDreamMapManager mapManager, int iconSize, Box box) {
        if (box.Width <= 0 || box.Height <= 0)
            return [];

        return GetTurfs(mapManager, new TileBlock(FloorDiv(box.Left, iconSize) + 1, FloorDiv(box.Bottom, iconSize) + 1,
            FloorDiv(box.Right - 1, iconSize) + 1, FloorDiv(box.Top - 1, iconSize) + 1), box.Z);
    }

    /// <summary>The turfs in a block of tiles, row by row from the bottom left</summary>
    public static IEnumerable<DreamObjectTurf> GetTurfs(IDreamMapManager mapManager, TileBlock tiles, int z) {
        int minX = Math.Max(1, tiles.MinX);
        int maxX = Math.Min(mapManager.Size.X, tiles.MaxX);
        int maxY = Math.Min(mapManager.Size.Y, tiles.MaxY);

        for (int y = Math.Max(1, tiles.MinY); y <= maxY; y++) {
            for (int x = minX; x <= maxX; x++) {
                if (mapManager.TryGetTurfAt((x, y), z, out var turf))
                    yield return turf;
            }
        }
    }

    /// <summary>
    /// Everything on the map overlapping a box, like BYOND's bounds(): each covered turf row by row,
    /// followed by the movables on it that overlap the box.
    /// </summary>
    public static DantomList GetOverlapping(DreamObjectTree objectTree, IDreamMapManager mapManager, int iconSize, Box box, DreamObjectAtom? exclude) {
        var list = objectTree.CreateList();
        HashSet<DreamObjectMovable>? addedMultiTile = null;

        void AddMovables(List<DreamObjectMovable> movables) {
            foreach (var movable in movables) {
                if (movable == exclude)
                    continue;
                if (!TryGetBox(movable, iconSize, out var movableBox) || !movableBox.Overlaps(box))
                    continue;
                if (movable.Reach != null && !(addedMultiTile ??= new()).Add(movable)) // Listed with another turf it covers
                    continue;

                list.Add(new DreamValue(movable));
            }
        }

        foreach (var turf in GetTurfs(mapManager, iconSize, box)) {
            if (turf != exclude)
                list.Add(new DreamValue(turf));

            AddMovables(turf.Cell.Movables);
            if (turf.Cell.Reaching != null)
                AddMovables(turf.Cell.Reaching);
        }

        return list;
    }

    /// <summary>
    /// What Move() has to call for a move that involves a movable covering more than its own turf: the mover itself, or
    /// something where it is or where it goes. Null when none does, and only the two locs and what's on them matter.
    /// </summary>
    /// <returns>
    /// Four lists: the turfs the mover would leave, the turfs it would enter, and the areas of each that it would leave
    /// and enter. Anything else it can be in, such as an obj, is in place of the turfs. The second one is null if the
    /// mover can't go there because of the edge of the map.
    /// </returns>
    public static DantomList? PlanMultiTileMove(DreamObjectTree objectTree, IDreamMapManager mapManager, DreamObjectMovable mover, DreamObjectAtom newLoc) {
        var oldLoc = mover.Loc;
        if (mover.Reach == null &&
            oldLoc is not DreamObjectTurf { Cell.HasMultiTile: true } &&
            newLoc is not DreamObjectTurf { Cell.HasMultiTile: true })
            return null;

        DreamValue ListNewlyCovered(DreamObjectAtom? from, DreamObjectAtom? to) {
            var list = objectTree.CreateList();

            if (to is DreamObjectTurf toTurf) {
                var fromTurf = from as DreamObjectTurf;
                var fromTiles = fromTurf != null ? GetTilesAt(mover, fromTurf) : default;

                foreach (var turf in GetTurfs(mapManager, GetTilesAt(mover, toTurf), toTurf.Z)) {
                    if (fromTurf?.Z != turf.Z || !fromTiles.Contains(turf.X, turf.Y))
                        list.Add(new DreamValue(turf));
                }
            } else if (to != null) {
                list.Add(new DreamValue(to));
            }

            return new DreamValue(list);
        }

        DreamValue ListNewAreas(DreamObjectAtom? from, DreamObjectAtom? to) {
            var list = objectTree.CreateList();
            if (to is not DreamObjectTurf toTurf)
                return new DreamValue(list);

            DreamObjectArea? lastArea = null;
            foreach (var turf in GetTurfs(mapManager, GetTilesAt(mover, toTurf), toTurf.Z)) {
                var area = turf.Cell.Area;
                if (area == lastArea)
                    continue;

                lastArea = area;
                if (!IsInArea(from, area) && !list.ContainsKey(new DreamValue(area)))
                    list.Add(new DreamValue(area));
            }

            return new DreamValue(list);
        }

        bool IsInArea(DreamObjectAtom? loc, DreamObjectArea area) {
            if (loc is not DreamObjectTurf locTurf)
                return false;

            foreach (var turf in GetTurfs(mapManager, GetTilesAt(mover, locTurf), locTurf.Z)) {
                if (turf.Cell.Area == area)
                    return true;
            }

            return false;
        }

        var plan = objectTree.CreateList(4);
        void AddToPlan(DreamValue value) {
            plan.Add(value);
            value.Dispose();
        }

        AddToPlan(ListNewlyCovered(newLoc, oldLoc));
        AddToPlan(StaysOnMap(mapManager, mover, oldLoc, newLoc) ? ListNewlyCovered(oldLoc, newLoc) : DreamValue.Null);
        AddToPlan(ListNewAreas(newLoc, oldLoc));
        AddToPlan(ListNewAreas(oldLoc, newLoc));
        return plan;
    }

    /// <summary>
    /// Like BYOND, a step doesn't take bounds (further) past an edge of the map, though something that's already past one
    /// can slide along it, and anything further than a step has to end up entirely on the map
    /// </summary>
    private static bool StaysOnMap(IDreamMapManager mapManager, DreamObjectMovable mover, DreamObjectAtom? from, DreamObjectAtom to) {
        if (mover.Reach == null || to is not DreamObjectTurf toTurf)
            return true;

        var tiles = GetTilesAt(mover, toTurf);
        int stepX = 0, stepY = 0;
        var isStep = false;
        if (from is DreamObjectTurf fromTurf && fromTurf.Z == toTurf.Z) {
            stepX = toTurf.X - fromTurf.X;
            stepY = toTurf.Y - fromTurf.Y;
            isStep = Math.Abs(stepX) <= 1 && Math.Abs(stepY) <= 1;
        }

        return (tiles.MinX >= 1 || (isStep && stepX >= 0)) &&
               (tiles.MinY >= 1 || (isStep && stepY >= 0)) &&
               (tiles.MaxX <= mapManager.Size.X || (isStep && stepX <= 0)) &&
               (tiles.MaxY <= mapManager.Size.Y || (isStep && stepY <= 0));
    }

    /// <summary>The movables that a mover would touch with its loc at "to", but not at "from"</summary>
    /// <param name="exceptSingleTile">Leaves out those that cover exactly one turf</param>
    public static DantomList GetNewlyTouched(DreamObjectTree objectTree, IDreamMapManager mapManager, DreamObjectMovable mover, DreamObjectAtom? from, DreamObjectAtom? to, bool exceptSingleTile) {
        var list = objectTree.CreateList();
        if (to is not DreamObjectTurf toTurf) // Things inside something don't touch each other
            return list;

        TileBlock? fromTiles = from is DreamObjectTurf fromTurf && fromTurf.Z == toTurf.Z ? GetTilesAt(mover, fromTurf) : null;

        foreach (var turf in GetTurfs(mapManager, GetTilesAt(mover, toTurf), toTurf.Z)) {
            if (fromTiles?.Contains(turf.X, turf.Y) is true)
                continue;

            foreach (var movable in turf.Cell.Movables) {
                if (movable.Reach == null) {
                    if (!exceptSingleTile && movable != mover)
                        list.Add(new DreamValue(movable));
                } else if (movable.Reach.Value.Contains(0, 0)) {
                    AddMultiTile(movable);
                }
            }

            if (turf.Cell.Reaching != null) {
                foreach (var movable in turf.Cell.Reaching)
                    AddMultiTile(movable);
            }
        }

        return list;

        void AddMultiTile(DreamObjectMovable movable) {
            if (movable == mover || movable.Loc is not DreamObjectTurf loc)
                return;
            if (fromTiles != null && GetTilesAt(movable, loc).Overlaps(fromTiles.Value)) // It's touched already
                return;

            var value = new DreamValue(movable);
            if (!list.ContainsKey(value)) // It can cover several of the turfs
                list.Add(value);
        }
    }

    private static int GetPixels(DreamObject obj, string varName, int defaultValue) {
        if (!obj.TryGetVariable(varName, out var value))
            return defaultValue;

        using (value) {
            return value.TryGetValueAsFloat(out var pixels) ? (int)pixels : defaultValue;
        }
    }

    private static int FloorDiv(int a, int b) => (int)Math.Floor(a / (double)b);
}
