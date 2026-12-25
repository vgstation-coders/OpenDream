using System.Linq;
using OpenDreamShared.Dream;

namespace OpenDreamClient.Rendering.Filters;

/// <summary>
/// One of an appearance's filters, or some next to each other that are drawn at once: as in BYOND, waves and ripples move
/// what's below them all together instead of one after another.
/// </summary>
public readonly struct FilterGroup : IEquatable<FilterGroup> {
    /// <summary>As many as wave.swsl and ripple.swsl have room for</summary>
    public const int MaxCount = 10;

    private const int WaveBounded = 2;

    /// <summary>What to draw</summary>
    public readonly DreamFilter[] Filters;

    /// <summary>How many of the appearance's filters these are, with the waves in between that do nothing</summary>
    public readonly int Count;

    public DreamFilter First => Filters[0];

    /// <param name="filters">All filters of an appearance</param>
    /// <param name="start">Which of them to start from. The ones after it that are drawn with it are found here.</param>
    public FilterGroup(DreamFilter[] filters, int start = 0) {
        var first = filters[start];
        var drawn = 1;

        for (Count = 1; start + Count < filters.Length; Count++) {
            var next = filters[start + Count];
            if (first is DreamFilterWave && DoesNothing(next)) // BYOND leaves it out
                continue;
            if (drawn == MaxCount || !AreDrawnTogether(first, next))
                break;

            drawn++;
        }

        if (drawn == filters.Length)
            Filters = filters;
        else if (drawn == Count)
            Filters = filters.AsSpan(start, Count).ToArray();
        else
            Filters = filters.Skip(start).Take(Count).Where((filter, i) => i == 0 || !DoesNothing(filter)).ToArray();
    }

    public bool Equals(FilterGroup other) => Filters.SequenceEqual(other.Filters);

    public override bool Equals(object? obj) => obj is FilterGroup other && Equals(other);

    public override int GetHashCode() {
        var hash = new HashCode();
        foreach (var filter in Filters)
            hash.Add(filter);

        return hash.ToHashCode();
    }

    private static bool AreDrawnTogether(DreamFilter first, DreamFilter next) => (first, next) switch {
        (DreamFilterWave a, DreamFilterWave b) => !DoesNothing(a) && IsBounded(a.Flags) == IsBounded(b.Flags),
        (DreamFilterRipple a, DreamFilterRipple b) => IsBounded(a.Flags) == IsBounded(b.Flags),
        _ => false
    };

    private static bool DoesNothing(DreamFilter filter) => filter is DreamFilterWave { Size: 0 } or DreamFilterWave { X: 0, Y: 0 };

    /// <summary>
    /// Whether a wave or ripple has WAVE_BOUNDED: it shows the nearest edge instead of what's outside
    /// </summary>
    public static bool IsBounded(float flags) => ((int)flags & WaveBounded) != 0;
}
