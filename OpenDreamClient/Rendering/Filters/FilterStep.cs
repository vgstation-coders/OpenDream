using OpenDreamShared.Dream;

namespace OpenDreamClient.Rendering.Filters;

/// <summary>
/// One of the things to do in turn to draw an icon's filters
/// </summary>
/// <param name="Passes">What to do</param>
/// <param name="Space">How much room there is for the picture before it, in pixels from the bottom left of the icon</param>
/// <param name="Drawn">Which part of the picture to draw after it</param>
public readonly record struct FilterStep(FilterPasses Passes, Box2i Space, Box2i Drawn) {
    /// <summary>
    /// Plans how to draw an icon's filters, leaving out what won't be seen. A filter may have a much bigger icon than what
    /// the ones after it leave of it.
    /// </summary>
    /// <param name="filters">All filters of the icon</param>
    /// <param name="iconSize">The size of the icon</param>
    /// <param name="getPasses">Finds what to draw a filter with</param>
    /// <param name="renderSize">How big the render targets have to be, with the icon in their middle</param>
    public static List<FilterStep> Plan(DreamFilter[] filters, Vector2i iconSize, Func<FilterGroup, FilterPasses> getPasses, out Vector2i renderSize) {
        var steps = new List<FilterStep>(filters.Length);
        var icon = new Box2i(Vector2i.Zero, iconSize);
        var space = icon;
        var filled = icon; // Where there can be something to see

        for (var i = 0; i < filters.Length;) {
            var group = new FilterGroup(filters, i);
            var passes = getPasses(group);

            steps.Add(new(passes, space, filled));
            filled = passes.GetFilled(filled, space, iconSize);
            space = passes.GetSpace(space, iconSize);
            i += group.Count;
        }

        // Now what each needs from the one before it, from the last one on
        var needed = filled;
        var room = icon;
        for (var i = steps.Count - 1; i >= 0; i--) {
            var step = steps[i];
            var filledBefore = step.Drawn;

            steps[i] = step with { Drawn = needed };
            room = room.Union(needed).Union(step.Passes.GetWorkingSpace(filledBefore, needed));
            needed = step.Passes.GetNeeded(needed).Intersect(filledBefore);
        }

        renderSize = iconSize + new Vector2i(
            Math.Max(-room.Left, room.Right - iconSize.X),
            Math.Max(-room.Bottom, room.Top - iconSize.Y)
        ) * 2;
        return steps;
    }
}
