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

    public readonly int Count;

    private readonly DreamFilter[] _filters;
    private readonly int _start;

    public DreamFilter First => _filters[_start];
    public ReadOnlySpan<DreamFilter> Filters => _filters.AsSpan(_start, Count);

    /// <param name="filters">All filters of an appearance</param>
    /// <param name="start">Which of them to start from. The ones after it that are drawn with it are found here.</param>
    public FilterGroup(DreamFilter[] filters, int start = 0) {
        _filters = filters;
        _start = start;
        Count = 1;

        while (Count < MaxCount && start + Count < filters.Length && AreDrawnTogether(filters[start], filters[start + Count]))
            Count++;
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
        (DreamFilterWave a, DreamFilterWave b) => IsBounded(a.Flags) == IsBounded(b.Flags),
        (DreamFilterRipple a, DreamFilterRipple b) => IsBounded(a.Flags) == IsBounded(b.Flags),
        _ => false
    };

    /// <summary>
    /// Whether a wave or ripple has WAVE_BOUNDED: it shows the nearest edge instead of what's outside
    /// </summary>
    public static bool IsBounded(float flags) => ((int)flags & WaveBounded) != 0;
}
