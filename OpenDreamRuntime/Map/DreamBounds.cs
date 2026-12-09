using OpenDreamRuntime.Objects;
using OpenDreamRuntime.Objects.Types;

namespace OpenDreamRuntime.Map;

/// <summary>
/// Pixel bounding boxes of atoms on the map, for bounds(), obounds() and /atom/movable.locs.
/// There is no pixel movement, but step_x/step_y and the bound_* vars still shape the box.
/// </summary>
public static class DreamBounds {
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
                box = new((turf.X - 1) * iconSize + GetPixels(movable, "step_x", 0) + GetPixels(movable, "bound_x", 0),
                    (turf.Y - 1) * iconSize + GetPixels(movable, "step_y", 0) + GetPixels(movable, "bound_y", 0),
                    GetPixels(movable, "bound_width", iconSize),
                    GetPixels(movable, "bound_height", iconSize),
                    turf.Z);
                return true;
            default:
                box = default;
                return false;
        }
    }

    /// <summary>The turfs a box covers, row by row from the bottom left</summary>
    public static IEnumerable<DreamObjectTurf> GetTurfs(IDreamMapManager mapManager, int iconSize, Box box, int margin = 0) {
        if (box.Width <= 0 || box.Height <= 0)
            yield break;

        int minX = Math.Max(1, FloorDiv(box.Left, iconSize) + 1 - margin);
        int maxX = Math.Min(mapManager.Size.X, FloorDiv(box.Right - 1, iconSize) + 1 + margin);
        int minY = Math.Max(1, FloorDiv(box.Bottom, iconSize) + 1 - margin);
        int maxY = Math.Min(mapManager.Size.Y, FloorDiv(box.Top - 1, iconSize) + 1 + margin);

        for (int y = minY; y <= maxY; y++) {
            for (int x = minX; x <= maxX; x++) {
                if (mapManager.TryGetTurfAt((x, y), box.Z, out var turf))
                    yield return turf;
            }
        }
    }

    /// <summary>
    /// Everything on the map overlapping a box, like BYOND's bounds(): each covered turf row by row,
    /// followed by the movables on it that overlap the box.
    /// </summary>
    public static DreamList GetOverlapping(DreamObjectTree objectTree, IDreamMapManager mapManager, int iconSize, Box box, DreamObjectAtom? exclude) {
        var list = objectTree.CreateList();
        var added = new HashSet<DreamObjectMovable>();

        void AddMovables(DreamObjectTurf turf) {
            foreach (var movable in turf.Cell.Movables) {
                if (movable == exclude || added.Contains(movable))
                    continue;
                if (!TryGetBox(movable, iconSize, out var movableBox) || !movableBox.Overlaps(box))
                    continue;

                added.Add(movable);
                list.Add(new DreamValue(movable));
            }
        }

        var covered = new HashSet<DreamObjectTurf>();
        foreach (var turf in GetTurfs(mapManager, iconSize, box)) {
            covered.Add(turf);
            if (turf != exclude)
                list.Add(new DreamValue(turf));

            AddMovables(turf);
        }

        // Movables wider than a tile can reach into the box from a neighbouring turf
        foreach (var turf in GetTurfs(mapManager, iconSize, box, margin: 1)) {
            if (!covered.Contains(turf))
                AddMovables(turf);
        }

        return list;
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
