using System.Globalization;
using OpenDreamShared.Dream;
using SixLabors.ImageSharp.PixelFormats;

namespace OpenDreamClient.Rendering;

/// <summary>
/// Finds the icon states of sprites that join up with what's beside them, for the 3D view. Those icon states show what they
/// join from above. Seen from the side, only what's to the left and right of that side joins it.
/// </summary>
public static class SpriteJoins {
    /// <summary>
    /// What comes after a table's own name in the icon states of tables joined to others
    /// </summary>
    private static readonly string[] TableForms = ["_1tile", "_dir", "_middle"];

    /// <summary>
    /// Splits a smoothing junction icon state: one ending in the bitmask of the directions it joins up with (north 1,
    /// south 2, east 4, west 8), from an icon with a state for none and for each single direction ("wall0", "wall1",
    /// "wall2", "wall4", "wall8", ...)
    /// </summary>
    /// <param name="iconState">The icon state</param>
    /// <param name="hasState">Whether its icon has an icon state</param>
    /// <param name="prefix">What's before the bitmask</param>
    /// <param name="junction">The bitmask</param>
    /// <returns>False if it's not a junction</returns>
    public static bool TrySplitJunction(string? iconState, Predicate<string> hasState, out string prefix, out int junction) {
        prefix = string.Empty;
        junction = 0;
        if (string.IsNullOrEmpty(iconState))
            return false;

        var digits = 0;
        while (digits < iconState.Length && iconState[^(digits + 1)] is >= '0' and <= '9')
            digits++;
        if (digits is 0 or > 2)
            return false;

        junction = int.Parse(iconState.AsSpan(iconState.Length - digits), NumberStyles.None, CultureInfo.InvariantCulture);
        if (junction > 15)
            return false;

        prefix = iconState[..^digits];
        return hasState(prefix + "0") && hasState(prefix + "1") && hasState(prefix + "2") && hasState(prefix + "4") &&
               hasState(prefix + "8");
    }

    /// <summary>
    /// The icon state for one side of a wall, from its junction's prefix: the same wall joined only to what's on the left
    /// and right of that side
    /// </summary>
    public static string WallSide(string prefix, bool left, bool right) {
        var junction = (left ? (int)AtomDirection.West : 0) | (right ? (int)AtomDirection.East : 0);

        return prefix + junction.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Measures a row of a sprite's pixels
    /// </summary>
    /// <returns>How many pixels are filled, how much the color changes along them, and how light they are altogether</returns>
    public static (int Filled, int Changes, int Light) MeasureRow(ReadOnlySpan<Rgba32> row) {
        int filled = 0, changes = 0, light = 0;
        for (var i = 0; i < row.Length; i++) {
            var pixel = row[i];
            if (pixel.A == 0)
                continue;

            filled++;
            light += pixel.R + pixel.G + pixel.B;
            if (i > 0 && row[i - 1] is { A: > 0 } last)
                changes += Math.Abs(pixel.R - last.R) + Math.Abs(pixel.G - last.G) + Math.Abs(pixel.B - last.B);
        }

        return (filled, changes, light);
    }

    /// <summary>
    /// Whether a curtain runs from north to south rather than from east to west: the way with more curtains beside it,
    /// which count double, and walls
    /// </summary>
    public static bool RunsNorthSouth(Vector2i tile, Predicate<Vector2i> isCurtain, Predicate<Vector2i> isWall) {
        return Count(new Vector2i(0, 1)) + Count(new Vector2i(0, -1)) > Count(new Vector2i(1, 0)) + Count(new Vector2i(-1, 0));

        int Count(Vector2i step) => isCurtain(tile + step) ? 2 : isWall(tile + step) ? 1 : 0;
    }

    /// <summary>
    /// The icon state and dir whose front edge goes on one side of a table, joined only to what's on the left and right of
    /// that side. Follows how /tg/station's old tables are named, which vgstation13 has: "table" on its own,
    /// "table_1tileendtable" at an end of a row and "table_1tilethick" in the middle of one.
    /// </summary>
    /// <returns>The icon may not have this state</returns>
    public static (string IconState, AtomDirection Direction) TableSide(string iconState, bool left, bool right) {
        var end = iconState.Length;
        foreach (var form in TableForms) {
            var at = iconState.IndexOf(form, StringComparison.Ordinal);
            if (at != -1)
                end = Math.Min(end, at);
        }

        var name = iconState[..end];
        return (left, right) switch {
            (false, false) => (name, AtomDirection.South),
            (true, false) => (name + "_1tileendtable", AtomDirection.West), // Its dir is the one it joins
            (false, true) => (name + "_1tileendtable", AtomDirection.East),
            (true, true) => (name + "_1tilethick", AtomDirection.East)
        };
    }
}
