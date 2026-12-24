using OpenDreamShared.Dream;
using OpenDreamShared.Rendering;

namespace OpenDreamClient.Rendering.View3D;

/// <summary>
/// Finds the tiles that show what's under the floor (<see cref="View3DRules.BareFloors"/> and
/// <see cref="View3DRules.ClearFloors"/>), and lowers what's down there. What stands on those tiles stays at the height of
/// the floor.
/// </summary>
internal sealed class UnderFloor(View3DCamera camera, ClientView3DRulesManager rules, View3DSettings settings, View3DTiles tiles,
    TurfMatcher bareFloors, TurfMatcher clearFloors) {
    /// <summary>
    /// A tile that shows what's under the floor
    /// </summary>
    /// <param name="Corner">Its bottom-left corner, in map coordinates</param>
    /// <param name="IsClear">There's a floor that can be seen through, rather than none</param>
    /// <param name="Closed">Its sides where the hole ends, as the next tile's floor is level</param>
    /// <param name="Unseen">Its sides where the hole goes on under a tile that isn't drawn</param>
    public readonly record struct Hole(Vector2 Corner, bool IsClear, AtomDirection Closed = AtomDirection.None,
        AtomDirection Unseen = AtomDirection.None);

    private readonly List<Vector2i> _holeTiles = new();

    private bool IsOn => settings.UnderFloor && rules.Current.UnderFloorDepth > 0;

    /// <summary>
    /// Notes a turf that's drawn, if it's one of those that show what's under the floor
    /// </summary>
    /// <param name="tile">Its tile</param>
    /// <param name="corner">The tile's bottom-left corner, in map coordinates</param>
    public void NoteTurf(Vector2i tile, Vector2 corner) {
        if (IsOn && IsOpenFloor(tile, out var isClear))
            tiles.Holes[tile] = new Hole(corner, isClear);
    }

    /// <summary>
    /// Works out which of the turfs noted are holes, once every atom is known, and which sides the holes end at
    /// </summary>
    public void FindHoles() {
        foreach (var level in tiles.Level)
            tiles.Holes.Remove(level);

        _holeTiles.Clear();
        _holeTiles.AddRange(tiles.Holes.Keys);
        foreach (var tile in _holeTiles) {
            AtomDirection closed = AtomDirection.None, unseen = AtomDirection.None;
            foreach (var step in BoxSides.Steps) {
                var beside = tile + step;
                if (tiles.Holes.ContainsKey(beside))
                    continue;

                // A side by a tile that isn't drawn would go away as soon as that tile is seen
                if (!tiles.TurfPlanes.ContainsKey(beside) && IsOpenFloor(beside, out _))
                    unseen |= View3DTurn.DirectionOf(step);
                else
                    closed |= View3DTurn.DirectionOf(step);
            }

            tiles.Holes[tile] = tiles.Holes[tile] with { Closed = closed, Unseen = unseen };
        }
    }

    /// <summary>
    /// Puts a sprite that lies on the ground under the floor, if that's where it is
    /// </summary>
    public void Lower(RendererMetaData sprite) {
        var placed = sprite.View3D;
        if (placed.Kind is not (View3DKind.Flat or View3DKind.Relief) || !tiles.Holes.TryGetValue(placed.AtomTile, out var hole))
            return;

        // Pipes above the floor go straight on over the hole. Whoever lies there is as high up as those who stand.
        var top = hole.IsClear || placed.Kind == View3DKind.Relief ? rules.Current.FloorPlane : Math.Max(1, rules.Current.UprightPlane);
        if (sprite.Plane >= rules.Current.UnderFloorPlane && sprite.Plane < top)
            placed.Lift = -MathF.Round(rules.Current.UnderFloorDepth * camera.IconSize) / camera.IconSize;
    }

    private bool IsOpenFloor(Vector2i tile, out bool isClear) {
        isClear = clearFloors.Contains(tile);
        return isClear || bareFloors.Contains(tile);
    }
}
